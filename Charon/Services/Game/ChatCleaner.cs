using System;
using System.Collections.Generic;
using System.Linq;
using Charon.Features.Tweaks;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace Charon.Services.Game;

/// <summary>
/// Keeps the server's login announcements (<see cref="LoginNotices"/>) and strangers' gold-seller adverts
/// (<see cref="GoldSellerAds"/>) out of chat, each on its own switch. A message is stopped before the game
/// shows it (<c>PreventOriginal</c>); only new messages are affected. Adverts are only looked for from
/// strangers - the game tags the sender, and anyone it marks as us, the party or the alliance is never touched,
/// nor any trusted fleet toon. Every hidden message is counted, logged at Info and kept in a short list for the
/// UI, so a wrongly hidden line can be seen and the rule fixed. Stands down while XASlave's Clean Chat is on in
/// this client. The idea is XASlave's (AGPL: behaviour and facts only).
/// </summary>
public sealed class ChatCleaner : IDisposable
{
    public const int Kept = 8;

    private readonly IChatGui _chat;
    private readonly CharonConfig _config;
    private readonly Func<string, bool> _isTrusted;
    private readonly XaSlaveSettings _xaSlave;
    private readonly IPluginLog _log;
    private readonly HashSet<string> _worlds;
    private readonly List<(DateTime At, ChatFilterKind Kind, string Sender, string Text)> _recent = new();
    private int _notices;
    private int _ads;

    public ChatCleaner(IChatGui chat, IDataManager data, CharonConfig config, Func<string, bool> isTrusted,
        XaSlaveSettings xaSlave, IPluginLog log)
    {
        _chat = chat;
        _config = config;
        _isTrusted = isTrusted;
        _xaSlave = xaSlave;
        _log = log;
        _worlds = data.GetExcelSheet<World>().Select(w => w.Name.ExtractText()).Where(n => n.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
        _chat.ChatMessage += OnChatMessage;
    }

    /// <summary>The last few hidden messages, newest first.</summary>
    public IReadOnlyList<(DateTime At, ChatFilterKind Kind, string Sender, string Text)> Recent => _recent;

    public string Status
    {
        get
        {
            if (!_config.HideLoginNoticesEnabled && !_config.HideGoldSellerAdsEnabled)
                return "off";
            if (_xaSlave.IsOn("CleanChatEnabled"))
                return "standing down — XASlave's Clean Chat is on in this client";
            var on = new List<string>();
            if (_config.HideLoginNoticesEnabled)
                on.Add($"login announcements ({_notices} hidden)");
            if (_config.HideGoldSellerAdsEnabled)
                on.Add($"gold-seller adverts ({_ads} hidden)");
            return "hiding " + string.Join(", ", on) + " this session";
        }
    }

    public void Dispose() => _chat.ChatMessage -= OnChatMessage;

    private void OnChatMessage(IHandleableChatMessage message)
    {
        try
        {
            if (!_config.HideLoginNoticesEnabled && !_config.HideGoldSellerAdsEnabled)
                return;
            var channel = (int)message.LogKind;
            var kind = ChatFilterKind.None;
            string sender = string.Empty;

            if (_config.HideLoginNoticesEnabled && LoginNotices.Channels.Contains(channel))
            {
                if (LoginNotices.AllRecognised(message.Message.TextValue, _worlds))
                    kind = ChatFilterKind.LoginNotice;
            }
            else if (_config.HideGoldSellerAdsEnabled && GoldSellerAds.Channels.Contains(channel)
                     && message.SourceKind is XivChatRelationKind.OtherPlayer or XivChatRelationKind.None)
            {
                sender = message.Sender.Payloads.OfType<PlayerPayload>().FirstOrDefault()?.PlayerName
                         ?? message.Sender.TextValue;
                if (!_isTrusted(sender) && GoldSellerAds.Looks(message.Message.TextValue))
                    kind = ChatFilterKind.GoldSellerAd;
            }

            if (kind == ChatFilterKind.None || _xaSlave.IsOn("CleanChatEnabled"))
                return;

            message.PreventOriginal();
            var text = message.Message.TextValue.Replace('\n', ' ');
            if (kind == ChatFilterKind.LoginNotice)
                _notices++;
            else
                _ads++;
            _recent.Insert(0, (DateTime.Now, kind, sender, text.Length > 160 ? text[..160] + "…" : text));
            if (_recent.Count > Kept)
                _recent.RemoveAt(_recent.Count - 1);
            _log.Info($"Chat filter: hid a {(kind == ChatFilterKind.LoginNotice ? "login announcement" : $"gold-seller advert from {sender}")} ({message.LogKind}): {text}");
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Chat filter: checking a message failed");
        }
    }
}
