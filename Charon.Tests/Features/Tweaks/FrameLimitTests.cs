using System;
using System.Collections.Generic;
using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class FrameLimitTests
{
    private static readonly FrameCondition[] Nothing = Array.Empty<FrameCondition>();
    private static readonly TimeSpan LongAway = TimeSpan.FromMinutes(1);

    private static FrameLimitChoice Choice(bool foreground = true, bool background = true, bool fullInCombat = true,
        int backgroundFps = 20, Dictionary<FrameCondition, FrameLimitTarget>? targets = null) =>
        new(foreground, 40, 60, 120, targets ?? new(), background, backgroundFps, fullInCombat);

    [Fact]
    public void WithNothingGoingOn_TheBaseLimitIsUsed() =>
        Assert.Equal(60, FrameLimitPolicy.Decide(Choice(), null, false, Nothing).Fps);

    [Fact]
    public void AnActivityWithNoChoice_UsesTheUpperLimit() =>
        Assert.Equal(120, FrameLimitPolicy.Decide(Choice(), null, true, new[] { FrameCondition.Combat }).Fps);

    [Fact]
    public void ALowerChoiceBeatsTheBaseLimit_WhenItIsTheOnlyThingGoingOn()
    {
        var choice = Choice(targets: new() { [FrameCondition.Crafting] = FrameLimitTarget.Lower });
        var decision = FrameLimitPolicy.Decide(choice, null, false, new[] { FrameCondition.Crafting });
        Assert.Equal(40, decision.Fps);
        Assert.Contains("Crafting", decision.Reason);
    }

    [Fact]
    public void TheHighestChoiceWins_InEitherOrder()
    {
        var choice = Choice(targets: new()
        {
            [FrameCondition.Estate] = FrameLimitTarget.Lower,
            [FrameCondition.Performance] = FrameLimitTarget.Base,
            [FrameCondition.GroupPose] = FrameLimitTarget.NoLimit,
        });
        Assert.Equal(60, FrameLimitPolicy.Decide(choice, null, false, new[] { FrameCondition.Estate, FrameCondition.Performance }).Fps);
        Assert.Equal(60, FrameLimitPolicy.Decide(choice, null, false, new[] { FrameCondition.Performance, FrameCondition.Estate }).Fps);
        Assert.Null(FrameLimitPolicy.Decide(choice, null, false, new[] { FrameCondition.GroupPose, FrameCondition.Combat }).Fps);
    }

    [Fact]
    public void TheBackgroundLimit_WaitsOutAQuickAltTab()
    {
        Assert.Equal(60, FrameLimitPolicy.Decide(Choice(), FrameLimitPolicy.BackgroundDelay - TimeSpan.FromMilliseconds(1), false, Nothing).Fps);
        Assert.Equal(20, FrameLimitPolicy.Decide(Choice(), FrameLimitPolicy.BackgroundDelay, false, Nothing).Fps);
    }

    [Fact]
    public void InCombat_TheBackgroundLimitComesOff_UnlessToldToStay()
    {
        var combat = new[] { FrameCondition.Combat };
        Assert.Null(FrameLimitPolicy.Decide(Choice(), LongAway, true, combat).Fps);
        Assert.Equal(20, FrameLimitPolicy.Decide(Choice(fullInCombat: false), LongAway, true, combat).Fps);
    }

    [Fact]
    public void EachHalfWorksWithoutTheOther()
    {
        Assert.Null(FrameLimitPolicy.Decide(Choice(background: false), LongAway, false, Nothing).Fps);
        Assert.Equal(60, FrameLimitPolicy.Decide(Choice(background: false), null, false, Nothing).Fps);
        Assert.Null(FrameLimitPolicy.Decide(Choice(foreground: false), null, false, Nothing).Fps);
        Assert.Equal(20, FrameLimitPolicy.Decide(Choice(foreground: false), LongAway, false, Nothing).Fps);
    }

    [Fact]
    public void AnAbsurdSavedNumber_IsPulledIntoRange()
    {
        Assert.Equal(FrameLimitPolicy.MinBackground, FrameLimitPolicy.Decide(Choice(backgroundFps: 0), LongAway, false, Nothing).Fps);
        Assert.Equal(FrameLimitPolicy.MinForeground, FrameLimitPolicy.ClampForeground(-5));
    }

    [Fact]
    public void FramesAreDueOnePeriodAfterTheLastDueTime_SoOversleepingDoesNotAddUp()
    {
        var pacer = new FramePacer();
        Assert.Equal(1000, pacer.Next(1000, 10, 1000)); // the first frame is never held
        Assert.Equal(1100, pacer.Next(1020, 10, 1000));
        Assert.Equal(1200, pacer.Next(1125, 10, 1000)); // woke 5 late and did 20 of work
        Assert.Equal(1300, pacer.Next(1230, 10, 1000));
    }

    [Fact]
    public void ALateFrame_IsNotFollowedByABurstOfShortOnes()
    {
        var pacer = new FramePacer();
        pacer.Next(1000, 10, 1000);
        Assert.Equal(1450, pacer.Next(1450, 10, 1000)); // 450 of work: not held
        Assert.Equal(1550, pacer.Next(1460, 10, 1000)); // and the next is a full period later
    }

    [Fact]
    public void AChangedOrRemovedLimit_NeverLeavesALongWaitBehind()
    {
        var pacer = new FramePacer();
        pacer.Next(1000, 10, 1000);
        pacer.Next(1001, 10, 1000); // due 1100
        Assert.Equal(1002, pacer.Next(1002, 50, 1000));
        Assert.Equal(1022, pacer.Next(1003, 50, 1000));
        Assert.Equal(1004, pacer.Next(1004, null, 1000));
        Assert.Equal(1005, pacer.Next(1005, 50, 1000));
    }

    /// <summary>The user's own file, 2026-11-30.</summary>
    [Fact]
    public void ChillFramesSettingsAreRead()
    {
        const string json = """
            {
              "DisableIncrementSetting": 0.025,
              "General": {
                "BardPerformanceTarget": 2, "CombatTarget": 2, "CraftingTarget": 2, "CutsceneTarget": 2,
                "DutyRecorderPlaybackTarget": 2, "DutyTarget": 2, "EstateTarget": 2, "GposeTarget": 2,
                "IslandSanctuaryTarget": 2, "QuestEventTarget": 2, "HighEndDutyTarget": 1,
                "EnableDtrBar": true, "ActiveColor": { "X": 0.56, "Y": 0.93, "Z": 0.56, "W": 1 }
              },
              "Limiter": { "LowerFramerateTarget": 40, "BaseFramerateTarget": 60, "UpperFramerateTarget": 60 },
              "IdleFpsTarget": 20,
              "IdleFpsDelayTime": 5,
              "PluginEnable": false
            }
            """;
        var settings = ChillFramesSettings.FromJson(json);
        Assert.NotNull(settings);
        Assert.Equal((40, 60, 60, 20), (settings!.Lower, settings.Base, settings.Upper, settings.Background));
        Assert.Equal(Enum.GetValues<FrameCondition>().Length, settings.Targets.Count);
        Assert.Equal(FrameLimitTarget.Base, settings.Targets[FrameCondition.HighEndDuty]);
        Assert.Equal(FrameLimitTarget.Upper, settings.Targets[FrameCondition.Duty]);
    }

    [Fact]
    public void AMissingOrUnknownChillFramesValue_IsLeftOut()
    {
        var settings = ChillFramesSettings.FromJson("""{"General":{"CombatTarget":7,"DutyTarget":"x"},"Limiter":{"BaseFramerateTarget":50}}""");
        Assert.Equal(50, settings!.Base);
        Assert.Null(settings.Lower);
        Assert.Empty(settings.Targets);
        Assert.Null(ChillFramesSettings.FromJson("{}"));
        Assert.Null(ChillFramesSettings.FromJson("[]"));
        Assert.Null(ChillFramesSettings.FromJson("{ half"));
        Assert.Null(ChillFramesSettings.FromJson(null));
    }

    [Fact]
    public void TheSavedChoices_SurviveTheConfigFile()
    {
        var setting = new CharonConfig.FrameLimitSetting { ForegroundEnabled = true, Lower = 40 };
        setting.Targets[FrameCondition.HighEndDuty] = FrameLimitTarget.NoLimit;
        var json = Newtonsoft.Json.JsonConvert.SerializeObject(setting);
        var read = Newtonsoft.Json.JsonConvert.DeserializeObject<CharonConfig.FrameLimitSetting>(json)!;
        Assert.Equal(40, read.Lower);
        Assert.Equal(FrameLimitTarget.NoLimit, read.Targets[FrameCondition.HighEndDuty]);
        Assert.Contains("HighEndDuty", json); // by name, so adding an activity never shifts the others
    }
}
