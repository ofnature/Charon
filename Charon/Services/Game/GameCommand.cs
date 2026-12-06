using System;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Charon.Services.Game;

/// <summary>
/// Sends one of the GAME's own text commands (e.g. <c>/itemsort</c>) as if typed into the chat box, through
/// <c>UIModule.ProcessChatBoxEntry</c> - the path <see cref="PartyLeaderHelper"/> uses for <c>/leader</c>.
/// Dalamud's <c>ICommandManager.ProcessCommand</c> only reaches plugin commands. Callers build the text from
/// fixed words only; nothing typed by a player or read from the game is ever put in it.
/// </summary>
public static unsafe class GameCommand
{
    public static bool Send(string command, IPluginLog log)
    {
        try
        {
            var uiModule = UIModule.Instance();
            if (uiModule == null || command.Length == 0 || command[0] != '/')
                return false;

            var message = stackalloc Utf8String[1];
            message->Ctor();
            try
            {
                message->SetString(command);
                if (message->Length == 0)
                    return false;
                uiModule->ProcessChatBoxEntry(message, nint.Zero, false);
                return true;
            }
            finally
            {
                message->Dtor();
            }
        }
        catch (Exception ex)
        {
            log.Warning(ex, "Game command '{0}' failed", command);
            return false;
        }
    }
}
