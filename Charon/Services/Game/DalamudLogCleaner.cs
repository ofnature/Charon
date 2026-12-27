using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Charon.Features.Tweaks;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace Charon.Services.Game;

/// <summary>
/// Clears this client's <c>dalamud.log</c> before Serilog's 100 MiB limit stops it (<see cref="LogCleanup"/>),
/// keeping the most recent 10 MiB in <c>dalamud.old.log</c>. The file cannot be truncated from outside:
/// Serilog holds it open for writing and shares it for reading only. So the clear goes THROUGH Dalamud's own
/// file sink, found by walking <c>Serilog.Log.Logger</c>: under the sink's own lock, flush, archive the
/// tail, cut its stream to zero, seek to the start and reset its size counter, so logging carries on into the
/// same file and no entry is lost or written into a gap. Checked against Serilog.Sinks.File as shipped with
/// Dalamud on 2026-12-05 (the stream is opened OpenOrCreate and seeked to the end, not in Append mode, which
/// is what makes the cut legal); a sink missing any expected field is left alone and the status says so.
/// The work runs off the framework thread. Stands down while XASlave's automatic log cleaner is on.
/// </summary>
public sealed class DalamudLogCleaner
{
    private const string SinkTypeName = "Serilog.Sinks.File.FileSink";
    private const int MaxObjectsWalked = 5000;
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private readonly Func<bool> _enabled;
    private readonly XaSlaveSettings _xaSlave;
    private readonly IPluginLog _log;
    private readonly string _logPath;
    private readonly string _oldPath;

    private DateTime _nextCheckUtc;
    private int _busy;
    private volatile string _lastResult = "nothing cleared yet";

    private readonly LogWriteCheck _writeCheck = new();
    private string _marker = string.Empty;
    private volatile bool _recheck;

    public string Status { get; private set; } = "off";

    /// <summary>This client's own lines are not reaching dalamud.log (<see cref="LogWriteCheck"/>).</summary>
    public bool NotWriting => _writeCheck.Verdict == LogWriteVerdict.NotWriting;

    public string WriteStatus { get; private set; } = LogWriteCheck.Describe(LogWriteVerdict.Unknown, 0);

    public DalamudLogCleaner(IDalamudPluginInterface pluginInterface, Func<bool> enabled, XaSlaveSettings xaSlave,
        IPluginLog log)
    {
        _enabled = enabled;
        _xaSlave = xaSlave;
        _log = log;
        // pluginConfigs\Charon -> pluginConfigs -> the client's XIVLauncher folder, where Dalamud logs.
        var root = pluginInterface.ConfigDirectory.Parent?.Parent?.FullName ?? string.Empty;
        _logPath = Path.Combine(root, "dalamud.log");
        _oldPath = Path.Combine(root, "dalamud.old.log");
    }

    public bool Busy => Volatile.Read(ref _busy) != 0;

    /// <summary>The active log's size now, or -1 if it cannot be read.</summary>
    public long CurrentSize()
    {
        try
        {
            var file = new FileInfo(_logPath);
            return file.Exists ? file.Length : -1;
        }
        catch
        {
            return -1;
        }
    }

    public void Update(DateTime nowUtc)
    {
        // Whatever the cleaner's own switch says: a log nobody is writing is worth knowing about either way.
        UpdateWriteCheck(nowUtc);

        if (!_enabled())
        {
            Status = $"automatic cleanup off — {_lastResult}";
            return;
        }

        if (_xaSlave.IsOn("DalamudLogCleanerAutomaticEnabled"))
        {
            Status = "standing down — XASlave's automatic log cleanup is on in this client";
            return;
        }

        if (nowUtc < _nextCheckUtc)
            return;
        _nextCheckUtc = nowUtc + CheckEvery;

        var size = CurrentSize();
        Status = size < 0
            ? $"cannot read {_logPath}"
            : $"checked {DateTime.Now:HH:mm}: {LogCleanup.Size(size)}, clears at {LogCleanup.Size(LogCleanup.Threshold)} — {_lastResult}";
        if (size >= 0 && LogCleanup.ShouldClean(size))
            CleanNow("automatic");
    }

    private void UpdateWriteCheck(DateTime nowUtc)
    {
        if (_recheck)
        {
            _recheck = false;
            _writeCheck.Restart(nowUtc);
        }

        switch (_writeCheck.Next(nowUtc))
        {
            case LogWriteStep.Write:
                _marker = $"Log file check {Environment.ProcessId}-{Guid.NewGuid():N}";
                var line = $"{_marker}: Charon looks for this line in dalamud.log to see that it is being written.";
                if (_writeCheck.Level == 0)
                    _log.Information(line);
                else if (_writeCheck.Level == 1)
                    _log.Warning(line);
                else
                    _log.Error(line);
                break;

            case LogWriteStep.Look:
                _writeCheck.Answer(MarkerInFile(), nowUtc);
                WriteStatus = LogWriteCheck.Describe(_writeCheck.Verdict, CurrentSize())
                              + (_writeCheck.Verdict == LogWriteVerdict.Unknown
                                  ? string.Empty
                                  : $" (checked {DateTime.Now:HH:mm})");
                break;
        }
    }

    /// <summary>Is the marker line in the end of the file? Null when the file cannot be read.</summary>
    private bool? MarkerInFile()
    {
        try
        {
            return File.Exists(_logPath) && LogWriteCheck.Contains(ReadTail(_logPath, (int)LogCleanup.MiB), _marker);
        }
        catch (Exception ex)
        {
            _log.Debug("Log cleaner: could not read the log file for the write check: {0}", ex.Message);
            return null;
        }
    }

    /// <summary>Archive and clear now, on a worker thread. False when a clear is already running.</summary>
    public bool CleanNow(string why = "by hand")
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0)
            return false;
        Status = "clearing the log…";
        Task.Run(() =>
        {
            try
            {
                _lastResult = Clean(why);
            }
            catch (Exception ex)
            {
                _lastResult = $"clear failed: {ex.Message}";
                _log.Warning(ex, "Log cleaner: clear failed");
            }
            finally
            {
                Volatile.Write(ref _busy, 0);
                _nextCheckUtc = DateTime.MinValue; // show the new size at once
                _recheck = true; // a full log that was cleared is being written again
            }
        });
        return true;
    }

    private string Clean(string why)
    {
        var sinks = FindSinks();
        if (sinks.Count == 0)
            return "Dalamud's file sink was not found — nothing cleared";
        if (sinks.Count > 1)
            return $"{sinks.Count} sinks write {Path.GetFileName(_logPath)} — cannot tell which to clear, nothing cleared";

        var sink = sinks[0];
        if (Unknown(sink) is { } missing)
            return $"this Serilog file sink is a version Charon does not know (no {missing}) — nothing cleared";

        var type = sink.GetType();
        var syncRoot = type.GetField("_syncRoot", Fields)!.GetValue(sink)!;
        var output = (TextWriter)type.GetField("_output", Fields)!.GetValue(sink)!;
        var stream = (FileStream)type.GetField("_underlyingStream", Fields)!.GetValue(sink)!;
        var counter = type.GetField("_countingStreamWrapper", Fields)!.GetValue(sink);
        var countedLength = counter?.GetType().GetProperty("CountedLength", Fields);

        long cleared;
        lock (syncRoot)
        {
            output.Flush();
            stream.Flush(true);
            cleared = stream.Length;

            var current = ReadTail(_logPath, LogCleanup.Keep);
            var oldTail = current.Length < LogCleanup.Keep && File.Exists(_oldPath)
                ? ReadTail(_oldPath, LogCleanup.Keep - current.Length)
                : Array.Empty<byte>();
            var archive = LogCleanup.Archive(oldTail, current, LogCleanup.Keep);
            using (var old = new FileStream(_oldPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                old.Write(archive);

            // Only once the archive is safely written: cut the live file and carry on from its start.
            stream.SetLength(0);
            stream.Seek(0, SeekOrigin.Begin);
            countedLength?.SetValue(counter, 0L);
        }

        var result = $"cleared {LogCleanup.Size(cleared)} {why} at {DateTime.Now:HH:mm:ss}, up to {LogCleanup.Size(LogCleanup.Keep)} of recent output kept in {Path.GetFileName(_oldPath)}";
        _log.Info($"Log cleaner: {result}");
        return result;
    }

    private static byte[] ReadTail(string path, int count)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var take = (int)Math.Min(count, file.Length);
        file.Seek(-take, SeekOrigin.End);
        var buffer = new byte[take];
        file.ReadExactly(buffer);
        return buffer;
    }

    /// <summary>The first field the clear needs that this sink does not have, or null if it has them all.</summary>
    private static string? Unknown(object sink)
    {
        var type = sink.GetType();
        if (type.GetField("_syncRoot", Fields)?.GetValue(sink) == null)
            return "_syncRoot";
        if (type.GetField("_output", Fields)?.GetValue(sink) is not TextWriter)
            return "_output";
        if (type.GetField("_underlyingStream", Fields)?.GetValue(sink) is not FileStream { CanSeek: true })
            return "_underlyingStream";
        var counterField = type.GetField("_countingStreamWrapper", Fields);
        if (counterField == null)
            return "_countingStreamWrapper";
        if (counterField.GetValue(sink) is { } counter
            && counter.GetType().GetProperty("CountedLength", Fields) is not { CanWrite: true })
            return "CountedLength";
        return null;
    }

    /// <summary>Every Serilog file sink writing this client's dalamud.log, found by walking the object graph
    /// under each loaded <c>Serilog.Log.Logger</c> (wrappers such as Async are crossed without naming them).</summary>
    private List<object> FindSinks()
    {
        var found = new List<object>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<object>();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "Serilog"))
        {
            var logger = assembly.GetType("Serilog.Log")?.GetProperty("Logger", BindingFlags.Static | BindingFlags.Public)
                ?.GetValue(null);
            if (logger != null && seen.Add(logger))
                queue.Enqueue(logger);
        }

        while (queue.Count > 0 && seen.Count < MaxObjectsWalked)
        {
            var current = queue.Dequeue();
            if (current.GetType().FullName == SinkTypeName)
            {
                if (current.GetType().GetField("_underlyingStream", Fields)?.GetValue(current) is FileStream stream
                    && string.Equals(Path.GetFullPath(stream.Name), Path.GetFullPath(_logPath), StringComparison.OrdinalIgnoreCase))
                    found.Add(current);
                continue;
            }

            foreach (var child in Children(current))
                if (seen.Add(child))
                    queue.Enqueue(child);
        }

        return found;
    }

    private static IEnumerable<object> Children(object current)
    {
        // Arrays and plain lists of sinks (aggregate sinks hold one); never a concurrent queue of pending events.
        if (current is IList list)
        {
            foreach (var item in list)
                if (item != null && IsSink(item.GetType()))
                    yield return item;
            yield break;
        }

        for (var type = current.GetType(); type != null && type != typeof(object); type = type.BaseType)
        {
            foreach (var field in type.GetFields(Fields | BindingFlags.DeclaredOnly))
            {
                if (field.FieldType.IsPrimitive || field.FieldType == typeof(string))
                    continue;
                var value = field.GetValue(current);
                if (value == null)
                    continue;
                if (value is IList && value.GetType().GetElementType()?.IsPrimitive != true
                    || IsSink(value.GetType()))
                    yield return value;
            }
        }
    }

    /// <summary>A Serilog type worth looking inside: anything but the events and templates being logged.</summary>
    private static bool IsSink(Type type) =>
        type.FullName is { } name
        && name.StartsWith("Serilog.", StringComparison.Ordinal)
        && !name.StartsWith("Serilog.Events.", StringComparison.Ordinal)
        && !name.StartsWith("Serilog.Parsing.", StringComparison.Ordinal);
}
