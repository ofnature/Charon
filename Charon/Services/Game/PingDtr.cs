using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using Charon.Features.Tweaks;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Plugin.Services;

namespace Charon.Services.Game;

/// <summary>
/// The ping to the game's world server in the server info bar: <c>Ping: 83 ms</c>. The server comes
/// from this client's own open connections (<see cref="GamePing.Choose"/>, looked up every 10s) and is
/// pinged every 2s on a thread of its own, so a slow or lost answer never holds up a frame. Hidden
/// while XASlave's own latency display is on in this client. The idea is XASlave's (AGPL: behaviour
/// only).
/// </summary>
public sealed class PingDtr : IDisposable
{
    private const string Title = "Charon Ping";
    private const int PingTimeoutMs = 1000;
    private static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LookupEvery = TimeSpan.FromSeconds(10);

    private readonly IDtrBar _dtrBar;
    private readonly Func<bool> _enabled;
    private readonly XaSlaveSettings _xaSlave;
    private readonly IPluginLog _log;
    private readonly int _processId = Environment.ProcessId;

    private IDtrBarEntry? _entry;
    private bool _failed;
    private Thread? _thread;
    private CancellationTokenSource? _stop;
    private volatile int _ms = -1;
    private volatile string? _server;
    private string _shown = string.Empty;

    public string Status { get; private set; } = "off";

    public PingDtr(IDtrBar dtrBar, Func<bool> enabled, XaSlaveSettings xaSlave, IPluginLog log)
    {
        _dtrBar = dtrBar;
        _enabled = enabled;
        _xaSlave = xaSlave;
        _log = log;
    }

    public void Update()
    {
        if (!_enabled() || _xaSlave.IsOn("AutoDisplayNetworkLatencyEnabled"))
        {
            StopPinging();
            if (_entry is { Shown: true })
                _entry.Shown = false;
            Status = _enabled() ? "standing down — XASlave's network latency display is on in this client" : "off";
            return;
        }

        if (_failed)
            return;

        StartPinging();
        try
        {
            _entry ??= _dtrBar.Get(Title);
            var server = _server;
            var ms = _ms;
            if (server == null)
            {
                if (_entry.Shown)
                    _entry.Shown = false;
                Status = "no connection to a game server (not logged in?)";
                return;
            }

            if (!_entry.Shown)
                _entry.Shown = true;
            var text = GamePing.Format(ms >= 0 ? ms : null);
            if (text != _shown)
            {
                _entry.Text = text;
                _entry.Tooltip = $"Round trip to the game server {server} (ICMP ping, every 2s, average of the last {GamePing.Window})";
                _shown = text;
            }

            Status = ms >= 0
                ? $"{text} to {server}{(_entry.UserHidden ? " (hidden in Dalamud's server info bar settings)" : string.Empty)}"
                : $"{server} is not answering pings";
        }
        catch (Exception ex)
        {
            _failed = true;
            Status = $"could not add the entry ({ex.Message})";
            _log.Warning(ex, "Ping: the server info bar entry could not be added");
        }
    }

    public void Dispose()
    {
        StopPinging();
        _entry?.Remove();
        _entry = null;
    }

    private void StartPinging()
    {
        if (_thread != null)
            return;
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        _thread = new Thread(() => PingLoop(token)) { IsBackground = true, Name = "Charon ping" };
        _thread.Start();
    }

    private void StopPinging()
    {
        if (_thread == null)
            return;
        _stop?.Cancel();
        _thread.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        _stop?.Dispose();
        _stop = null;
        _server = null;
        _ms = -1;
    }

    private void PingLoop(CancellationToken token)
    {
        using var ping = new Ping();
        var average = new PingAverage();
        var nextLookup = DateTime.MinValue;
        string? server = null;
        while (!token.IsCancellationRequested)
        {
            try
            {
                var now = DateTime.UtcNow;
                if (now >= nextLookup)
                {
                    nextLookup = now + LookupEvery;
                    var found = GamePing.Choose(TcpConnections.ForProcess(_processId));
                    if (found != server)
                        average.Clear();
                    server = found;
                }

                if (server == null)
                {
                    average.Clear();
                }
                else
                {
                    var reply = ping.Send(server, PingTimeoutMs);
                    average.Add(reply.Status == IPStatus.Success ? (int)reply.RoundtripTime : null);
                }

                _ms = average.Value ?? -1;
                _server = server;
            }
            catch (Exception ex)
            {
                average.Add(null);
                _ms = average.Value ?? -1;
                _log.Debug($"Ping: {ex.Message}");
            }

            token.WaitHandle.WaitOne(PingEvery);
        }
    }

    /// <summary>The process's established IPv4 TCP connections, from Windows' own table.</summary>
    private static class TcpConnections
    {
        private const int AfInet = 2;
        private const int TableOwnerPidConnections = 4;
        private const uint Established = 5;

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(nint table, ref int size, bool sort, int ipVersion,
            int tableClass, uint reserved);

        [StructLayout(LayoutKind.Sequential)]
        private struct Row
        {
            public uint State, LocalAddress, LocalPort, RemoteAddress, RemotePort, OwningPid;
        }

        public static List<(string Address, int Port)> ForProcess(int processId)
        {
            var result = new List<(string, int)>();
            var size = 0;
            GetExtendedTcpTable(0, ref size, false, AfInet, TableOwnerPidConnections, 0);
            if (size <= 0)
                return result;
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buffer, ref size, false, AfInet, TableOwnerPidConnections, 0) != 0)
                    return result;
                var count = Marshal.ReadInt32(buffer);
                var rowSize = Marshal.SizeOf<Row>();
                for (var i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<Row>(buffer + 4 + (i * rowSize));
                    if (row.OwningPid != (uint)processId || row.State != Established)
                        continue;
                    var port = (int)(((row.RemotePort & 0xFF) << 8) | ((row.RemotePort >> 8) & 0xFF));
                    result.Add((new IPAddress(row.RemoteAddress).ToString(), port));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            return result;
        }
    }
}
