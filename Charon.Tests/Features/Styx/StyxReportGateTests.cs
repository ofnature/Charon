using Charon.Features.Styx;

namespace Charon.Tests.Features.Styx;

public class StyxReportGateTests
{
    private static readonly DateTime T = new(2026, 12, 13, 3, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void AReport_IsCleanedToOneLine()
    {
        var gate = new StyxReportGate();

        var admitted = gate.Admit(T, "  SealBreaker ", "farm stopped:\n  Poetics capped (2,000/2,000)  ");

        Assert.Equal(("SealBreaker", "farm stopped: Poetics capped (2,000/2,000)"), admitted);
    }

    [Theory]
    [InlineData("", "text")]
    [InlineData("SealBreaker", "   ")]
    [InlineData(null, "text")]
    [InlineData("SealBreaker", null)]
    public void AnEmptySourceOrText_IsRefused(string? source, string? text) =>
        Assert.Null(new StyxReportGate().Admit(T, source, text));

    [Fact]
    public void ALongText_IsCut()
    {
        var admitted = new StyxReportGate().Admit(T, "Odysseus", new string('x', 1000));

        Assert.NotNull(admitted);
        Assert.Equal(StyxReportGate.MaxTextLength, admitted.Value.Text.Length);
        Assert.EndsWith("…", admitted.Value.Text);
    }

    [Fact]
    public void TheSameSentence_IsDroppedForAMinute()
    {
        var gate = new StyxReportGate();

        Assert.NotNull(gate.Admit(T, "SealBreaker", "farm stopped"));
        Assert.Null(gate.Admit(T.AddSeconds(30), "sealbreaker", "farm stopped"));
        Assert.NotNull(gate.Admit(T.AddSeconds(30), "SealBreaker", "farm stopped: error"));
        Assert.NotNull(gate.Admit(T.AddSeconds(61), "SealBreaker", "farm stopped"));
    }

    [Fact]
    public void ALoopingPlugin_CannotFloodTheChannel()
    {
        var gate = new StyxReportGate();
        for (var i = 0; i < StyxReportGate.MaxPerWindow; i++)
            Assert.NotNull(gate.Admit(T.AddSeconds(i), "Odysseus", $"report {i}"));

        Assert.Null(gate.Admit(T.AddSeconds(20), "Odysseus", "one more"));
        Assert.NotNull(gate.Admit(T + StyxReportGate.Window, "Odysseus", "after the window"));
    }

    [Fact]
    public void AReportEvent_RoundTripsWithItsSource()
    {
        var e = new StyxEvent(T, 1234, T.AddHours(-6), @"C:\x\pluginConfigs\Charon", 42, "Korha Ishere",
            StyxEventKind.Report, 0, "farm stopped: Poetics capped", "SealBreaker");

        Assert.Equal(e, StyxEvent.FromJsonLine(e.ToJsonLine()));
    }

    [Fact]
    public void AnOldEventLine_ReadsWithAnEmptySource()
    {
        var e = StyxEvent.FromJsonLine("""{"utc":"2026-12-13T03:00:00Z","pid":5,"processStartUtc":"2026-12-12T20:00:00Z","configDir":"","contentId":0,"name":"","kind":"loaded"}""");

        Assert.NotNull(e);
        Assert.Equal(string.Empty, e.Source);
    }
}
