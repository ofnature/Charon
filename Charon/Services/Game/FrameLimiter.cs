using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Charon.Features.Tweaks;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.MJI;
using Lumina.Excel.Sheets;

namespace Charon.Services.Game;

/// <summary>
/// Holds this client to a frame rate: one for while it is being played, one for the background. The
/// rules are <see cref="FrameLimitPolicy"/>; this reads what is going on and waits out the rest of
/// each frame. It can only lower the rate, and any other limit still applies — the lowest wins.
///
/// It has a Framework.Update handler of its own, on purpose. Dalamud warns (at most every 30s) when
/// a handler takes over 50 ms, which a limit under about 20 fps does; in Charon's main handler that
/// warning would hide a real slow frame.
/// </summary>
public sealed unsafe class FrameLimiter : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);

    private readonly ICondition _condition;
    private readonly IClientState _clientState;
    private readonly IDataManager _data;
    private readonly CharonConfig _config;
    private readonly Func<ulong> _contentId;
    private readonly FrameWatch _frames;
    private readonly Func<bool> _inCombat;
    private readonly Func<bool> _sweepRunning;
    private readonly string _chillFramesFile;
    private readonly FramePacer _pacer = new();
    private readonly FrameWait _wait = new();
    private readonly HashSet<FrameCondition> _active = new();

    private DateTime _nextUtc;
    private DateTime? _backgroundSinceUtc;
    private uint _dutyId;
    private bool _dutyIsHighEnd;

    public FrameLimiter(ICondition condition, IClientState clientState, IDataManager data,
        IDalamudPluginInterface pluginInterface, CharonConfig config, Func<ulong> contentId, FrameWatch frames,
        Func<bool> inCombat, Func<bool> sweepRunning)
    {
        _condition = condition;
        _clientState = clientState;
        _data = data;
        _config = config;
        _contentId = contentId;
        _frames = frames;
        _inCombat = inCombat;
        _sweepRunning = sweepRunning;
        _chillFramesFile = Path.Combine(pluginInterface.ConfigFile.DirectoryName ?? string.Empty,
            "ChillFrames", "System.config.json");
    }

    /// <summary>The limit being held, or null.</summary>
    public int? Limit { get; private set; }

    public string Status { get; private set; } = "not started";

    public bool IsActive(FrameCondition condition) => _active.Contains(condition);

    /// <summary>This client's Chill Frames settings, or null when there are none to bring over.</summary>
    public ChillFramesSettings? ReadChillFrames()
    {
        try
        {
            return File.Exists(_chillFramesFile) ? ChillFramesSettings.FromJson(File.ReadAllText(_chillFramesFile)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public bool HasChillFrames => File.Exists(_chillFramesFile);

    public void Dispose() => _wait.Dispose();

    public void OnFrameworkUpdate(IFramework framework)
    {
        var nowUtc = DateTime.UtcNow;
        var away = _frames.WindowKnown && !_frames.IsFocused;
        if (away != _backgroundSinceUtc.HasValue)
        {
            _backgroundSinceUtc = away ? nowUtc : null;
            _nextUtc = nowUtc; // a click into the window is answered on this frame
        }

        if (nowUtc >= _nextUtc)
        {
            _nextUtc = nowUtc + Interval;
            Decide(nowUtc);
        }

        // Never while loading: the load itself runs on these frames.
        var limit = Loading ? null : Limit;
        _wait.Until(_pacer.Next(Stopwatch.GetTimestamp(), limit, Stopwatch.Frequency));
    }

    private bool Loading => _condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51];

    private void Decide(DateTime nowUtc)
    {
        Limit = null;
        var contentId = _contentId();
        if (contentId == 0)
        {
            _active.Clear();
            Status = "not logged in";
            return;
        }

        ReadConditions();
        if (_sweepRunning())
        {
            Status = "standing down — the performance sweep sets its own frame rates";
            return;
        }

        var setting = _config.FrameLimitFor(contentId);
        if (!setting.ForegroundEnabled && !setting.BackgroundEnabled)
        {
            Status = "off for this character";
            return;
        }

        var decision = FrameLimitPolicy.Decide(setting.ToChoice(),
            _backgroundSinceUtc is { } since ? nowUtc - since : null, _inCombat(), _active);
        Limit = decision.Fps;
        Status = (decision.Fps is { } fps ? $"holding {fps} fps — {decision.Reason}" : decision.Reason)
                 + (Loading ? " · paused while loading" : string.Empty)
                 + (_frames.ChillFramesLoaded ? " · Chill Frames is loaded too, so the lower of the two limits applies" : string.Empty)
                 + (_wait.Precise ? string.Empty : " · no high-resolution timer, so the rate may be uneven");
    }

    private void ReadConditions()
    {
        _active.Clear();
        void Set(FrameCondition condition, bool on)
        {
            if (on)
                _active.Add(condition);
        }

        Set(FrameCondition.Performance, _condition[ConditionFlag.Performing]);
        Set(FrameCondition.Combat, _condition[ConditionFlag.InCombat]);
        Set(FrameCondition.Crafting, _condition[ConditionFlag.Crafting] || _condition[ConditionFlag.PreparingToCraft]
                                     || _condition[ConditionFlag.ExecutingCraftingAction]);
        Set(FrameCondition.Cutscene, _condition[ConditionFlag.OccupiedInCutSceneEvent]
                                     || _condition[ConditionFlag.WatchingCutscene]
                                     || _condition[ConditionFlag.WatchingCutscene78]);
        Set(FrameCondition.DutyRecorder, _condition[ConditionFlag.DutyRecorderPlayback]);
        Set(FrameCondition.QuestEvent, _condition[ConditionFlag.OccupiedInQuestEvent]);
        Set(FrameCondition.GroupPose, _clientState.IsGPosing);

        var housing = HousingManager.Instance();
        Set(FrameCondition.Estate, housing != null && housing->IsInside());
        var island = MJIManager.Instance();
        Set(FrameCondition.IslandSanctuary, island != null && island->IsPlayerInSanctuary);

        var inDuty = _condition[ConditionFlag.BoundByDuty] || _condition[ConditionFlag.BoundByDuty56]
                                                           || _condition[ConditionFlag.BoundByDuty95];
        var highEnd = inDuty && HighEndDuty();
        Set(FrameCondition.Duty, inDuty && !highEnd);
        Set(FrameCondition.HighEndDuty, highEnd);
    }

    private bool HighEndDuty()
    {
        var id = (uint)GameMain.Instance()->CurrentContentFinderConditionId;
        if (id != _dutyId)
        {
            _dutyId = id;
            _dutyIsHighEnd = id != 0
                             && _data.GetExcelSheet<ContentFinderCondition>().TryGetRow(id, out var duty)
                             && duty.HighEndDuty;
        }

        return _dutyIsHighEnd;
    }
}
