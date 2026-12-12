using System;
using System.Collections.Generic;

namespace Charon.Features.Tweaks;

/// <summary>
/// The game's own help popups that open by themselves and can sit over an unattended character's screen.
/// Names are addon names from the game executable: <c>PlayGuide</c> and <c>RecommendList</c> are the windows
/// behind the game's own "show at login / on area change" options (UiConfig <c>PlayGuideLoginDisp</c>,
/// <c>RecommendLoginDisp</c> and their AreaChange twins), <c>HowTo</c> is the Active Help window, and
/// <c>HowToNotice</c> the small notice that announces a new one - optional, since it covers nothing.
/// <c>AchievementInfo</c> is "Achievements approaching completion" (UiConfig <c>AchievementAppealLoginDisp</c>);
/// its layout file holds that window's own text, Addon rows 3371-3373 (checked with Lumina, 2026-12-09, after
/// the user saw it left open at login).
/// The idea is XASlave's Hide Unnecessary Popups (AGPL: behaviour only).
/// </summary>
public static class HelpPopups
{
    public static readonly string[] Windows = ["PlayGuide", "RecommendList", "HowTo", "AchievementInfo"];
    public const string Notice = "HowToNotice";

    public static IReadOnlyList<string> ToClose(bool includeNotice) =>
        includeNotice ? [.. Windows, Notice] : Windows;
}

/// <summary>The System (Esc) menu, closed once it has stayed open longer than the character's limit.</summary>
public static class EscMenu
{
    public const string Addon = "SystemMenu";
    public const int MinSeconds = 10;
    public const int MaxSeconds = 600;

    public static int Clamp(int seconds) => Math.Clamp(seconds, MinSeconds, MaxSeconds);

    public static bool ShouldClose(DateTime? openSinceUtc, DateTime nowUtc, int seconds) =>
        openSinceUtc != null && nowUtc - openSinceUtc.Value >= TimeSpan.FromSeconds(Clamp(seconds));
}

/// <summary>How the aetheryte ticket prompt (Addon row 102686, "Use X to teleport free of charge?") is answered.</summary>
public enum TicketAnswer
{
    /// <summary>Not answered: the prompt waits for the player.</summary>
    Leave = 0,

    /// <summary>No - the teleport is paid for in gil and the tickets are kept.</summary>
    PayGil = 1,

    /// <summary>Yes - a ticket is used.</summary>
    UseTicket = 2,
}

/// <summary>
/// Recognises a game prompt by the fixed text of its sheet row: the row's TEXT pieces (everything between
/// its macros - the item name, the count) must all appear in the shown text, in order. Language-free, since
/// the pieces come from the client's own sheet. A row with no text pieces matches nothing.
/// </summary>
public static class PromptTemplate
{
    public static bool Matches(IReadOnlyList<string> pieces, string shown)
    {
        var any = false;
        var at = 0;
        foreach (var piece in pieces)
        {
            var trimmed = piece.Trim();
            if (trimmed.Length == 0)
                continue;

            var found = shown.IndexOf(trimmed, at, StringComparison.Ordinal);
            if (found < 0)
                return false;

            at = found + trimmed.Length;
            any = true;
        }

        return any;
    }
}

/// <summary>What to do after the game refused a teleport with "another teleport is already underway".</summary>
public enum TeleportLockAction
{
    /// <summary>Nothing: not ours to fix (a teleport really is under way, or no request to repeat).</summary>
    None,

    /// <summary>Ask for the same teleport again.</summary>
    Retry,

    /// <summary>Clear the client's pending-request flag, then ask again.</summary>
    ClearAndRetry,

    /// <summary>Retried enough; leave it and say so.</summary>
    GiveUp,
}

/// <summary>
/// The teleport lock: LogMessage 1665 "Unable to teleport. Another teleport is already underway." while
/// nothing is under way. XASlave's Clear Teleportation Lock answers it by retrying (AGPL: behaviour only).
/// The flag Charon clears is <c>Telepo.ActiveTeleportRequest</c>, which Charon's teleport-offer code already
/// knows to be set while a party teleport offer is pending - so it is cleared only when no offer dialog is
/// on screen. Whether that flag is THE lock is not proven; the service logs it each time.
/// </summary>
public static class TeleportLock
{
    public const uint LockedMessageId = 1665;
    public const int MaxAttempts = 2;
    public static readonly TimeSpan RequestWindow = TimeSpan.FromSeconds(3);

    public static TeleportLockAction Decide(DateTime? requestUtc, DateTime messageUtc, int attempts, bool busy,
        bool flagSet, bool offerShown)
    {
        if (requestUtc == null || messageUtc - requestUtc.Value > RequestWindow || busy)
            return TeleportLockAction.None;
        if (attempts >= MaxAttempts)
            return TeleportLockAction.GiveUp;

        return flagSet && !offerShown ? TeleportLockAction.ClearAndRetry : TeleportLockAction.Retry;
    }
}
