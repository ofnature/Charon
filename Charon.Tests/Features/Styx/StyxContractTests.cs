using Charon.Features.AutoLogin;
using Charon.Features.Styx;

namespace Charon.Tests.Features.Styx;

public class StyxContractTests
{
    private static readonly DateTime T = new(2026, 12, 10, 9, 38, 21, DateTimeKind.Utc);

    [Fact]
    public void AnEventLine_RoundTrips()
    {
        var e = new StyxEvent(T, 1234, T.AddHours(-6), @"C:\ff14 multi\Saar\XIVLauncher\pluginConfigs\Charon", 42, "Saar Ishere",
            StyxEventKind.LobbyError, 13001, StyxEventKind.LobbyClosing);

        Assert.Equal(e, StyxEvent.FromJsonLine(e.ToJsonLine()));
    }

    [Fact]
    public void AnEventLine_IsOneLine()
    {
        var e = new StyxEvent(T, 1, T, "dir", 0, "", StyxEventKind.Loaded, 0, "two\nlines");
        Assert.DoesNotContain('\n', e.ToJsonLine());
    }

    [Fact]
    public void AnEventLine_UsesCamelCaseNames_TheContractStyxReads()
    {
        var line = new StyxEvent(T, 1, T, "dir", 7, "N", StyxEventKind.LoggedIn).ToJsonLine();
        Assert.Contains("\"contentId\":7", line);
        Assert.Contains("\"kind\":\"loggedIn\"", line);
        Assert.Contains("\"processStartUtc\"", line);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"utc\":\"2026-12-10T09:38:21Z\",\"pid\":12")] // half-written last line
    [InlineData("not json")]
    [InlineData("{\"pid\":0,\"kind\":\"loaded\"}")] // no process
    [InlineData("{\"pid\":5}")] // no kind
    public void ABrokenLine_IsNoEvent(string line) => Assert.Null(StyxEvent.FromJsonLine(line));

    [Fact]
    public void AnEventFromANewerCharon_WithFieldsThisOneDoesNotKnow_StillReads()
    {
        var e = StyxEvent.FromJsonLine("{\"utc\":\"2026-12-10T09:38:21Z\",\"pid\":9,\"processStartUtc\":\"2026-12-10T03:00:00Z\","
                                       + "\"configDir\":\"d\",\"contentId\":1,\"name\":\"N\",\"kind\":\"loaded\",\"later\":\"x\"}");
        Assert.NotNull(e);
        Assert.Equal(StyxEventKind.Loaded, e!.Kind);
        Assert.Equal(string.Empty, e.Detail);
    }

    [Fact]
    public void Characters_MergePerContentId_NewestSightingWins()
    {
        var old = new StyxCharacter(1, "Old Name", "Maduin", "a", "ra", T.AddDays(-1));
        var renamed = old with { Name = "New Name", SeenUtc = T };
        var other = new StyxCharacter(2, "Another", "Maduin", "b", "rb", T);

        var merged = StyxJson.MergeCharacters(new[] { old, other }, new[] { renamed });

        Assert.Equal(2, merged.Count);
        Assert.Equal("New Name", merged.Single(c => c.ContentId == 1).Name);
    }

    [Fact]
    public void Characters_RoundTripThroughTheFile()
    {
        var list = new[] { new StyxCharacter(1, "A", "W", "c", "r", T), new StyxCharacter(2, "B", "W", "c2", "r2", T) };
        Assert.Equal(list, StyxJson.CharactersFromJson(StyxJson.ToJson(list)));
    }

    [Fact]
    public void Settings_MergePerContentId_LatestChangeWins()
    {
        var before = new StyxSettings(1, On5006: true, ChangedUtc: T);
        var after = before with { On5006 = false, OnCrash = true, ChangedUtc = T.AddMinutes(1) };

        var merged = StyxJson.MergeSettings(new[] { after }, new[] { before });

        var s = Assert.Single(merged);
        Assert.False(s.On5006);
        Assert.True(s.OnCrash);
    }

    [Fact]
    public void Settings_ACharacterWithNoEntry_RelaunchesNothing()
    {
        var s = StyxJson.For(Array.Empty<StyxSettings>(), 5);
        Assert.Equal(5ul, s.ContentId);
        Assert.False(s.On5006 || s.OnMaintenance || s.OnCrash || s.OnDisconnect || s.OnSessionExpired);
        Assert.Equal(StyxLaunchMode.XivLauncher, s.LaunchMode);
    }

    [Fact]
    public void Settings_AnEntryMissingNewerFields_TakesTheirDefaults()
    {
        var list = StyxJson.SettingsFromJson("{\"characters\":[{\"contentId\":3,\"on5006\":true}]}");
        var s = Assert.Single(list);
        Assert.True(s.On5006);
        Assert.False(s.OnCrash);
        Assert.Equal(StyxLaunchMode.XivLauncher, s.LaunchMode);
        Assert.Equal(string.Empty, s.Command);
    }

    [Fact]
    public void Settings_RoundTripThroughTheFile()
    {
        var list = new[]
        {
            new StyxSettings(1, On5006: true, LaunchMode: StyxLaunchMode.Command, Command: @"C:\scripts\toon1.bat", Arguments: "-x", ChangedUtc: T),
        };
        Assert.Equal(list, StyxJson.SettingsFromJson(StyxJson.ToJson(list)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ broken")]
    public void AnUnreadableFile_IsAnEmptyList(string? json)
    {
        Assert.Empty(StyxJson.SettingsFromJson(json));
        Assert.Empty(StyxJson.CharactersFromJson(json));
    }

    [Fact]
    public void ARelaunchTicketFromStyx_KeepsItsSource()
    {
        var ticket = new RelaunchTicket(1, "N", 2, T, StyxFiles.TicketSource);
        Assert.Equal(StyxFiles.TicketSource, RelaunchTicket.FromJson(ticket.ToJson())!.Source);
    }

    [Fact]
    public void AnOlderTicket_WithNoSource_IsCharonsOwn()
    {
        var ticket = RelaunchTicket.FromJson("{\"ContentId\":1,\"Name\":\"N\",\"Attempt\":1,\"DueUtc\":\"2026-12-10T09:38:21Z\"}");
        Assert.NotNull(ticket);
        Assert.Equal(string.Empty, ticket!.Source);
    }

    [Fact]
    public void TheEventFileName_IsThePidAndTheProcessStart()
    {
        Assert.Equal("1234-20261210093821.jsonl", StyxFiles.EventFileName(1234, T));
    }
}
