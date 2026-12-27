using System;

namespace Charon.Features.Gear.Meld;

/// <summary>
/// The chance an overmeld takes, by materia grade and overmeld socket, and how many materia that
/// costs. Pure.
///
/// Grades I–X are the game's own MateriaJoinRate sheet (read with Lumina from the game files on
/// 2026-12-20; MateriaJoinRateGatherCraft is identical): ten rows, NQ overmeld sockets 1–4 then HQ
/// sockets 1–4. The sheet stops at X; grades XI and XII are Teamcraft's table (MIT,
/// ffxiv-teamcraft/ffxiv-teamcraft, apps/client/src/app/lazy-data/static-data.ts
/// <c>dohdolMeldingRates</c>), whose first ten rows are the sheet's. The pattern holds throughout:
/// from grade V on, odd grades fit every overmeld socket and even grades only the first.
/// </summary>
public static class OvermeldOdds
{
    private static readonly int[][] Nq =
    {
        new[] { 80, 40, 20, 10 }, new[] { 72, 36, 18, 10 }, new[] { 60, 30, 16, 8 }, new[] { 48, 24, 12, 6 },
        new[] { 12, 6, 3, 2 }, new[] { 12, 0, 0, 0 }, new[] { 12, 6, 3, 2 }, new[] { 12, 0, 0, 0 },
        new[] { 12, 6, 3, 2 }, new[] { 12, 0, 0, 0 }, new[] { 12, 6, 3, 2 }, new[] { 12, 0, 0, 0 },
    };

    private static readonly int[][] Hq =
    {
        new[] { 90, 48, 28, 16 }, new[] { 82, 44, 26, 16 }, new[] { 70, 38, 22, 14 }, new[] { 58, 32, 20, 12 },
        new[] { 17, 10, 7, 5 }, new[] { 17, 0, 0, 0 }, new[] { 17, 10, 7, 5 }, new[] { 17, 0, 0, 0 },
        new[] { 17, 10, 7, 5 }, new[] { 17, 0, 0, 0 }, new[] { 17, 10, 7, 5 }, new[] { 17, 0, 0, 0 },
    };

    /// <summary>The most sockets an item can have (guaranteed + overmelds).</summary>
    public const int MaxSockets = 5;

    /// <summary>
    /// Percent chance a materia of <paramref name="grade"/> (1–12) takes in overmeld socket
    /// <paramref name="overmeldIndex"/> (0 = the first overmeld). A negative index is a guaranteed
    /// socket: 100. Anything off the table is 0.
    /// </summary>
    public static int Percent(int grade, int overmeldIndex, bool hq)
    {
        if (overmeldIndex < 0)
            return 100;
        var table = hq ? Hq : Nq;
        if (grade < 1 || grade > table.Length || overmeldIndex >= table[grade - 1].Length)
            return 0;
        return table[grade - 1][overmeldIndex];
    }

    /// <summary>Materia used on average until one takes (the geometric mean, 100 / percent).</summary>
    public static double Expected(int percent) => percent <= 0 ? double.PositiveInfinity : 100.0 / percent;

    /// <summary>Materia to have on hand to be <paramref name="sure"/> (0–1) that one takes.</summary>
    public static int SureCount(int percent, double sure = 0.9)
    {
        if (percent >= 100)
            return 1;
        if (percent <= 0)
            return int.MaxValue;
        var p = percent / 100.0;
        return (int)Math.Ceiling(Math.Log(1 - sure) / Math.Log(1 - p));
    }
}
