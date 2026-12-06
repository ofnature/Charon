namespace Charon.Features.Tweaks;

/// <summary>
/// Which instance of a field operation (Eureka, Bozja, the Occult Crescent) this client is in. The game
/// tells the client in the zone-init packet's <c>ServerId</c> (ClientStructs <c>ZoneInitPacket</c> 0x0);
/// Dalamud reads the same packet but passes only the territory, the public instance number and the
/// weather on, so the id is captured from the packet itself. A capture is the answer only while the
/// client is still in the territory it came with: after a plugin reload, or once the next zone has
/// loaded without a capture, the id is unknown, never the last one seen. The idea is XASlave's Instance
/// ID (AGPL: behaviour only).
/// </summary>
public static class FieldInstance
{
    /// <summary>TerritoryType.TerritoryIntendedUse of the four Eureka zones (732/763/795/827).</summary>
    public const uint Eureka = 41;

    /// <summary>TerritoryIntendedUse of the Bozjan Southern Front (920) and Zadnor (975).</summary>
    public const uint Bozja = 48;

    /// <summary>TerritoryIntendedUse of South Horn (1252) and North Horn (1346).</summary>
    public const uint OccultCrescent = 61;

    public static bool IsFieldOperation(uint intendedUse) => intendedUse is Eureka or Bozja or OccultCrescent;

    /// <summary>True when the captured id still describes where the client is.</summary>
    public static bool Applies(uint capturedTerritory, uint currentTerritory) =>
        capturedTerritory != 0 && capturedTerritory == currentTerritory;

    public static string Label(uint serverId) => $"Instance {serverId}";
}
