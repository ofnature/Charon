using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Charon.Features.Tweaks;

/// <summary>Which of the three limits to use, lowest to highest. Saved by name in the config.</summary>
public enum FrameLimitTarget
{
    Lower = 0,
    Base = 1,
    Upper = 2,
    NoLimit = 3,
}

/// <summary>What the player is doing, for the foreground limit. The names are saved in the config:
/// add to this, never rename.</summary>
public enum FrameCondition
{
    Performance,
    Combat,
    Crafting,
    Cutscene,
    Duty,
    HighEndDuty,
    DutyRecorder,
    GroupPose,
    Estate,
    IslandSanctuary,
    QuestEvent,
}

/// <summary>One character's frame limits.</summary>
public sealed record FrameLimitChoice(
    bool Foreground,
    int Lower,
    int Base,
    int Upper,
    IReadOnlyDictionary<FrameCondition, FrameLimitTarget> Targets,
    bool Background,
    int BackgroundFps,
    bool BackgroundFullInCombat);

/// <param name="Fps">The limit to hold; null = no limit.</param>
public readonly record struct FrameLimitDecision(int? Fps, string Reason);

/// <summary>
/// Which frame limit applies right now. Three limits plus a choice per activity is Chill Frames'
/// idea (MidoriKami; AGPL, so only its behaviour was read and none of its code used): the highest
/// choice among what is going on wins, and with nothing going on it is the base limit. Two
/// differences: a high-end duty is not also "any duty" (there, its own choice could never be lower),
/// and "no limit" is one of the choices.
/// </summary>
public static class FrameLimitPolicy
{
    public const int MinForeground = 15;
    public const int MaxForeground = 240;

    /// <summary>Every plugin decides once per frame, so a bot below this barely reacts at all.</summary>
    public const int MinBackground = 10;
    public const int MaxBackground = 60;

    public const FrameLimitTarget DefaultTarget = FrameLimitTarget.Upper;

    /// <summary>A quick alt-tab is not "in the background"; the same wait as the render profile.</summary>
    public static readonly TimeSpan BackgroundDelay = BotRenderPolicy.ApplyDelay;

    public static int ClampForeground(int fps) => Math.Clamp(fps, MinForeground, MaxForeground);

    public static int ClampBackground(int fps) => Math.Clamp(fps, MinBackground, MaxBackground);

    /// <param name="backgroundFor">How long the window has been out of focus; null while focused.</param>
    /// <param name="inCombat">In combat, or only just out of it.</param>
    public static FrameLimitDecision Decide(FrameLimitChoice choice, TimeSpan? backgroundFor, bool inCombat,
        IReadOnlyCollection<FrameCondition> active)
    {
        if (backgroundFor is { } away && away >= BackgroundDelay)
        {
            if (!choice.Background)
                return new FrameLimitDecision(null, "in the background — no background limit set");
            if (inCombat && choice.BackgroundFullInCombat)
                return new FrameLimitDecision(null, "in the background, full speed in combat and for 10s after");
            return new FrameLimitDecision(ClampBackground(choice.BackgroundFps), "in the background");
        }

        if (!choice.Foreground)
            return new FrameLimitDecision(null, "playing — no foreground limit set");

        var target = FrameLimitTarget.Base;
        var why = "nothing on the list is going on";
        var first = true;
        foreach (var condition in active)
        {
            var wanted = TargetFor(choice, condition);
            if (!first && wanted <= target)
                continue;
            target = wanted;
            why = Label(condition);
            first = false;
        }

        return target switch
        {
            FrameLimitTarget.Lower => new FrameLimitDecision(ClampForeground(choice.Lower), $"lower limit ({why})"),
            FrameLimitTarget.Base => new FrameLimitDecision(ClampForeground(choice.Base), $"base limit ({why})"),
            FrameLimitTarget.Upper => new FrameLimitDecision(ClampForeground(choice.Upper), $"upper limit ({why})"),
            _ => new FrameLimitDecision(null, $"no limit ({why})"),
        };
    }

    public static FrameLimitTarget TargetFor(FrameLimitChoice choice, FrameCondition condition) =>
        choice.Targets.TryGetValue(condition, out var target) ? target : DefaultTarget;

    public static string Label(FrameCondition condition) => condition switch
    {
        FrameCondition.Performance => "Bard performance",
        FrameCondition.Combat => "Combat",
        FrameCondition.Crafting => "Crafting",
        FrameCondition.Cutscene => "Cutscenes",
        FrameCondition.Duty => "Duties (not high-end)",
        FrameCondition.HighEndDuty => "High-end duties",
        FrameCondition.DutyRecorder => "Duty recorder playback",
        FrameCondition.GroupPose => "Group pose",
        FrameCondition.Estate => "Inside an estate",
        FrameCondition.IslandSanctuary => "Island Sanctuary",
        FrameCondition.QuestEvent => "Quest events",
        _ => condition.ToString(),
    };
}

/// <summary>
/// When each frame may end, so that frames come at an even rate. Each due time is one period after
/// the last DUE time, not after the last wake-up, so oversleeping by half a millisecond does not add
/// up to a lower rate. A frame that ran late starts the count again from now: catching up would be a
/// burst of short frames, which is the stutter a limiter is meant to remove.
/// </summary>
public sealed class FramePacer
{
    private long _due;
    private int _fps;

    /// <summary>The clock value this frame may end at; <paramref name="now"/> or earlier = no wait.</summary>
    public long Next(long now, int? fps, long ticksPerSecond)
    {
        if (fps is not > 0)
        {
            _fps = 0;
            return now;
        }

        var period = ticksPerSecond / fps.Value;
        var next = _due + period;
        _due = fps.Value != _fps || next <= now || next - now > period ? now : next;
        _fps = fps.Value;
        return _due;
    }
}

/// <summary>The part of Chill Frames' settings file that Charon has a place for.</summary>
public sealed record ChillFramesSettings(int? Lower, int? Base, int? Upper, int? Background,
    IReadOnlyDictionary<FrameCondition, FrameLimitTarget> Targets)
{
    private static readonly Dictionary<string, FrameCondition> Names = new()
    {
        ["BardPerformanceTarget"] = FrameCondition.Performance,
        ["CombatTarget"] = FrameCondition.Combat,
        ["CraftingTarget"] = FrameCondition.Crafting,
        ["CutsceneTarget"] = FrameCondition.Cutscene,
        ["DutyTarget"] = FrameCondition.Duty,
        ["HighEndDutyTarget"] = FrameCondition.HighEndDuty,
        ["DutyRecorderPlaybackTarget"] = FrameCondition.DutyRecorder,
        ["GposeTarget"] = FrameCondition.GroupPose,
        ["EstateTarget"] = FrameCondition.Estate,
        ["IslandSanctuaryTarget"] = FrameCondition.IslandSanctuary,
        ["QuestEventTarget"] = FrameCondition.QuestEvent,
    };

    /// <summary>Null when there is nothing in it to bring over. A value missing from the file stays
    /// null (or out of <see cref="Targets"/>), so the importer leaves its own alone.</summary>
    public static ChillFramesSettings? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var targets = Names
                .Select(pair => (pair.Value, Number(root, "General", pair.Key)))
                .Where(pair => pair.Item2 is >= 0 and <= 2) // 0 lower, 1 base, 2 upper
                .ToDictionary(pair => pair.Value, pair => (FrameLimitTarget)pair.Item2!.Value);
            var settings = new ChillFramesSettings(
                Number(root, "Limiter", "LowerFramerateTarget"),
                Number(root, "Limiter", "BaseFramerateTarget"),
                Number(root, "Limiter", "UpperFramerateTarget"),
                Number(root, "IdleFpsTarget"),
                targets);
            return settings is { Lower: null, Base: null, Upper: null, Background: null, Targets.Count: 0 } ? null : settings;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int? Number(JsonElement element, params string[] path)
    {
        foreach (var name in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
                return null;
        }

        return element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var value) ? value : null;
    }
}
