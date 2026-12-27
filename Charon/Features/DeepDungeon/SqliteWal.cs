using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Charon.Features.DeepDungeon;

/// <summary>
/// Folds a SQLite write-ahead log (<c>-wal</c> file) into its database file, giving the bytes the
/// database holds once every COMMITTED transaction in the log is counted - what any reader of a
/// WAL-mode database sees. Pure, read-only, straight from the published format
/// (sqlite.org/fileformat2.html, "The Write-Ahead Log").
///
/// Why: a plugin that keeps its database in WAL mode (Palantir does; Palace Pal can) leaves its
/// newest rows in the log, sometimes for the whole session, and <see cref="SqliteTableReader"/>
/// reads the main file only.
///
/// The rules applied: the log header's magic, page size and checksum must be right or the log is
/// ignored (an empty or foreign file changes nothing); frames count only while their salts match
/// the header and their checksum chain holds; and only frames up to the LAST COMMIT frame are
/// applied, so a transaction still being written - or a torn frame - is left out, exactly as SQLite
/// itself would leave it out.
/// </summary>
public static class SqliteWal
{
    private const int HeaderSize = 32;
    private const int FrameHeaderSize = 24;

    /// <summary>The database with the log's committed pages applied. The log alone decides nothing
    /// when it is empty or unreadable: then the main file comes back unchanged.</summary>
    public static byte[] Apply(byte[] db, byte[]? wal)
    {
        if (wal == null || wal.Length < HeaderSize)
            return db;

        var magic = BinaryPrimitives.ReadUInt32BigEndian(wal);
        if (magic is not (0x377f0682 or 0x377f0683))
            return db;
        var bigEndian = magic == 0x377f0683;

        var pageSize = (int)BinaryPrimitives.ReadUInt32BigEndian(wal.AsSpan(8));
        if (pageSize == 1)
            pageSize = 65536;
        if (pageSize < 512 || pageSize > 65536 || (pageSize & (pageSize - 1)) != 0)
            return db;

        var salt1 = BinaryPrimitives.ReadUInt32BigEndian(wal.AsSpan(16));
        var salt2 = BinaryPrimitives.ReadUInt32BigEndian(wal.AsSpan(20));
        var (s0, s1) = Checksum(wal.AsSpan(0, 24), 0, 0, bigEndian);
        if (s0 != BinaryPrimitives.ReadUInt32BigEndian(wal.AsSpan(24)) || s1 != BinaryPrimitives.ReadUInt32BigEndian(wal.AsSpan(28)))
            return db;

        var pending = new Dictionary<uint, int>();
        var committed = new Dictionary<uint, int>();
        var committedSize = 0u;
        var frameSize = FrameHeaderSize + pageSize;

        for (var at = HeaderSize; at + frameSize <= wal.Length; at += frameSize)
        {
            var frame = wal.AsSpan(at, frameSize);
            if (BinaryPrimitives.ReadUInt32BigEndian(frame[8..]) != salt1 || BinaryPrimitives.ReadUInt32BigEndian(frame[12..]) != salt2)
                break;

            (s0, s1) = Checksum(frame[..8], s0, s1, bigEndian);
            (s0, s1) = Checksum(frame[FrameHeaderSize..], s0, s1, bigEndian);
            if (s0 != BinaryPrimitives.ReadUInt32BigEndian(frame[16..]) || s1 != BinaryPrimitives.ReadUInt32BigEndian(frame[20..]))
                break;

            var page = BinaryPrimitives.ReadUInt32BigEndian(frame);
            if (page == 0)
                break;
            pending[page] = at + FrameHeaderSize;

            var sizeAfterCommit = BinaryPrimitives.ReadUInt32BigEndian(frame[4..]);
            if (sizeAfterCommit != 0)
            {
                foreach (var (p, offset) in pending)
                    committed[p] = offset;
                pending.Clear();
                committedSize = sizeAfterCommit;
            }
        }

        if (committedSize == 0)
            return db;

        if (db.Length > 0 && db.Length % pageSize != 0)
            throw new InvalidDataException("the database and its -wal file disagree on the page size");

        var result = new byte[checked((int)committedSize * pageSize)];
        Array.Copy(db, result, Math.Min(db.Length, result.Length));
        foreach (var (page, offset) in committed)
        {
            if (page <= committedSize)
                Array.Copy(wal, offset, result, (page - 1) * (long)pageSize, pageSize);
        }

        return result;
    }

    /// <summary>Reads a database file and its <c>-wal</c> beside it, without locking either away from
    /// the plugin that owns them, and returns the database as of its last commit.</summary>
    public static byte[] ReadFile(string path)
    {
        var db = ReadShared(path) ?? throw new FileNotFoundException("no database file", path);
        return Apply(db, ReadShared(path + "-wal"));
    }

    private static byte[]? ReadShared(string path)
    {
        if (!File.Exists(path))
            return null;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>The WAL checksum: pairs of 32-bit words, in the byte order the magic names.</summary>
    private static (uint, uint) Checksum(ReadOnlySpan<byte> data, uint s0, uint s1, bool bigEndian)
    {
        for (var i = 0; i + 8 <= data.Length; i += 8)
        {
            var x0 = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(data[i..]) : BinaryPrimitives.ReadUInt32LittleEndian(data[i..]);
            var x1 = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(data[(i + 4)..]) : BinaryPrimitives.ReadUInt32LittleEndian(data[(i + 4)..]);
            unchecked
            {
                s0 += x0 + s1;
                s1 += x1 + s0;
            }
        }

        return (s0, s1);
    }
}
