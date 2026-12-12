using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Charon.Features.Tweaks;
using Dalamud.Plugin.Services;

namespace Charon.Services.Game;

/// <summary>
/// Runs the window dock for THIS client's window: into a small dock slot, or into the main region
/// when a swap client is clicked. The rules are <see cref="WindowDock"/>; this reads where the other
/// game clients' windows are and moves our own.
///
/// The window is moved only when the decision changes, never held in place: a window the player
/// drags somewhere else stays there until the next swap. Whatever it was before Charon first moved it
/// is put back when the option is turned off or the character logs out. A plugin UNLOAD leaves the
/// window where it is while the option is still on (user, 2026-12-11: every dev-build reload blew the
/// docked windows up to full size and shrank them again): the original placement is kept on disk per
/// character, and the next load carries on from the slot the window is already in.
///
/// A swap into the main region waits for the render profile to turn the picture back up first (user,
/// same day: a swapped-in window sometimes drew wrong until swapped out and in again; every swap-in in
/// the logs had the window resize, the 3D resolution and the DLSS hand-back inside ~150 ms).
/// </summary>
public sealed class WindowDockService : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan OthersInterval = TimeSpan.FromMilliseconds(500);

    private readonly CharonConfig _config;
    private readonly Func<ulong> _contentId;
    private readonly FrameWatch _frames;
    private readonly BotRenderProfile _render;
    private readonly Action _save;
    private readonly IPluginLog _log;
    private readonly WindowMinimumLift _minimum;
    private readonly Process _process = Process.GetCurrentProcess();

    private DateTime _nextUtc;
    private DateTime _othersUtc;
    private List<(int ProcessId, Box Bounds)> _others = new();
    private ulong _owner;
    private GameWindow.Placement? _saved;
    private DockPlace _place = DockPlace.None;
    private int _slot;

    /// <summary>When the current swap into the main region first had to wait; null when not waiting.</summary>
    private DateTime? _swapWaitSinceUtc;

    /// <summary>The last placement came out a different size than asked, in words; else empty.</summary>
    private string _shortfall = string.Empty;

    public WindowDockService(CharonConfig config, Func<ulong> contentId, FrameWatch frames,
        BotRenderProfile render, Action save, IPluginLog log)
    {
        _config = config;
        _contentId = contentId;
        _frames = frames;
        _render = render;
        _save = save;
        _log = log;
        _minimum = new WindowMinimumLift(log);
    }

    public string Status { get; private set; } = "not run yet";

    public void Dispose()
    {
        // Still on: leave the window where the dock put it — the next load (a reload, nearly always)
        // carries on from there. The original placement stays on disk for when it is turned off.
        if (_owner != 0 && _saved != null
            && (DockMode)Math.Clamp(_config.RenderProfileFor(_owner).WindowMode, 0, 2) != DockMode.Off)
            _log.Info("Window dock: plugin unloading — window left where it is, the dock is still on");
        else
            Release("the plugin unloaded");
        _minimum.Dispose();
    }

    public void Update(DateTime nowUtc)
    {
        if (nowUtc < _nextUtc)
            return;
        _nextUtc = nowUtc + Interval;

        var contentId = _contentId();
        if (contentId != _owner)
        {
            Release("the character changed");
            _owner = contentId;
            Resume(contentId);
        }

        if (contentId == 0)
        {
            Status = "not logged in";
            return;
        }

        var mode = (DockMode)Math.Clamp(_config.RenderProfileFor(contentId).WindowMode, 0, 2);
        if (mode == DockMode.Off)
        {
            Release("turned off");
            Status = "off for this character";
            return;
        }

        var window = _process.MainWindowHandle;
        var slots = WindowDock.ClampSlots(_config.WindowDockSlots);
        if (window == 0 || WindowDock.Layout(GameWindow.Screens(), _config.WindowDockMainScreen,
                _config.WindowDockDockScreen, slots) is not { } layout)
        {
            Status = "waiting to find the game window";
            return;
        }

        if (GameWindow.IsMinimised(window))
        {
            Status = "waiting — the window is minimised";
            return;
        }

        // The game refuses a picture under 1024x720, which is larger than a dock slot.
        _minimum.Ensure(window);
        _minimum.Lift = true;

        var others = Others(nowUtc);
        var focused = _frames.WindowKnown && _frames.IsFocused;
        var move = WindowDock.Decide(mode, _place, focused, WindowDock.MainTaken(layout, others.Select(o => o.Bounds)));

        // Two clients that docked in the same moment took the same slot; the higher process id moves on.
        if (move == DockMove.Stay && _place == DockPlace.Dock
            && WindowDock.MustYieldSlot(layout, _slot, Environment.ProcessId, others))
            move = DockMove.ToDock;

        if (move != DockMove.ToMain)
            _swapWaitSinceUtc = null;

        switch (move)
        {
            case DockMove.ToMain:
                _swapWaitSinceUtc ??= nowUtc;
                if (WindowDock.HoldSwapIn(_render.PictureTurnedDown,
                        _render.PictureChangedUtc is { } changed ? nowUtc - changed : null,
                        nowUtc - _swapWaitSinceUtc.Value))
                {
                    Status = $"{Describe(mode)} — waiting for the render profile to turn the picture back up before taking the main region";
                    return;
                }

                _swapWaitSinceUtc = null;
                if (Place(window, layout.Main))
                {
                    _place = DockPlace.Main;
                    _log.Info("Window dock: took the main region");
                }

                break;

            case DockMove.ToDock:
                if (WindowDock.FreeSlot(layout, others.Select(o => o.Bounds)) is not { } free)
                {
                    Status = $"{Describe(mode)} — every one of the {slots} dock slots is taken, so the window stays where it is";
                    return;
                }

                if (Place(window, layout.Slots[free]))
                {
                    _place = DockPlace.Dock;
                    _slot = free;
                    _log.Info($"Window dock: docked in slot {free + 1} of {slots}");
                }

                break;
        }

        var (width, height) = GameWindow.PictureSize(window);
        Status = _place switch
        {
            DockPlace.Main => $"{Describe(mode)} — in the main region, picture {width}x{height}",
            DockPlace.Dock => $"{Describe(mode)} — docked in slot {_slot + 1} of {slots}, picture {width}x{height}",
            _ => $"{Describe(mode)} — the window would not move",
        } + _shortfall + MinimumText();
    }

    private string MinimumText()
    {
        if (!_minimum.Available)
            return $"; the game's minimum window size stays ({_minimum.Reason})";
        var (width, height) = _minimum.GameMinimum;
        return width > 0 ? $"; the game's own minimum of {width}x{height} is lifted" : string.Empty;
    }

    private static string Describe(DockMode mode) => mode == DockMode.Docked ? "always docked" : "swaps when clicked";

    private bool Place(nint window, Box box)
    {
        // Saved once: what the window was before Charon first moved it, kept on disk across reloads.
        if (_saved == null && GameWindow.Save(window) is { } before)
        {
            _saved = before;
            _config.WindowDockOriginal[_owner] = ToConfig(before);
            _save();
        }

        if (_saved == null || !GameWindow.SetBounds(window, box))
            return false;

        // The move is done by the time SetBounds returns, so what the window is now is the answer.
        _shortfall = GameWindow.Bounds(window) is { } now && (now.Width != box.Width || now.Height != box.Height)
            ? $"; THE GAME KEPT THE WINDOW AT {now.Width}x{now.Height}, asked for {box.Width}x{box.Height}"
            : string.Empty;
        if (_shortfall.Length > 0)
            _log.Warning($"Window dock: placed{_shortfall} — {_minimum.Evidence}");
        return true;
    }

    private void Release(string why)
    {
        if (_saved is { } placement)
        {
            GameWindow.Restore(_process.MainWindowHandle, placement);
            _log.Info($"Window dock: window put back ({why})");
            if (_config.WindowDockOriginal.Remove(_owner))
                _save();
        }

        _saved = null;
        _swapWaitSinceUtc = null;
        _place = DockPlace.None;
        _shortfall = string.Empty;
        _minimum.Lift = false;
    }

    /// <summary>
    /// A character this client docked before (a reload, or an earlier session of the client): take the
    /// original placement back from disk, and when the window still sits exactly in the main region or
    /// a slot, carry on from there instead of moving it again.
    /// </summary>
    private void Resume(ulong contentId)
    {
        if (contentId == 0 || !_config.WindowDockOriginal.TryGetValue(contentId, out var stored))
            return;
        _saved = FromConfig(stored);

        var window = _process.MainWindowHandle;
        if (window == 0 || GameWindow.Bounds(window) is not { } bounds
            || WindowDock.Layout(GameWindow.Screens(), _config.WindowDockMainScreen, _config.WindowDockDockScreen,
                WindowDock.ClampSlots(_config.WindowDockSlots)) is not { } layout
            || WindowDock.Where(layout, bounds) is not { } where)
            return;

        _place = where.Place;
        _slot = where.Slot;
        _log.Info(where.Place == DockPlace.Main
            ? "Window dock: carried on — the window is already in the main region"
            : $"Window dock: carried on — the window is already in slot {where.Slot + 1}");
    }

    private static CharonConfig.DockOriginal ToConfig(GameWindow.Placement p) => new()
    {
        Flags = p.Flags, ShowCmd = p.ShowCmd, MinX = p.MinX, MinY = p.MinY, MaxX = p.MaxX, MaxY = p.MaxY,
        Left = p.Left, Top = p.Top, Right = p.Right, Bottom = p.Bottom,
    };

    private static GameWindow.Placement FromConfig(CharonConfig.DockOriginal o) => new()
    {
        Length = System.Runtime.InteropServices.Marshal.SizeOf<GameWindow.Placement>(),
        Flags = o.Flags, ShowCmd = o.ShowCmd, MinX = o.MinX, MinY = o.MinY, MaxX = o.MaxX, MaxY = o.MaxY,
        Left = o.Left, Top = o.Top, Right = o.Right, Bottom = o.Bottom,
    };

    /// <summary>Where the other game clients' windows are, refreshed twice a second: finding another
    /// process's main window walks every window on the desktop.</summary>
    private List<(int ProcessId, Box Bounds)> Others(DateTime nowUtc)
    {
        if (nowUtc < _othersUtc)
            return _others;
        _othersUtc = nowUtc + OthersInterval;

        var found = new List<(int, Box)>();
        try
        {
            foreach (var other in Process.GetProcessesByName(_process.ProcessName))
            {
                using (other)
                {
                    if (other.Id == Environment.ProcessId)
                        continue;
                    var window = other.MainWindowHandle;
                    if (window != 0 && !GameWindow.IsMinimised(window) && GameWindow.Bounds(window) is { } bounds)
                        found.Add((other.Id, bounds));
                }
            }
        }
        catch (Exception ex)
        {
            // A client closing mid-walk; keep the last answer for half a second more.
            _log.Debug(ex, "Window dock: could not read the other clients' windows");
            return _others;
        }

        return _others = found;
    }
}
