using System;

namespace Charon.Features.Tweaks;

/// <summary>
/// The named Windows locks (mutexes) behind the game's limit of two clients. At startup each client
/// takes the first free one of <c>…_ffxiv_game00</c> and <c>…_ffxiv_game01</c>, and one that finds
/// both taken does not start (read in the 2026.11.03 game executable: one place uses the name, and
/// the number of locks is a stored 2). The shared <c>…_ffxiv_game_common</c> lock is not part of
/// that limit and is never touched.
/// </summary>
public static class GameLock
{
    /// <summary>What Windows calls a mutex.</summary>
    public const string ObjectType = "Mutant";

    private const string NumberedName = "6AA83AB5-BAC4-4a36-9F66-A309770760CB_ffxiv_game";

    /// <summary>Whether this is one of the numbered locks. Windows gives the full object path, so
    /// only the end is compared, and it must be the name followed by exactly two digits.</summary>
    public static bool IsNumbered(string? objectName)
    {
        if (objectName == null || objectName.Length < NumberedName.Length + 2)
            return false;

        return char.IsAsciiDigit(objectName[^1]) && char.IsAsciiDigit(objectName[^2])
                                                 && objectName[..^2].EndsWith(NumberedName, StringComparison.Ordinal);
    }

    /// <summary>"game00" from the full object path.</summary>
    public static string ShortName(string objectName) => objectName[(objectName.LastIndexOf('_') + 1)..];
}
