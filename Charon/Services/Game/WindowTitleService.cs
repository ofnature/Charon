using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Charon.Features.Tweaks;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace Charon.Services.Game;

/// <summary>
/// Puts the process id and the logged-in character into the game window's title
/// (<see cref="WindowTitle"/>). Checked once a second and set only when it differs, on the framework
/// thread, which is the window's own thread. Stands down while XASlave's Window Renamer is on in this
/// client, and stops if something else keeps changing the title. The game's own title is put back
/// when it is switched off and when Charon unloads.
/// </summary>
public sealed class WindowTitleService : IDisposable
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan OtherPluginCheckEvery = TimeSpan.FromSeconds(10);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowTextW(nint window, string text);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint window, StringBuilder text, int capacity);

    private readonly CharonConfig _config;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly Func<string?> _characterName;
    private readonly IPluginLog _log;
    private readonly int _processId = Environment.ProcessId;

    private nint _window;
    private DateTime _nextCheckUtc;
    private DateTime _nextOtherPluginCheckUtc;
    private bool _xaSlaveRenaming;
    private string? _lastSet;
    private int _overwrites;
    private string _status = "not checked yet";

    public WindowTitleService(CharonConfig config, IDalamudPluginInterface pluginInterface,
        Func<string?> characterName, IPluginLog log)
    {
        _config = config;
        _pluginInterface = pluginInterface;
        _characterName = characterName;
        _log = log;
    }

    public string Status => _status;

    public void Update(DateTime nowUtc)
    {
        if (nowUtc < _nextCheckUtc)
            return;
        _nextCheckUtc = nowUtc + CheckEvery;

        if (!_config.WindowTitleEnabled)
        {
            PutBack();
            _overwrites = 0;
            _status = "off";
            return;
        }

        if (nowUtc >= _nextOtherPluginCheckUtc)
        {
            _nextOtherPluginCheckUtc = nowUtc + OtherPluginCheckEvery;
            _xaSlaveRenaming = XaSlaveRenamerOn();
        }

        if (_xaSlaveRenaming)
        {
            _lastSet = null; // the title is XASlave's now; never "put back" over it
            _overwrites = 0;
            _status = "standing down — XASlave's Window Renamer is on in this client; turn one of the two off";
            return;
        }

        if (_window == 0)
            _window = Process.GetCurrentProcess().MainWindowHandle;
        if (_window == 0)
        {
            _status = "the game window is not known yet";
            return;
        }

        if (_overwrites >= WindowTitle.MaxOverwrites)
            return; // the status already says why

        var wanted = WindowTitle.Compose(_processId, _characterName(),
            _config.WindowTitleShowProcessId, _config.WindowTitleShowCharacter);
        var current = Read();
        if (current == wanted)
        {
            _status = $"\"{wanted}\"";
            return;
        }

        // Still reading what we set = the wanted title changed (logged in or out, an option ticked).
        // Reading something else = somebody renamed it after us.
        if (_lastSet != null && current != _lastSet && ++_overwrites >= WindowTitle.MaxOverwrites)
        {
            _status = $"stopped — something else keeps renaming the window (it reads \"{current}\")";
            _log.Warning($"Window title: {_status}");
            return;
        }

        if (!SetWindowTextW(_window, wanted))
        {
            _status = $"Windows refused the new title (error {Marshal.GetLastWin32Error()})";
            return;
        }

        _lastSet = wanted;
        _status = $"\"{wanted}\"";
    }

    public void Dispose() => PutBack();

    private void PutBack()
    {
        if (_lastSet == null || _window == 0)
            return;
        if (Read() == _lastSet) // only our own title: anything else is somebody else's choice
            SetWindowTextW(_window, WindowTitle.Game);
        _lastSet = null;
    }

    private string Read()
    {
        var text = new StringBuilder(256);
        GetWindowTextW(_window, text, text.Capacity);
        return text.ToString();
    }

    /// <summary>XASlave is loaded and its Window Renamer is switched on (read from its config file).</summary>
    private bool XaSlaveRenamerOn()
    {
        try
        {
            if (!_pluginInterface.InstalledPlugins.Any(p => p.IsLoaded && p.InternalName == "XASlave"))
                return false;
            var file = Path.Combine(_pluginInterface.ConfigFile.DirectoryName ?? string.Empty, "XASlave.json");
            if (!File.Exists(file))
                return false;
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            return json.RootElement.TryGetProperty("WindowRenamerEnabled", out var enabled)
                   && enabled.ValueKind == JsonValueKind.True;
        }
        catch
        {
            return false; // unreadable: assume it is not in the way
        }
    }
}
