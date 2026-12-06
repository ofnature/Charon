using System;
using System.Collections.Generic;
using Charon.Features.Tweaks;
using Dalamud.Utility;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text.ReadOnly;

namespace Charon.Services.Game;

/// <summary>
/// Three small jobs for a character nobody is watching, each switched on per character
/// (<see cref="CharonConfig.UnattendedFor"/>; a new entry has all of them off):
///   - close the game's own help popups as they appear (<see cref="HelpPopups"/>);
///   - close the System (Esc) menu once it has been open longer than the character's limit;
///   - answer the aetheryte ticket prompt (Addon row 102686) the way the character is set to.
/// Each window is closed with <c>Close(true)</c>, what its own X does; the ticket prompt is answered with
/// its Yes / No button (<see cref="AtkClickHelper.ClickButton"/>, the shape auto login's Yes uses). Every
/// close and answer is logged at Info. The ideas are XASlave's (AGPL: behaviour only).
/// </summary>
public sealed unsafe class UnattendedHelper
{
    private const uint TicketPromptRow = 102686;
    private static readonly TimeSpan CloseEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan AnswerAfter = TimeSpan.FromMilliseconds(500);

    private readonly CharonConfig _config;
    private readonly Func<ulong> _contentId;
    private readonly IGameGui _gameGui;
    private readonly IDataManager _dataManager;
    private readonly IPluginLog _log;
    private readonly Dictionary<string, DateTime> _lastClose = new();

    private string[]? _ticketPieces;
    private DateTime? _escOpenSince;
    private nint _promptSeen;
    private DateTime _promptSeenUtc;
    private bool _promptAnswered;
    private int _closed;
    private string _last = string.Empty;

    public string Status { get; private set; } = "off";

    public UnattendedHelper(CharonConfig config, Func<ulong> contentId, IGameGui gameGui, IDataManager dataManager,
        IPluginLog log)
    {
        _config = config;
        _contentId = contentId;
        _gameGui = gameGui;
        _dataManager = dataManager;
        _log = log;
    }

    public void Update(DateTime nowUtc)
    {
        try
        {
            Tick(nowUtc);
        }
        catch (Exception ex)
        {
            Status = $"failed ({ex.Message})";
        }
    }

    private void Tick(DateTime nowUtc)
    {
        var id = _contentId();
        if (id == 0)
        {
            Status = "not logged in";
            return;
        }

        var setting = _config.UnattendedFor(id);
        var parts = new List<string>();

        if (setting.ClosePopups)
        {
            foreach (var name in HelpPopups.ToClose(setting.CloseHowToNotice))
                CloseIfShown(name, nowUtc);
            parts.Add($"popups closed {_closed}");
        }

        if (setting.CloseEscMenu)
        {
            var esc = Shown(EscMenu.Addon);
            _escOpenSince = esc == null ? null : _escOpenSince ?? nowUtc;
            if (esc != null && EscMenu.ShouldClose(_escOpenSince, nowUtc, setting.EscMenuSeconds))
            {
                esc->Close(true);
                _escOpenSince = null;
                Note($"closed the System menu after {EscMenu.Clamp(setting.EscMenuSeconds)}s");
            }

            parts.Add(_escOpenSince == null
                ? $"Esc menu after {EscMenu.Clamp(setting.EscMenuSeconds)}s"
                : $"Esc menu open {(nowUtc - _escOpenSince.Value).TotalSeconds:F0}s");
        }
        else
        {
            _escOpenSince = null;
        }

        var answer = (TicketAnswer)setting.TicketAnswer;
        if (answer != TicketAnswer.Leave)
        {
            AnswerTicketPrompt(answer, nowUtc);
            parts.Add(answer == TicketAnswer.UseTicket ? "ticket prompt: use a ticket" : "ticket prompt: pay gil");
        }

        Status = parts.Count == 0
            ? "off for this character"
            : string.Join(" · ", parts) + (_last.Length == 0 ? string.Empty : $" — last: {_last}");
    }

    private void CloseIfShown(string name, DateTime nowUtc)
    {
        var unit = Shown(name);
        if (unit == null)
            return;
        if (_lastClose.TryGetValue(name, out var last) && nowUtc - last < CloseEvery)
            return;

        _lastClose[name] = nowUtc;
        unit->Close(true);
        _closed++;
        Note($"closed {name}");
    }

    private void AnswerTicketPrompt(TicketAnswer answer, DateTime nowUtc)
    {
        var unit = Shown("SelectYesno");
        if (unit == null)
        {
            _promptSeen = 0;
            _promptAnswered = false;
            return;
        }

        if ((nint)unit != _promptSeen)
        {
            _promptSeen = (nint)unit;
            _promptSeenUtc = nowUtc;
            _promptAnswered = false;
        }

        if (_promptAnswered || nowUtc - _promptSeenUtc < AnswerAfter)
            return;

        var yesno = (AddonSelectYesno*)unit;
        var shown = yesno->PromptText == null ? string.Empty : yesno->PromptText->NodeText.ExtractText();
        _promptAnswered = true; // one look per prompt, matched or not
        if (!PromptTemplate.Matches(TicketPieces(), shown))
            return;

        var button = answer == TicketAnswer.UseTicket ? yesno->YesButton : yesno->NoButton;
        if (button == null || !AtkClickHelper.ClickButton(unit, button))
        {
            Note("the ticket prompt's button could not be pressed");
            return;
        }

        Note(answer == TicketAnswer.UseTicket ? "used a ticket for a teleport" : "paid gil for a teleport (ticket prompt answered No)");
    }

    /// <summary>The text pieces of Addon row 102686, between its macros (client language).</summary>
    private string[] TicketPieces()
    {
        if (_ticketPieces != null)
            return _ticketPieces;

        var pieces = new List<string>();
        if (_dataManager.GetExcelSheet<Lumina.Excel.Sheets.Addon>().TryGetRow(TicketPromptRow, out var row))
        {
            foreach (var payload in row.Text)
            {
                if (payload.Type == ReadOnlySePayloadType.Text)
                    pieces.Add(System.Text.Encoding.UTF8.GetString(payload.Body.Span));
            }
        }

        _ticketPieces = pieces.ToArray();
        _log.Debug($"Unattended: ticket prompt pieces [{string.Join(" | ", _ticketPieces)}]");
        return _ticketPieces;
    }

    private AtkUnitBase* Shown(string name)
    {
        var addon = _gameGui.GetAddonByName(name);
        if (addon.IsNull || !addon.IsVisible)
            return null;

        var unit = (AtkUnitBase*)addon.Address;
        return unit->IsReady ? unit : null;
    }

    private void Note(string what)
    {
        _last = $"{what} at {DateTime.Now:HH:mm:ss}";
        _log.Info($"Unattended: {what}");
    }
}
