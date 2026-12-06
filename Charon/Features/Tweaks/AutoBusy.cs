using System;
using System.Collections.Generic;
using System.Linq;

namespace Charon.Features.Tweaks;

/// <summary>What Auto Busy asks the game for this tick (sent as the game's own <c>/busy on</c> / <c>/busy off</c>).</summary>
public enum BusyCommand
{
    None,
    On,
    Off,
}

/// <summary>
/// Game facts about the Busy online status, read with Lumina. OnlineStatus row 12 is "Busy"; TextCommand
/// 231 is <c>/busy [on|off]</c>. Busy turns away trade requests (LogMessage 48), party invites (334, and the
/// variants 3034 / 4607 / 7333 / 7644), tells (49), friend requests and linkshell invites - and a Busy
/// character cannot invite anyone either (4621 / 7342). The fleet needs the trades and invites, which is why
/// Auto Busy lifts itself when one of them is refused (<see cref="AutoBusyState.Release"/>).
/// </summary>
public static class BusyMessages
{
    public const int OnlineStatusId = 12;

    /// <summary>The other player is Busy: a trade request or a party invite was refused.</summary>
    public static readonly uint[] TheyAreBusy = [48, 334, 3034, 4607, 7333, 7644];

    /// <summary>We are Busy: our own party invite was refused.</summary>
    public static readonly uint[] WeAreBusy = [4621, 7342];

    public static bool IsTheyAreBusy(uint logMessageId) => TheyAreBusy.Contains(logMessageId);

    public static bool IsWeAreBusy(uint logMessageId) => WeAreBusy.Contains(logMessageId);
}

/// <summary>
/// Keeps one character's online status on Busy, the way XASlave's Auto Busy Status does (AGPL: behaviour
/// only), without ever touching Busy the player set: Busy that was already on when Charon looked is left
/// alone, and only Busy Charon put on is ever taken off.
///
/// <see cref="Release"/> lifts Charon's Busy for <see cref="ReleaseFor"/> so a fleet invite or trade can get
/// through; it comes back by itself afterwards. Busy that disappears without Charon asking (the player
/// typed <c>/busy off</c>, or the game dropped it) is not put straight back: Charon waits
/// <see cref="PauseAfterOutsideChange"/>, so it never fights the player. Every command is confirmed against
/// the game's own flag; three that do not take stop it, with the reason in <see cref="Status"/>.
/// </summary>
public sealed class AutoBusyState
{
    public static readonly TimeSpan ReleaseFor = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan ConfirmWithin = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan PauseAfterOutsideChange = TimeSpan.FromMinutes(10);
    public const int MaxFailures = 3;

    private BusyCommand _pending;
    private DateTime _pendingAtUtc;
    private int _failures;
    private DateTime _nextTryUtc;

    public AutoBusyState(bool appliedByUs) => AppliedByUs = appliedByUs;

    /// <summary>Busy is on and Charon put it there.</summary>
    public bool AppliedByUs { get; private set; }

    public DateTime? ReleaseUntilUtc { get; private set; }
    public DateTime? PausedUntilUtc { get; private set; }
    public bool GaveUp { get; private set; }
    public string Status { get; private set; } = "off";

    /// <summary>Lift Charon's Busy for <see cref="ReleaseFor"/> from now (a later call extends it).</summary>
    public void Release(DateTime nowUtc)
    {
        var until = nowUtc + ReleaseFor;
        if (ReleaseUntilUtc == null || until > ReleaseUntilUtc)
            ReleaseUntilUtc = until;
    }

    public bool Releasing(DateTime nowUtc) => ReleaseUntilUtc != null && nowUtc < ReleaseUntilUtc;

    /// <param name="enabled">Auto Busy is on for this character.</param>
    /// <param name="busyNow">The game's own Busy flag.</param>
    public BusyCommand Tick(bool enabled, bool busyNow, DateTime nowUtc)
    {
        if (_pending != BusyCommand.None)
        {
            var wanted = _pending == BusyCommand.On;
            if (busyNow == wanted)
            {
                AppliedByUs = wanted;
                _pending = BusyCommand.None;
                _failures = 0;
            }
            else if (nowUtc - _pendingAtUtc < ConfirmWithin)
            {
                Status = wanted ? "asked for Busy — waiting for the game" : "asked to lift Busy — waiting for the game";
                return BusyCommand.None;
            }
            else
            {
                _pending = BusyCommand.None;
                _failures++;
                _nextTryUtc = nowUtc + RetryAfter;
                if (_failures >= MaxFailures)
                    GaveUp = true;
            }
        }

        if (!enabled)
        {
            ReleaseUntilUtc = null;
            PausedUntilUtc = null;
            if (AppliedByUs && busyNow && _failures < MaxFailures)
            {
                if (nowUtc < _nextTryUtc)
                    return BusyCommand.None;
                Status = "switched off — taking Charon's Busy off";
                return Send(BusyCommand.Off, nowUtc);
            }

            AppliedByUs = false;
            GaveUp = false;
            _failures = 0;
            _nextTryUtc = default;
            Status = "off";
            return BusyCommand.None;
        }

        if (GaveUp)
        {
            Status = $"stopped — the game did not take /busy {MaxFailures} times in a row (switch off and on to retry)";
            return BusyCommand.None;
        }

        if (nowUtc < _nextTryUtc)
        {
            Status = $"the game did not take /busy — trying again in {(_nextTryUtc - nowUtc).TotalSeconds:F0}s";
            return BusyCommand.None;
        }

        if (ReleaseUntilUtc != null && nowUtc >= ReleaseUntilUtc)
            ReleaseUntilUtc = null;
        var releasing = ReleaseUntilUtc != null;

        if (busyNow)
        {
            if (!AppliedByUs)
            {
                Status = "already Busy (not set by Charon) — left alone";
                return BusyCommand.None;
            }

            if (releasing)
            {
                Status = "lifting Busy for the fleet";
                return Send(BusyCommand.Off, nowUtc);
            }

            Status = "Busy";
            return BusyCommand.None;
        }

        if (AppliedByUs)
        {
            // Gone without Charon asking: the player, or the game. Do not fight it.
            AppliedByUs = false;
            PausedUntilUtc = nowUtc + PauseAfterOutsideChange;
        }

        if (releasing)
        {
            Status = $"lifted for the fleet until {ReleaseUntilUtc!.Value.ToLocalTime():HH:mm:ss}";
            return BusyCommand.None;
        }

        if (PausedUntilUtc != null && nowUtc < PausedUntilUtc)
        {
            Status = $"Busy was turned off outside Charon — back on at {PausedUntilUtc.Value.ToLocalTime():HH:mm}";
            return BusyCommand.None;
        }

        PausedUntilUtc = null;
        Status = "setting Busy";
        return Send(BusyCommand.On, nowUtc);
    }

    private BusyCommand Send(BusyCommand command, DateTime nowUtc)
    {
        _pending = command;
        _pendingAtUtc = nowUtc;
        return command;
    }
}

/// <summary>
/// Which fleet toons have said they hold Charon's Busy (relay <c>charon.busy</c> "busy" frames, sent while it
/// is on and every minute). A toon not heard from for <see cref="Expiry"/> is no longer counted.
/// </summary>
public sealed class BusyFleetBoard
{
    public static readonly TimeSpan Expiry = TimeSpan.FromSeconds(95);

    private readonly Dictionary<string, DateTime> _heard = new(StringComparer.OrdinalIgnoreCase);

    public void Heard(string name, DateTime nowUtc)
    {
        if (name.Length > 0)
            _heard[name] = nowUtc;
    }

    public bool IsBusy(string name, DateTime nowUtc) =>
        _heard.TryGetValue(name, out var at) && nowUtc - at < Expiry;

    public IReadOnlyList<string> Names(DateTime nowUtc) =>
        _heard.Where(p => nowUtc - p.Value < Expiry).Select(p => p.Key).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
}
