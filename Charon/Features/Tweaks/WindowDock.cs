using System;
using System.Collections.Generic;
using System.Linq;

namespace Charon.Features.Tweaks;

/// <summary>How one character's game window takes part in the dock.</summary>
public enum DockMode
{
    Off = 0,

    /// <summary>Always in a small dock slot — a bot nobody plays.</summary>
    Docked = 1,

    /// <summary>In a small dock slot until clicked, then swapped into the main region.</summary>
    Swap = 2,

    /// <summary>Maximised on one screen when the character logs in, then left alone. No part in the
    /// dock: for a client a person plays, which the game may have started at a docked client's size
    /// (every client on a PC shares one saved window size).</summary>
    Fill = 3,
}

/// <summary>Where Charon last put this client's window.</summary>
public enum DockPlace
{
    /// <summary>Not placed yet this session.</summary>
    None,
    Main,
    Dock,
}

public enum DockMove
{
    Stay,
    ToMain,
    ToDock,
}

/// <summary>A rectangle on the desktop, in pixels.</summary>
public readonly record struct Box(int Left, int Top, int Width, int Height)
{
    public bool Contains(int x, int y) => x >= Left && x < Left + Width && y >= Top && y < Top + Height;

    public (int X, int Y) Centre => (Left + Width / 2, Top + Height / 2);
}

/// <summary>The main region and the dock slots, as outer window rectangles.</summary>
public sealed record DockLayout(Box Main, IReadOnlyList<Box> Slots);

/// <summary>One screen's usable area (the taskbar left out).</summary>
public readonly record struct Screen(Box Work, bool Primary);

/// <summary>
/// A window dock for several game clients, after ISBoxer's window layouts (Lavish Software; closed
/// source — only the behaviour, read from its wiki): one MAIN region and a set of small DOCK slots. A
/// <see cref="DockMode.Swap"/> client sits in a slot until it is clicked, then takes the main region,
/// and the client that was there drops into the slot left free (ISBoxer's "roaming slot"). A
/// <see cref="DockMode.Docked"/> client stays small.
///
/// Unlike ISBoxer's Instant Swap, which keeps every window rendering at the main region's size, the
/// windows are really resized: a small picture is what frees video memory (measured 2026-11-15:
/// about 215 MB less at 960x540 against 1920x1009), at the cost of a short hitch on each swap.
///
/// Every client runs this for its own window only. They never talk: each one reads where the other
/// clients' windows ARE, so there is nothing to keep in step and nothing to go stale.
/// </summary>
public static class WindowDock
{
    public const int MinSlots = 1;
    public const int MaxSlots = 6;

    /// <summary>On one screen the dock strip takes this fraction of its width, down the right side.</summary>
    public const int StripDivisor = 4;

    public static int ClampSlots(int slots) => Math.Clamp(slots, MinSlots, MaxSlots);

    /// <summary>Screen choice "pick for me".</summary>
    public const int Auto = -1;

    /// <summary>
    /// The layout for this PC's screens, which must be in left-to-right order (that order is what the
    /// two choices index, so "screen 3" means the same on every client). Auto puts the main region on
    /// the primary screen and the dock on the screen to its right, else on any other screen, else on
    /// the same one. A choice that no longer exists (a screen was unplugged) falls back to auto. With
    /// both on one screen the dock is a strip; otherwise the main region is its whole screen.
    /// Null when there are no screens to lay out on.
    /// </summary>
    public static DockLayout? Layout(IReadOnlyList<Screen> screens, int mainScreen, int dockScreen, int slots)
    {
        if (screens.Count == 0)
            return null;

        var main = mainScreen >= 0 && mainScreen < screens.Count ? mainScreen : PrimaryIndex(screens);
        int dock;
        if (dockScreen >= 0 && dockScreen < screens.Count)
            dock = dockScreen;
        else if (main + 1 < screens.Count)
            dock = main + 1;
        else if (main > 0)
            dock = main - 1;
        else
            dock = main;

        return dock == main
            ? Strip(screens[main].Work, slots)
            : TwoScreens(screens[main].Work, screens[dock].Work, slots);
    }

    private static int PrimaryIndex(IReadOnlyList<Screen> screens)
    {
        for (var i = 0; i < screens.Count; i++)
            if (screens[i].Primary)
                return i;
        return 0;
    }

    /// <summary>"Screen 2 (centre, upper), 1920x1032" — for the settings combo. The words come from where
    /// the screen SITS, not from its number, so a desk with stacked screens reads right too.</summary>
    public static string ScreenLabel(IReadOnlyList<Screen> screens, int index)
    {
        var position = Position(screens, index);
        var where = position.Length > 0 ? $" ({position})" : string.Empty;
        var work = screens[index].Work;
        return $"Screen {index + 1}{where}{(screens[index].Primary ? ", primary" : string.Empty)}, {work.Width}x{work.Height}";
    }

    /// <summary>
    /// Where a screen sits among the others, in words: its column (left / centre / right) and, when
    /// screens are stacked in that column, its place in the stack (upper / lower). Screens are in one
    /// column when their centres are less than half a screen apart sideways. Empty for a single screen.
    /// </summary>
    public static string Position(IReadOnlyList<Screen> screens, int index)
    {
        var columns = new List<List<int>>();
        foreach (var i in Enumerable.Range(0, screens.Count).OrderBy(i => screens[i].Work.Centre.X))
        {
            var work = screens[i].Work;
            var column = columns.FirstOrDefault(c =>
                Math.Abs(screens[c[0]].Work.Centre.X - work.Centre.X) < Math.Min(screens[c[0]].Work.Width, work.Width) / 2);
            if (column == null)
                columns.Add(column = new List<int>());
            column.Add(i);
        }

        var at = columns.FindIndex(c => c.Contains(index));
        if (at < 0)
            return string.Empty;

        var across = columns.Count switch
        {
            1 => string.Empty,
            2 => at == 0 ? "left" : "right",
            3 => at == 0 ? "left" : at == 1 ? "centre" : "right",
            _ => at == 0 ? "far left" : at == columns.Count - 1 ? "far right" : $"column {at + 1} of {columns.Count}",
        };

        var stack = columns[at].OrderBy(i => screens[i].Work.Top).ToList();
        var row = stack.IndexOf(index);
        var down = stack.Count switch
        {
            1 => string.Empty,
            2 => row == 0 ? "upper" : "lower",
            _ => row == 0 ? "top" : row == stack.Count - 1 ? "bottom" : "middle",
        };

        return across.Length > 0 && down.Length > 0 ? $"{across}, {down}" : across + down;
    }

    /// <summary>One screen: the main region on the left, the slots stacked down the right. The last
    /// slot takes the rounding remainder so the strip reaches the bottom.</summary>
    public static DockLayout Strip(Box work, int slots)
    {
        slots = ClampSlots(slots);
        var strip = work.Width / StripDivisor;
        var height = work.Height / slots;
        var boxes = new List<Box>();
        for (var i = 0; i < slots; i++)
        {
            var top = work.Top + height * i;
            boxes.Add(new Box(work.Left + work.Width - strip, top, strip,
                i == slots - 1 ? work.Top + work.Height - top : height));
        }

        return new DockLayout(new Box(work.Left, work.Top, work.Width - strip, work.Height), boxes);
    }

    /// <summary>Two screens: the main region is the whole first screen, the slots tile the second —
    /// one slot fills it, more go two across, filled row by row from the top left.</summary>
    public static DockLayout TwoScreens(Box primary, Box second, int slots)
    {
        slots = ClampSlots(slots);
        var columns = slots == 1 ? 1 : 2;
        var rows = (slots + columns - 1) / columns;
        var width = second.Width / columns;
        var height = second.Height / rows;
        var boxes = new List<Box>();
        for (var i = 0; i < slots; i++)
            boxes.Add(new Box(second.Left + width * (i % columns), second.Top + height * (i / columns), width, height));
        return new DockLayout(primary, boxes);
    }

    /// <summary>The first slot no other client's window is centred in, or null when all are taken.</summary>
    public static int? FreeSlot(DockLayout layout, IEnumerable<Box> others)
    {
        var centres = others.Select(o => o.Centre).ToList();
        for (var i = 0; i < layout.Slots.Count; i++)
            if (!centres.Any(c => layout.Slots[i].Contains(c.X, c.Y)))
                return i;
        return null;
    }

    /// <summary>Another client's window is centred in the main region.</summary>
    public static bool MainTaken(DockLayout layout, IEnumerable<Box> others) =>
        others.Any(o => layout.Main.Contains(o.Centre.X, o.Centre.Y));

    /// <summary>
    /// Two clients picked the same slot in the same moment (every client reloading at once does it).
    /// The one with the LOWER process id keeps it; this is true for the one that must move.
    /// </summary>
    public static bool MustYieldSlot(DockLayout layout, int slot, int processId,
        IEnumerable<(int ProcessId, Box Bounds)> others)
    {
        if (slot < 0 || slot >= layout.Slots.Count)
            return true; // the dock has fewer slots now than when this one was taken
        var mine = layout.Slots[slot];
        return others.Any(o => o.ProcessId < processId && mine.Contains(o.Bounds.Centre.X, o.Bounds.Centre.Y));
    }

    /// <summary>
    /// Where a window already is, when it sits exactly in the main region or a slot (a few pixels of
    /// slack); null otherwise. After a plugin reload the window is left where the dock put it, and
    /// this lets the new session carry on from there instead of moving it again. A maximised window is
    /// never a match (its frame hangs 8px off every edge of the screen).
    /// </summary>
    public static (DockPlace Place, int Slot)? Where(DockLayout layout, Box window)
    {
        if (Matches(layout.Main, window))
            return (DockPlace.Main, 0);
        for (var i = 0; i < layout.Slots.Count; i++)
            if (Matches(layout.Slots[i], window))
                return (DockPlace.Dock, i);
        return null;
    }

    private const int Slack = 2;

    private static bool Matches(Box a, Box b) =>
        Math.Abs(a.Left - b.Left) <= Slack && Math.Abs(a.Top - b.Top) <= Slack
        && Math.Abs(a.Width - b.Width) <= Slack && Math.Abs(a.Height - b.Height) <= Slack;

    /// <summary>How long a swap into the main region waits after the render profile last changed the
    /// game's picture (3D resolution, upscaler).</summary>
    public static readonly TimeSpan RenderSettle = TimeSpan.FromMilliseconds(500);

    /// <summary>The longest a swap into the main region ever waits for the render profile.</summary>
    public static readonly TimeSpan RenderWaitLimit = TimeSpan.FromSeconds(3);

    /// <summary>
    /// A swap into the main region waits while the render profile is still turning the picture back
    /// up, and for <see cref="RenderSettle"/> after its last change, so the window is not resized in
    /// the same frames as the upscaler switch. Never longer than <see cref="RenderWaitLimit"/>.
    /// </summary>
    /// <param name="renderTurnedDown">The render profile still holds the picture down.</param>
    /// <param name="sinceRenderChange">Time since it last changed the picture; null if never.</param>
    /// <param name="waited">How long this swap has already waited.</param>
    public static bool HoldSwapIn(bool renderTurnedDown, TimeSpan? sinceRenderChange, TimeSpan waited) =>
        waited < RenderWaitLimit
        && (renderTurnedDown || sinceRenderChange is { } since && since < RenderSettle);

    /// <summary>
    /// The screen a <see cref="DockMode.Fill"/> window is maximised on: the chosen one while it is
    /// plugged in, else (Automatic, or a screen that is gone) the screen the window's centre is on,
    /// else the primary, else the first. -1 with no screens at all.
    /// </summary>
    public static int FillScreen(IReadOnlyList<Screen> screens, int choice, Box? window)
    {
        if (screens.Count == 0)
            return -1;
        if (choice >= 0 && choice < screens.Count)
            return choice;

        if (window is { } w)
        {
            var (x, y) = w.Centre;
            for (var i = 0; i < screens.Count; i++)
            {
                if (screens[i].Work.Contains(x, y))
                    return i;
            }
        }

        for (var i = 0; i < screens.Count; i++)
        {
            if (screens[i].Primary)
                return i;
        }

        return 0;
    }

    /// <summary>Where a window is put, un-maximised, just before it is maximised on a screen: Windows
    /// maximises a window on the screen its ordinary rectangle is on. Three quarters of the screen,
    /// centred - also the size the window takes if the player later un-maximises it.</summary>
    public static Box RestBox(Box work) =>
        new(work.Left + work.Width / 8, work.Top + work.Height / 8, work.Width * 3 / 4, work.Height * 3 / 4);

    /// <summary>A maximised window already on the wanted screen needs nothing done.</summary>
    public static bool FillsAlready(bool maximised, Box window, Box work)
    {
        var (x, y) = window.Centre;
        return maximised && work.Contains(x, y);
    }

    /// <summary>How long after the render profile writes a game setting an un-maximise is put down to the
    /// game rather than the player.</summary>
    public static readonly TimeSpan GameResizeWindow = TimeSpan.FromSeconds(5);

    /// <summary>
    /// A filled window that has just stopped being maximised was un-maximised BY THE GAME when the render
    /// profile wrote a setting moments before: the game then resizes its window to its saved windowed size
    /// (seen 2026-12-20 on Korha). Anything else is the player's doing and is left alone.
    /// </summary>
    public static bool GameUnmaximised(bool wasMaximised, bool maximised, DateTime? settingsChangedUtc, DateTime nowUtc) =>
        wasMaximised && !maximised
        && settingsChangedUtc is { } changed
        && nowUtc >= changed && nowUtc - changed <= GameResizeWindow;

    /// <summary>What this client's window should do now.</summary>
    /// <param name="focused">This client's window has the keyboard focus.</param>
    /// <param name="mainTakenByOther">Another client's window sits in the main region.</param>
    public static DockMove Decide(DockMode mode, DockPlace place, bool focused, bool mainTakenByOther)
    {
        switch (mode)
        {
            case DockMode.Docked:
                return place == DockPlace.Dock ? DockMove.Stay : DockMove.ToDock;

            case DockMode.Swap:
                if (focused)
                    return place == DockPlace.Main ? DockMove.Stay : DockMove.ToMain;

                // Out of focus. A click on another app, or on a docked bot that stays small, changes
                // nothing: the main window only gives way to a client that has taken its place.
                if (place == DockPlace.None)
                    return DockMove.ToDock;
                return place == DockPlace.Main && mainTakenByOther ? DockMove.ToDock : DockMove.Stay;

            default:
                return DockMove.Stay;
        }
    }
}
