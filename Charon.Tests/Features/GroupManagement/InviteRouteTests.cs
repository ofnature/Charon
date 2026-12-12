using Charon.Features.GroupManagement;
using Xunit;

namespace Charon.Tests.Features.GroupManagement;

public sealed class InviteRouteTests
{
    [Fact]
    public void FromAHousingWard_AToonInAnotherZone_GetsTheOrdinaryInvite() =>
        Assert.False(InviteRoute.UseInInstanceCall(boundByDuty: false, instanceArea: true, targetHere: false));

    [Fact]
    public void InAnInstanceArea_AToonStandingHere_GetsTheInInstanceInvite() =>
        Assert.True(InviteRoute.UseInInstanceCall(boundByDuty: false, instanceArea: true, targetHere: true));

    [Fact]
    public void InADuty_TheInInstanceInviteIsUsed_EvenForAToonOutOfSight() =>
        Assert.True(InviteRoute.UseInInstanceCall(boundByDuty: true, instanceArea: true, targetHere: false));

    [Fact]
    public void OutsideAnyInstance_TheOrdinaryInviteIsUsed() =>
        Assert.False(InviteRoute.UseInInstanceCall(boundByDuty: false, instanceArea: false, targetHere: true));
}
