using System;
using Charon.Features.AutoLogin;
using Xunit;

namespace Charon.Tests.Features.AutoLogin;

public class RelaunchPolicyTests
{
    private static readonly DateTime T0 = new(2026, 11, 29, 9, 12, 0, DateTimeKind.Utc);

    [Fact]
    public void EachTryWaitsLonger_ThenThereAreNoMore()
    {
        Assert.Null(RelaunchPolicy.Delay(0, 0));
        Assert.Equal(TimeSpan.FromMinutes(1), RelaunchPolicy.Delay(1, 0));
        Assert.Equal(TimeSpan.FromMinutes(3), RelaunchPolicy.Delay(2, 0));
        Assert.Equal(TimeSpan.FromMinutes(5), RelaunchPolicy.Delay(3, 0));
        Assert.Equal(TimeSpan.FromMinutes(10), RelaunchPolicy.Delay(4, 0));
        Assert.Equal(TimeSpan.FromMinutes(15), RelaunchPolicy.Delay(5, 0));
        Assert.Null(RelaunchPolicy.Delay(6, 0));
        Assert.Equal(5, RelaunchPolicy.MaxAttempts);
    }

    [Fact]
    public void TheSpreadIsAddedToTheWait_AndNeverMoreThanItsLimit()
    {
        Assert.Equal(TimeSpan.FromMinutes(1) + RelaunchPolicy.MaxSpread, RelaunchPolicy.Delay(1, 1));
        Assert.Equal(TimeSpan.FromMinutes(1) + RelaunchPolicy.MaxSpread, RelaunchPolicy.Delay(1, 7));
        Assert.Equal(TimeSpan.FromMinutes(1), RelaunchPolicy.Delay(1, -3));
    }

    [Fact]
    public void TheCountCarriesOn_OnlyForTheSameCharacter()
    {
        var last = new RelaunchTicket(42, "Korha", 2, T0);
        Assert.Equal(3, RelaunchPolicy.NextAttempt(last, 42));
        Assert.Equal(1, RelaunchPolicy.NextAttempt(last, 43));
        Assert.Equal(1, RelaunchPolicy.NextAttempt(null, 42));
    }

    [Fact]
    public void AClientIsTheRelaunchedOne_OnlyForAWhileAfterTheLauncherStarted()
    {
        var ticket = new RelaunchTicket(42, "Korha", 1, T0);
        Assert.False(RelaunchPolicy.CanResume(ticket, T0.AddSeconds(-1)));
        Assert.True(RelaunchPolicy.CanResume(ticket, T0.AddMinutes(2)));
        Assert.False(RelaunchPolicy.CanResume(ticket, T0 + RelaunchPolicy.ResumeWindow + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void ATicketSurvivesTheFile_WithItsTimeStillUtc()
    {
        var ticket = new RelaunchTicket(18014398509481984UL, "Miso'rry Forthis", 3, T0);
        var read = RelaunchTicket.FromJson(ticket.ToJson());
        Assert.Equal(ticket, read);
        Assert.Equal(DateTimeKind.Utc, read!.DueUtc.Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"ContentId\":42,\"Name\":\"Korha\",\"Attempt\":0}")]
    public void ABrokenTicketIsNoTicket(string? json) => Assert.Null(RelaunchTicket.FromJson(json));

    [Theory]
    [InlineData("{\"AutologinEnabled\": \"true\"}", true)] // how XIVLauncher 7.0.20 writes it
    [InlineData("{\"AutologinEnabled\": \"false\"}", false)]
    [InlineData("{\"AutologinEnabled\": true}", true)]
    [InlineData("{\"GamePath\": \"C:\\\\game\"}", false)]
    [InlineData("[]", null)]
    [InlineData("{ half a fi", null)]
    [InlineData(null, null)]
    public void TheLaunchersOwnSwitchIsRead(string? json, bool? expected) =>
        Assert.Equal(expected, RelaunchPolicy.LauncherLogsIn(json));

    [Fact]
    public void OnlyAClientWithItsOwnFolderNamesIt()
    {
        const string normal = @"C:\Users\me\AppData\Roaming\XIVLauncher";
        Assert.Equal(string.Empty, RelaunchPolicy.RoamingArgument(normal.ToUpperInvariant() + @"\", normal));
        Assert.Equal("--roamingPath=\"C:\\ff14 multi\\Saar\\XIVLauncher\"",
            RelaunchPolicy.RoamingArgument(@"C:\ff14 multi\Saar\XIVLauncher\", normal));
    }

    [Fact]
    public void TheHelperClaimsTheTicketBeforeItStartsAnything()
    {
        var script = Script(string.Empty);
        var wait = script.IndexOf("UtcNow -lt $due", StringComparison.Ordinal);
        var claim = script.IndexOf("Move-Item", StringComparison.Ordinal);
        var clean = script.IndexOf("Env:DOTNET_ROOT", StringComparison.Ordinal);
        var start = script.IndexOf("Start-Process", StringComparison.Ordinal);
        Assert.True(wait > 0 && wait < claim && claim < clean && clean < start);
        Assert.DoesNotContain("-ArgumentList", script); // the default folder is not named
        Assert.Contains("-ArgumentList '--roamingPath=", Script("--roamingPath=\"C:\\a b\""));
    }

    [Fact]
    public void QuotesInNamesAndPathsCannotEndTheText()
    {
        var script = Script(string.Empty);
        Assert.Contains("Miso''rry", script);
        Assert.Contains("C:\\it''s\\pending.json", script);
        Assert.Contains("\u2019\u2019", script);
    }

    [Fact]
    public void Maintenance_SeenJustBeforeOrAfterTheError_StopsTheRelaunch()
    {
        // 2026-12-07: Korha's 5006 came 0.3s BEFORE the others' 1015.
        var error = T0;
        Assert.True(RelaunchPolicy.MaintenanceAround(error + TimeSpan.FromSeconds(0.3), error));
        Assert.True(RelaunchPolicy.MaintenanceAround(error - TimeSpan.FromSeconds(30), error));
        Assert.True(RelaunchPolicy.MaintenanceAround(error + TimeSpan.FromMinutes(4), error)); // before a later try
        Assert.False(RelaunchPolicy.MaintenanceAround(error - TimeSpan.FromMinutes(5), error)); // an old maintenance
        Assert.False(RelaunchPolicy.MaintenanceAround(null, error));
    }

    [Fact]
    public void TheMaintenanceMark_ReadsBackOnlyWhenItIsAMark()
    {
        Assert.Equal(T0, RelaunchPolicy.ReadMaintenanceMark(RelaunchPolicy.MaintenanceMark(T0) + "\r\n"));
        Assert.Null(RelaunchPolicy.ReadMaintenanceMark(null));
        Assert.Null(RelaunchPolicy.ReadMaintenanceMark(""));
        Assert.Null(RelaunchPolicy.ReadMaintenanceMark("-5"));
        Assert.Null(RelaunchPolicy.ReadMaintenanceMark("yesterday"));
        Assert.Null(RelaunchPolicy.ReadMaintenanceMark("99999999999999999999"));
    }

    [Fact]
    public void TheHelper_ChecksForMaintenanceAfterTheWait_BeforeClaimingTheTicket()
    {
        var script = Script(string.Empty);
        var check = script.IndexOf("lobby-maintenance.txt", StringComparison.Ordinal);
        Assert.True(check > script.IndexOf("Start-Sleep", StringComparison.Ordinal));
        Assert.True(check < script.IndexOf("Move-Item", StringComparison.Ordinal));
        Assert.Contains($"-ge {(T0 - RelaunchPolicy.SameMoment).Ticks}L", script);
    }

    private static string Script(string argument) =>
        RelaunchPolicy.HelperScript(1234, new RelaunchTicket(42, "Miso'rry \u2019", 1, T0 + TimeSpan.FromMinutes(1)),
            @"C:\it's\pending.json", @"C:\it's\started.json", @"C:\launcher\XIVLauncher.exe", argument,
            @"C:\Charon\lobby-maintenance.txt", T0);
}
