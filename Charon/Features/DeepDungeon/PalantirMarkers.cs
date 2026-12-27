using System.Collections.Generic;

namespace Charon.Features.DeepDungeon;

/// <summary>
/// Palantir's saved markers (its <c>pluginConfigs/Palantir/palantir.db</c>, table <c>Markers</c>), read
/// as Charon spots. Palantir (PunishXIV/Palantir, BSD-3-Clause) is the crowdsourced successor to Palace
/// Pal: its server collects trap and hoard sightings from every player, and the plugin keeps the floor
/// sets it has synced in that local file. Charon reads the FILE - only the layout below is used, none of
/// Palantir's code.
///
/// Layout (its EF Core <c>MarkerRow</c>): Id (TEXT guid), Territory, Type (1 trap, 2 hoard, 3 debug),
/// X, Y, Z (REAL - Y is height, the same order as Charon's), Confirmations (how many players reported
/// it), Local (seen by THIS player), Synced.
///
/// A marker is taken by Palantir's own default rule for drawing one: a trap once 4 players have
/// reported it, a hoard once 2 have, or anything this player saw - so one stray report is not a ring
/// on Charon's floor either. A Local marker is a sighting and comes in as Seen.
/// </summary>
public static class PalantirMarkers
{
    public const string Table = "Markers";
    public const int TrapConfirmations = 4;
    public const int HoardConfirmations = 2;

    public readonly record struct Marker(uint Territory, SpotKind Kind, float X, float Y, float Z, bool Seen);

    /// <summary>The markers worth importing; null when the table does not have Palantir's columns.</summary>
    public static List<Marker>? Read(SqliteTableReader.Table table)
    {
        int territory = table.IndexOf("Territory"), type = table.IndexOf("Type"), x = table.IndexOf("X"),
            y = table.IndexOf("Y"), z = table.IndexOf("Z"), confirmations = table.IndexOf("Confirmations"),
            local = table.IndexOf("Local");
        if (territory < 0 || type < 0 || x < 0 || y < 0 || z < 0 || confirmations < 0)
            return null;

        var list = new List<Marker>();
        foreach (var row in table.Rows)
        {
            if (row[territory] is not long t || row[type] is not long kind || kind is not (1 or 2))
                continue;

            var seen = local >= 0 && row[local] is long l && l != 0;
            var count = row[confirmations] is long c ? c : 0;
            if (!seen && count < (kind == 1 ? TrapConfirmations : HoardConfirmations))
                continue;

            if (Number(row[x]) is not { } px || Number(row[y]) is not { } py || Number(row[z]) is not { } pz)
                continue;

            list.Add(new Marker((uint)t, (SpotKind)(byte)kind, px, py, pz, seen));
        }

        return list;
    }

    /// <summary>SQLite hands a whole-number REAL back as an INTEGER, so both are accepted.</summary>
    private static float? Number(object? value) => value switch
    {
        double d => (float)d,
        long l => l,
        _ => null,
    };
}
