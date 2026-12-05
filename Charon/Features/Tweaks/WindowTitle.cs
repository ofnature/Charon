namespace Charon.Features.Tweaks;

/// <summary>
/// The game window's title with the client's process id and the logged-in character added, so the
/// taskbar and alt-tab tell four clients apart: <c>25508 - FINAL FANTASY XIV - Korha Ishere</c>.
/// The idea and that shape are XASlave's Window Renamer (AGPL: behaviour only, no code).
/// </summary>
public static class WindowTitle
{
    /// <summary>The game's own title, and what the window is put back to.</summary>
    public const string Game = "FINAL FANTASY XIV";

    /// <summary>How many times in a row the title may be found changed by somebody else before Charon
    /// stops setting it: past that, two plugins are taking turns and the title would flicker.</summary>
    public const int MaxOverwrites = 5;

    public static string Compose(int processId, string? character, bool showProcessId, bool showCharacter)
    {
        var title = showProcessId ? $"{processId} - {Game}" : Game;
        return showCharacter && !string.IsNullOrWhiteSpace(character)
            ? $"{title} - {character.Trim()}"
            : title;
    }
}
