using System.IO;
using System.Linq;
using Charon.Features.DeepDungeon;

namespace Charon.Tests.Features.DeepDungeon;

/// <summary>
/// The fixture is a real SQLite database in Palantir's layout, built with Python's sqlite3 in WAL mode
/// and copied while its connection was open, so it comes as a main file plus a -wal file:
/// MAIN (checkpointed): 1281 trap x100.5 (6 reports), 1281 trap x120 (1 report), 1281 hoard x130
/// (2 reports), 1282 trap x10 (9 reports), 1281 debug marker (50 reports).
/// WAL ONLY (one committed transaction): 1281 trap x140 seen by this player, 1281 hoard x150 (1
/// report), and the x120 trap raised to 4 reports.
/// </summary>
public sealed class PalantirImportTests
{
    private static string Path0 => Path.Combine(AppContext.BaseDirectory, "Fixtures", "palantir-sample.db");
    private static byte[] MainFile() => File.ReadAllBytes(Path0);
    private static byte[] Wal() => File.ReadAllBytes(Path0 + "-wal");

    private static SqliteTableReader.Table Table(byte[] db) => SqliteTableReader.Read(db, PalantirMarkers.Table);

    [Fact]
    public void TheMainFileAlone_MissesWhatIsOnlyInTheWal()
    {
        Assert.Equal(5, Table(MainFile()).Rows.Count);
    }

    [Fact]
    public void TheWal_AddsItsCommittedRows()
    {
        Assert.Equal(7, Table(SqliteWal.Apply(MainFile(), Wal())).Rows.Count);
    }

    [Fact]
    public void ReadFile_TakesTheWalBesideTheDatabase()
    {
        Assert.Equal(7, Table(SqliteWal.ReadFile(Path0)).Rows.Count);
    }

    [Fact]
    public void NoWal_OrAnEmptyOne_ChangesNothing()
    {
        var main = MainFile();
        Assert.Same(main, SqliteWal.Apply(main, null));
        Assert.Same(main, SqliteWal.Apply(main, []));
    }

    [Fact]
    public void AForeignFileAsTheWal_IsIgnored()
    {
        var main = MainFile();
        Assert.Same(main, SqliteWal.Apply(main, new byte[4128]));
    }

    [Fact]
    public void ATornLastFrame_LeavesTheLastCommitStanding()
    {
        // Cut into the last frame: that transaction has no complete commit frame any more, so none of
        // it counts - SQLite would read the database exactly as the main file has it.
        var wal = Wal();
        var torn = wal[..(wal.Length - 100)];

        Assert.Equal(5, Table(SqliteWal.Apply(MainFile(), torn)).Rows.Count);
    }

    [Fact]
    public void ADamagedFrame_EndsTheLog()
    {
        var wal = Wal();
        wal[32 + 24 + 200] ^= 0xFF; // inside the first frame's page: its checksum no longer holds

        Assert.Equal(5, Table(SqliteWal.Apply(MainFile(), wal)).Rows.Count);
    }

    [Fact]
    public void Markers_FollowPalantirsOwnDrawingRule()
    {
        var markers = PalantirMarkers.Read(Table(SqliteWal.Apply(MainFile(), Wal())))!;
        var inPt1 = markers.Where(m => m.Territory == 1281).OrderBy(m => m.X).ToList();

        // x100.5 trap (6), x120 trap (raised to 4 in the WAL), x130 hoard (2), x140 trap seen by us.
        // Left out: the debug marker and the x150 hoard with a single report.
        Assert.Equal([100.5f, 120f, 130f, 140f], inPt1.Select(m => m.X));
        Assert.Equal([SpotKind.Trap, SpotKind.Trap, SpotKind.Hoard, SpotKind.Trap], inPt1.Select(m => m.Kind));
        Assert.Equal([false, false, false, true], inPt1.Select(m => m.Seen));
        Assert.Single(markers, m => m.Territory == 1282);
    }

    [Fact]
    public void Positions_KeepHeightInTheMiddle()
    {
        var hoard = PalantirMarkers.Read(Table(SqliteWal.Apply(MainFile(), Wal())))!.Single(m => m.Kind == SpotKind.Hoard);

        Assert.Equal((130f, 0.5f, -70f), (hoard.X, hoard.Y, hoard.Z));
    }

    [Fact]
    public void ATableWithoutPalantirsColumns_IsRefused()
    {
        var palacePal = SqliteTableReader.Read(
            File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "palace-pal-sample.sqlite3")), "Locations");

        Assert.Null(PalantirMarkers.Read(palacePal));
    }
}
