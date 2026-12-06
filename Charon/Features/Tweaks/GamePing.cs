using System.Collections.Generic;
using System.Linq;

namespace Charon.Features.Tweaks;

/// <summary>
/// Which of the client's connections to ping, and the figure to show. The game talks to its servers
/// on TCP ports 54992-55551; the lobby uses the low ones (54994 seen live), the world servers 55006 and
/// up (55022 and 55025 seen live, 2026-12-05). Those servers answer ICMP echo (~80 ms from this PC),
/// so the figure is a plain ping to the world server: the network's round trip, not the game's own
/// processing time on top of it.
/// </summary>
public static class GamePing
{
    public const int FirstGamePort = 54992;
    public const int FirstWorldPort = 55006;
    public const int LastGamePort = 55551;

    /// <summary>How many recent answers the shown figure averages.</summary>
    public const int Window = 3;

    public static bool IsGamePort(int port) => port is >= FirstGamePort and <= LastGamePort;

    /// <summary>The server to ping from the client's open connections: a world server if there is one,
    /// else the lobby, else null. Several connections to one address count for it.</summary>
    public static string? Choose(IEnumerable<(string Address, int Port)> connections)
    {
        var game = connections.Where(c => IsGamePort(c.Port)).ToList();
        if (game.Count == 0)
            return null;
        var world = game.Where(c => c.Port >= FirstWorldPort).ToList();
        return (world.Count > 0 ? world : game)
            .GroupBy(c => c.Address)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .First().Key;
    }

    public static string Format(int? milliseconds) => milliseconds is { } ms ? $"Ping: {ms} ms" : "Ping: -";
}

/// <summary>The average of the last few answers. Unanswered pings are skipped, but once
/// <see cref="GamePing.Window"/> in a row go unanswered there is no figure.</summary>
public sealed class PingAverage
{
    private readonly Queue<int> _answers = new();
    private int _missedInARow;

    public int? Value => _missedInARow >= GamePing.Window || _answers.Count == 0
        ? null
        : (int)System.Math.Round(_answers.Average());

    public void Add(int? roundTripMs)
    {
        if (roundTripMs is not { } ms)
        {
            _missedInARow++;
            return;
        }

        _missedInARow = 0;
        _answers.Enqueue(ms);
        while (_answers.Count > GamePing.Window)
            _answers.Dequeue();
    }

    public void Clear()
    {
        _answers.Clear();
        _missedInARow = 0;
    }
}
