using System;
using System.Text;
using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class LogWriteCheckTests
{
    private static readonly DateTime Start = new(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);

    /// <summary>Runs one whole check and returns when it ended; <paramref name="reaches"/> = does a line at this level arrive?</summary>
    private static DateTime Run(LogWriteCheck check, DateTime now, Func<int, bool?> reaches)
    {
        for (var i = 0; i < LogWriteCheck.Levels; i++)
        {
            Assert.Equal(LogWriteStep.Write, check.Next(now));
            Assert.Equal(LogWriteStep.Wait, check.Next(now));
            var level = check.Level;
            now += LogWriteCheck.LookAfter;
            Assert.Equal(LogWriteStep.Look, check.Next(now));
            check.Answer(reaches(level), now);
            if (check.Next(now) == LogWriteStep.Wait)
                return now;
            check.Restart(now); // the probe above consumed the next write
        }

        return now;
    }

    private static (LogWriteCheck Check, DateTime Now) Fresh()
    {
        var check = new LogWriteCheck();
        Assert.Equal(LogWriteStep.Wait, check.Next(Start));
        return (check, Start + LogWriteCheck.FirstAfter);
    }

    [Fact]
    public void ALineThatArrives_IsWriting_AndIsNotCheckedAgainForAWhile()
    {
        var (check, now) = Fresh();
        now = Run(check, now, _ => true);

        Assert.Equal(LogWriteVerdict.Writing, check.Verdict);
        Assert.Equal(LogWriteStep.Wait, check.Next(now + LogWriteCheck.Every - TimeSpan.FromSeconds(1)));
        Assert.Equal(LogWriteStep.Write, check.Next(now + LogWriteCheck.Every));
    }

    [Fact]
    public void NothingArriving_IsOnlyAVerdictAfterTheErrorLineIsMissingToo()
    {
        var (check, now) = Fresh();

        check.Next(now);
        now += LogWriteCheck.LookAfter;
        check.Next(now);
        check.Answer(false, now);
        Assert.Equal(LogWriteVerdict.Unknown, check.Verdict);

        Run(check, now, _ => false);
        Assert.Equal(LogWriteVerdict.NotWriting, check.Verdict);
    }

    [Fact]
    public void ALogLevelAboveInformation_IsNotMistakenForABrokenLog()
    {
        var (check, now) = Fresh();
        Run(check, now, level => level >= 2);

        Assert.Equal(LogWriteVerdict.Writing, check.Verdict);
        Assert.Equal(2, check.Level);
    }

    [Fact]
    public void AnUnreadableFile_IsUnknown_NotBroken()
    {
        var (check, now) = Fresh();
        Run(check, now, _ => null);
        Assert.Equal(LogWriteVerdict.Unknown, check.Verdict);
    }

    [Fact]
    public void ClearingAFullLog_ChecksAgainAtOnce_AndCanRecover()
    {
        var (check, now) = Fresh();
        now = Run(check, now, _ => false);
        check.Restart(now);
        Run(check, now, _ => true);
        Assert.Equal(LogWriteVerdict.Writing, check.Verdict);
    }

    [Fact]
    public void OnlyThisClientsOwnLineCounts()
    {
        var file = Encoding.UTF8.GetBytes("[INF] [Charon] Log file check 100-aaaa\r\n[INF] [Other] still growing\r\n");
        Assert.True(LogWriteCheck.Contains(file, "Log file check 100-aaaa"));
        Assert.False(LogWriteCheck.Contains(file, "Log file check 33108-bbbb"));
    }

    [Fact]
    public void AFullLog_SaysToClearIt()
    {
        Assert.Contains("FULL", LogWriteCheck.Describe(LogWriteVerdict.NotWriting, LogCleanup.SerilogLimit));
        Assert.Contains("NOT WRITING", LogWriteCheck.Describe(LogWriteVerdict.NotWriting, 1_824_318));
    }
}
