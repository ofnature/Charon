using System.Text;
using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class LogCleanupTests
{
    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
    private static string S(byte[] b) => Encoding.UTF8.GetString(b);

    [Fact]
    public void CleansAtNinetyMiB_UnderSerilogsStop()
    {
        Assert.False(LogCleanup.ShouldClean(LogCleanup.Threshold - 1));
        Assert.True(LogCleanup.ShouldClean(LogCleanup.Threshold));
        Assert.True(LogCleanup.Threshold < LogCleanup.SerilogLimit);
    }

    [Fact]
    public void EverythingFits_OldThenCurrent() =>
        Assert.Equal("old1\nnew1\n", S(LogCleanup.Archive(B("old1\n"), B("new1\n"), 100)));

    [Fact]
    public void TooMuch_DropsFromTheOldLogFirst_OnAWholeLine() =>
        Assert.Equal("old2\nnew1\n", S(LogCleanup.Archive(B("old1\nold2\n"), B("new1\n"), 12)));

    [Fact]
    public void ACutOnALineBoundary_KeepsTheLineAfterIt() =>
        Assert.Equal("old2\nnew1\n", S(LogCleanup.Archive(B("old1\nold2\n"), B("new1\n"), 10)));

    [Fact]
    public void ACurrentLogLargerThanTheKeep_ReplacesTheOldOne() =>
        Assert.Equal("c3\nc4\n", S(LogCleanup.Archive(B("old\n"), B("c1\nc2\nc3\nc4\n"), 7)));

    [Fact]
    public void NoLineBreakAfterTheCut_KeepsTheBytes() =>
        Assert.Equal("cdef", S(LogCleanup.Archive(B(""), B("abcdef"), 4)));

    [Fact]
    public void AnEmptyOldLog_IsJustTheCurrentOne() =>
        Assert.Equal("a\n", S(LogCleanup.Archive(B(""), B("a\n"), 10)));
}
