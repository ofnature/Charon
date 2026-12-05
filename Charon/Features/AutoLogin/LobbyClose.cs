namespace Charon.Features.AutoLogin;

/// <summary>
/// A lobby error that is answered by closing the client instead of logging in again. The code is the
/// row of the game's Error sheet; the number printed on the box is a different one.
/// </summary>
/// <param name="ShownAs">The number on the game's error box.</param>
/// <param name="Relaunch">Whether starting the client again can help (if that is switched on).</param>
public readonly record struct LobbyClose(uint ShownAs, string Reason, bool Relaunch)
{
    /// <summary>Null for an error that is retried as usual.</summary>
    public static LobbyClose? For(uint code) => (code & 0xFFFF) switch
    {
        // "The lobby server connection has encountered an error." Seen 2026-11-25: Korha's client
        // failed the lobby every four seconds for two hours while Saar, on the same PC, logged in
        // that minute; the user confirms exiting is the only fix.
        13001 => new LobbyClose(5006,
            "the lobby server connection failed (error 5006) — only a fresh client gets past that, so the client was closed",
            Relaunch: true),

        // "All Worlds are currently undergoing maintenance. Please try logging in later." Seen
        // 2026-12-01: both clients retried it for three minutes, then sat on the box. Never
        // relaunched: maintenance takes hours and every relaunch is a real account login.
        13200 => new LobbyClose(1015,
            "all Worlds are undergoing maintenance (error 1015), so the client was closed",
            Relaunch: false),

        _ => null,
    };
}
