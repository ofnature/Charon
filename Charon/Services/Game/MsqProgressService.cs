using System;
using System.Collections.Generic;
using System.Linq;
using Charon.Features.Tweaks;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace Charon.Services.Game;

/// <summary>
/// Adds the main scenario progress after the next quest's name in the game's scenario guide
/// (<c>ScenarioTree</c>): <c>A Rush of Cold Wind (3 / 99.7%)</c>. The quest comes from the guide's own
/// agent; the count from <see cref="MsqProgress"/> over the Quest sheet's two main scenario journal
/// sections (0 = A Realm Reborn through Endwalker, 1 = Dawntrail; 1,050 quests on 2026-12-05) and the
/// game's own completion record, re-measured every 30s or when the quest changes. The guide's line is
/// found by its TEXT, never by a node id, and only that line is ever rewritten; switching the feature
/// off or unloading puts the plain name back. Stands down while XASlave's MSQ progress is on.
/// </summary>
public sealed unsafe class MsqProgressService : IDisposable
{
    private const string AddonName = "ScenarioTree";
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan MeasureEvery = TimeSpan.FromSeconds(30);

    private readonly Func<bool> _enabled;
    private readonly IDataManager _data;
    private readonly IGameGui _gameGui;
    private readonly IClientState _clientState;
    private readonly XaSlaveSettings _xaSlave;
    private readonly IPluginLog _log;

    private List<MsqQuest>? _quests;
    private DateTime _nextCheckUtc;
    private DateTime _nextMeasureUtc;
    private uint _measuredFor;
    private MsqStanding? _standing;
    private string? _rewrittenName;

    public string Status { get; private set; } = "off";

    public MsqProgressService(Func<bool> enabled, IDataManager data, IGameGui gameGui, IClientState clientState,
        XaSlaveSettings xaSlave, IPluginLog log)
    {
        _enabled = enabled;
        _data = data;
        _gameGui = gameGui;
        _clientState = clientState;
        _xaSlave = xaSlave;
        _log = log;
    }

    public void Update(DateTime nowUtc)
    {
        if (nowUtc < _nextCheckUtc)
            return;
        _nextCheckUtc = nowUtc + CheckEvery;

        try
        {
            Tick(nowUtc);
        }
        catch (Exception ex)
        {
            Status = $"failed ({ex.Message})";
            _log.Warning(ex, "MSQ progress: update failed");
            _nextCheckUtc = nowUtc + TimeSpan.FromSeconds(10);
        }
    }

    public void Dispose()
    {
        try
        {
            PutBack();
        }
        catch
        {
            // unloading with the UI half torn down: nothing more to do
        }
    }

    private void Tick(DateTime nowUtc)
    {
        if (!_enabled())
        {
            PutBack();
            Status = "off";
            return;
        }

        if (_xaSlave.IsOn("AutoDisplayMsqProgressEnabled"))
        {
            _rewrittenName = null; // the line is XASlave's now
            Status = "standing down — XASlave's MSQ progress is on in this client";
            return;
        }

        if (!_clientState.IsLoggedIn)
        {
            _standing = null;
            Status = "not logged in";
            return;
        }

        var agent = AgentScenarioTree.Instance();
        if (agent == null || agent->Data == null)
        {
            Status = "the scenario guide has no data yet";
            return;
        }

        var id = (uint)agent->Data->MainScenarioQuestIds[0];
        if (id == 0)
        {
            PutBack();
            Status = "the guide shows no main scenario quest";
            return;
        }

        var row = id < 0x10000 ? id + 0x10000 : id;
        _quests ??= LoadQuests();
        if (row != _measuredFor || nowUtc >= _nextMeasureUtc || _standing == null)
        {
            _standing = MsqProgress.Measure(_quests, q => QuestManager.IsQuestComplete(q));
            _measuredFor = row;
            _nextMeasureUtc = nowUtc + MeasureEvery;
        }

        var name = QuestName(row);
        if (name.Length == 0)
        {
            Status = $"quest {row} has no name in the sheet";
            return;
        }

        if (_rewrittenName != null && _rewrittenName != name)
            PutBack(); // the guide moved on to another quest

        var standing = _standing.Value;
        var wanted = name + standing.Suffix;
        var summary = $"{name}: {standing.Remaining} left, {standing.Completed} done ({standing.Percent:0.0}%)";

        var unit = Visible();
        if (unit == null)
        {
            Status = $"{summary} — the scenario guide is not on screen";
            return;
        }

        var node = FindLine(unit, name);
        if (node == null)
        {
            Status = $"{summary} — the guide does not show that name";
            return;
        }

        if (node->NodeText.ExtractText() != wanted)
            node->SetText(wanted);
        _rewrittenName = standing.Suffix.Length > 0 ? name : null;
        Status = $"{summary} — shown in the guide";
    }

    /// <summary>The plain name back on the line we rewrote, if the guide is still showing it.</summary>
    private void PutBack()
    {
        if (_rewrittenName == null)
            return;
        var unit = Visible();
        var node = unit != null ? FindLine(unit, _rewrittenName) : null;
        if (node != null && node->NodeText.ExtractText() != _rewrittenName)
            node->SetText(_rewrittenName);
        _rewrittenName = null;
    }

    private AtkUnitBase* Visible()
    {
        var unit = (AtkUnitBase*)_gameGui.GetAddonByName(AddonName).Address;
        return unit != null && unit->IsReady && unit->IsVisible ? unit : null;
    }

    /// <summary>The text node showing exactly the quest's name, or the name with our suffix after it.
    /// Looked for in the window's own nodes and one level into its components.</summary>
    private static AtkTextNode* FindLine(AtkUnitBase* unit, string name)
    {
        var found = Search(&unit->UldManager, name, true);
        return found;
    }

    private static AtkTextNode* Search(AtkUldManager* manager, string name, bool descend)
    {
        if (manager == null || manager->NodeList == null)
            return null;
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null)
                continue;
            var text = node->GetAsAtkTextNode();
            if (text != null)
            {
                var shown = text->NodeText.ExtractText();
                if (shown == name || shown.StartsWith(name + " (", StringComparison.Ordinal))
                    return text;
                continue;
            }

            if (!descend)
                continue;
            var component = node->GetAsAtkComponentNode();
            if (component != null && component->Component != null)
            {
                var inner = Search(&component->Component->UldManager, name, false);
                if (inner != null)
                    return inner;
            }
        }

        return null;
    }

    private string QuestName(uint row) =>
        _data.GetExcelSheet<Quest>().GetRowOrDefault(row) is { } quest ? quest.Name.ExtractText() : string.Empty;

    private List<MsqQuest> LoadQuests()
    {
        var sheet = _data.GetExcelSheet<Quest>();
        var main = sheet.Where(q => q.RowId != 0
                                    && q.JournalGenre.IsValid
                                    && q.JournalGenre.Value.JournalCategory.IsValid
                                    && q.JournalGenre.Value.JournalCategory.Value.JournalSection.RowId <= 1
                                    && !q.Name.IsEmpty)
            .ToList();
        var ids = main.Select(q => q.RowId).ToHashSet();
        var quests = main.Select(q => new MsqQuest(
                q.RowId,
                q.PreviousQuest.Select(p => p.RowId).Where(ids.Contains).ToArray(),
                q.PreviousQuestJoin == 2))
            .ToList();
        _log.Info($"MSQ progress: {quests.Count} main scenario quests in the game data");
        return quests;
    }
}
