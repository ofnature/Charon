using System;
using System.Collections.Generic;
using Charon.Services.Game;
using Dalamud.Plugin.Services;
using Moq;
using Xunit;

namespace Charon.Tests.Features.Dailies;

public class AllowanceReaderTests
{
    // What an open Timers window leaves in the value array (label, row kind, value).
    private static readonly IReadOnlyList<(bool IsText, string Text)> TimersValues =
    [
        (true, "Next Mission Allowance"), (false, "2"), (true, " 14:02 Remaining  (9/26 15:00)"),
        (true, "Fashion Report"), (false, "1"), (true, "Available Now"),
        (true, "Doman Enclave"), (false, "1"), (true, "Available Now"),
        (true, "Next Leve Allowance"), (false, "2"), (true, " 2:02 Remaining  (9/26 15:00)"),
    ];

    /// <summary>A dump whose last read was the Timers window, in a client where every window is now closed.</summary>
    private static WindowTextDump AfterTimersClosed()
    {
        var dump = new WindowTextDump(new Mock<IGameGui>().Object, new Mock<IPluginLog>().Object);
        typeof(WindowTextDump).GetProperty(nameof(WindowTextDump.ValueTexts))!.SetValue(dump, TimersValues);
        return dump;
    }

    [Fact]
    public void AClosedWindow_DoesNotAnswerWithTheLastWindowsValues()
    {
        var dump = AfterTimersClosed();

        Assert.Empty(dump.Read("ContentsInfo"));
        Assert.Empty(dump.ValueTexts);
    }

    [Fact]
    public void AClosedTimersWindow_IsNotFoundAgainInItsOwnLeftovers()
    {
        var reader = new AllowanceReader(AfterTimersClosed(), new Mock<IPluginLog>().Object);

        reader.Update(new DateTime(2026, 12, 23, 20, 17, 14, DateTimeKind.Utc));

        Assert.Equal(string.Empty, reader.Addon);
        Assert.Empty(reader.Lines);
        Assert.Equal(DateTime.MinValue, reader.SeenUtc);
    }
}
