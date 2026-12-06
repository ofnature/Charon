using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class FieldInstanceTests
{
    [Theory]
    [InlineData(41u)] // Eureka
    [InlineData(48u)] // Bozja
    [InlineData(61u)] // Occult Crescent
    public void FieldOperations_AreRecognised(uint intendedUse) =>
        Assert.True(FieldInstance.IsFieldOperation(intendedUse));

    [Theory]
    [InlineData(0u)]
    [InlineData(1u)] // a town
    [InlineData(60u)] // Cosmic Exploration
    public void OtherZones_AreNot(uint intendedUse) => Assert.False(FieldInstance.IsFieldOperation(intendedUse));

    [Fact]
    public void ACapture_AppliesOnlyInItsOwnTerritory()
    {
        Assert.True(FieldInstance.Applies(732, 732));
        Assert.False(FieldInstance.Applies(732, 763));
    }

    [Fact]
    public void NoCapture_NeverApplies() => Assert.False(FieldInstance.Applies(0, 0));
}
