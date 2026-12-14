using System.Runtime.InteropServices;
using System.Text;

namespace Snapseek.Core.Indexing;

public sealed record LoadedIndex(FileIndex Index, string Fingerprint, DateTime SavedUtc);

/// <summary>
/// Versioned binary persistence of a <see cref="FileIndex"/> (%LOCALAPPDATA%\Snapseek\index.bin).
/// </summary>
/// <remarks>
/// Layout (little endian):
/// magic "SNAPSEEK" | int format | int entries | int chars | int ranges | long savedUtcTicks | string fingerprint |
/// int[] nameOffsets | ushort[] nameLengths | int[] parents | byte[] flags | uint[] modified | ushort[] pathLengths |
/// char[] names | (int dir, int start, int length)[] ranges | magic "SNAPEND!" | int entries.
/// The folded name buffer is rebuilt on load. Files are written to a temp file and moved into place,
/// so a crash never leaves a half-written index. Anything unexpected raises <see cref="InvalidDataException"/>
/// and the caller falls back to a fresh scan.
/// </remarks>
public static class IndexStore
{
    public const int FormatVersion = 1;
    private const int MaxEntries = 200_000_000;
    private static readonly byte[] HeaderMagic = "SNAPSEEK"u8.ToArray();
    private static readonly byte[] TrailerMagic = "SNAPEND!"u8.ToArray();

    /// <summary>Saves the index. Takes the read lock; tombstones and scattered children are compacted away first.</summary>
    public static void Save(FileIndex index, string path, string fingerprint)
    {
        FileIndex snapshot;
        index.Lock.EnterReadLock();
        try
        {
            if (index.DeletedCount == 0 && !index.HasScatteredChildren)
            {
                WriteFile(index, path, fingerprint);
                return;
            }

            snapshot = index.Compact();
        }
        finally
        {
            index.Lock.ExitReadLock();
        }

        WriteFile(snapshot, path, fingerprint);
    }

    public static LoadedIndex Load(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        try
        {
            if (!reader.ReadBytes(HeaderMagic.Length).AsSpan().SequenceEqual(HeaderMagic))
            {
                throw new InvalidDataException("Not a Snapseek index file.");
            }

            var format = reader.ReadInt32();
            if (format != FormatVersion)
            {
                throw new InvalidDataException($"Unsupported index format {format} (expected {FormatVersion}).");
            }

            var count = reader.ReadInt32();
            var charCount = reader.ReadInt32();
            var rangeCount = reader.ReadInt32();
            var savedTicks = reader.ReadInt64();
            var fingerprint = reader.ReadString();
            if (count is < 0 or > MaxEntries || charCount < 0 || rangeCount < 0 || rangeCount > count
                || savedTicks < DateTime.MinValue.Ticks || savedTicks > DateTime.MaxValue.Ticks)
            {
                throw new InvalidDataException("Index header is corrupt.");
            }

            var index = new FileIndex
            {
                NameOffsets = new int[count],
                NameLengths = new ushort[count],
                Parents = new int[count],
                Flags = new EntryFlags[count],
                Modified = new uint[count],
                PathLengths = new ushort[count],
                Names = new char[charCount],
                Folded = new char[charCount],
            };

            ReadArray(stream, index.NameOffsets);
            ReadArray(stream, index.NameLengths);
            ReadArray(stream, index.Parents);
            ReadArray(stream, MemoryMarshal.Cast<EntryFlags, byte>(index.Flags.AsSpan()));
            ReadArray(stream, index.Modified);
            ReadArray(stream, index.PathLengths);
            ReadArray(stream, index.Names);

            var ranges = new KeyValuePair<int, FileIndex.ChildRange>[rangeCount];
            var rawRanges = new int[rangeCount * 3];
            ReadArray(stream, rawRanges);
            for (var i = 0; i < rangeCount; i++)
            {
                ranges[i] = new(rawRanges[i * 3], new FileIndex.ChildRange(rawRanges[(i * 3) + 1], rawRanges[(i * 3) + 2]));
            }

            if (!reader.ReadBytes(TrailerMagic.Length).AsSpan().SequenceEqual(TrailerMagic) || reader.ReadInt32() != count)
            {
                throw new InvalidDataException("Index file is truncated.");
            }

            Validate(index, count, charCount, ranges);
            index.RestoreAfterLoad(count, charCount, ranges);
            return new LoadedIndex(index, fingerprint, new DateTime(savedTicks, DateTimeKind.Utc));
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("Index file is truncated.", ex);
        }
    }

    private static void WriteFile(FileIndex index, string path, string fingerprint)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = path + ".tmp";
        var count = index.Count;
        var ranges = index.ChildRanges.OrderBy(p => p.Key).ToArray();
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(HeaderMagic);
            writer.Write(FormatVersion);
            writer.Write(count);
            writer.Write(index.CharCount);
            writer.Write(ranges.Length);
            writer.Write(DateTime.UtcNow.Ticks);
            writer.Write(fingerprint);
            writer.Flush();

            WriteArray(stream, index.NameOffsets.AsSpan(0, count));
            WriteArray(stream, index.NameLengths.AsSpan(0, count));
            WriteArray(stream, index.Parents.AsSpan(0, count));
            WriteArray(stream, MemoryMarshal.Cast<EntryFlags, byte>(index.Flags.AsSpan(0, count)));
            WriteArray(stream, index.Modified.AsSpan(0, count));
            WriteArray(stream, index.PathLengths.AsSpan(0, count));
            WriteArray(stream, index.Names.AsSpan(0, index.CharCount));

            var rawRanges = new int[ranges.Length * 3];
            for (var i = 0; i < ranges.Length; i++)
            {
                rawRanges[i * 3] = ranges[i].Key;
                rawRanges[(i * 3) + 1] = ranges[i].Value.Start;
                rawRanges[(i * 3) + 2] = ranges[i].Value.Length;
            }

            WriteArray(stream, rawRanges.AsSpan());
            writer.Write(TrailerMagic);
            writer.Write(count);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        File.Move(temp, path, overwrite: true);
    }

    private static void WriteArray<T>(Stream stream, ReadOnlySpan<T> values)
        where T : struct
    {
        stream.Write(MemoryMarshal.AsBytes(values));
    }

    private static void WriteArray<T>(Stream stream, Span<T> values)
        where T : struct
    {
        stream.Write(MemoryMarshal.AsBytes(values));
    }

    private static void ReadArray<T>(Stream stream, T[] values)
        where T : struct
    {
        ReadArray(stream, values.AsSpan());
    }

    private static void ReadArray<T>(Stream stream, Span<T> values)
        where T : struct
    {
        stream.ReadExactly(MemoryMarshal.AsBytes(values));
    }

    /// <summary>Structural checks that guarantee no cycles or out-of-range reads after loading.</summary>
    private static void Validate(FileIndex index, int count, int charCount, KeyValuePair<int, FileIndex.ChildRange>[] ranges)
    {
        var previousEnd = 0;
        for (var i = 0; i < count; i++)
        {
            var offset = index.NameOffsets[i];
            var end = offset + index.NameLengths[i];
            if (offset < previousEnd || index.NameLengths[i] == 0 || end >= charCount || index.Names[end] != FileIndex.NameSeparator)
            {
                throw new InvalidDataException($"Corrupt name table at entry {i}.");
            }

            previousEnd = end + 1;
            var isRoot = (index.Flags[i] & EntryFlags.Root) != 0;
            var parent = index.Parents[i];
            if (isRoot ? parent != -1 : (parent < 0 || parent >= i || (index.Flags[parent] & EntryFlags.Directory) == 0))
            {
                throw new InvalidDataException($"Corrupt parent link at entry {i}.");
            }
        }

        foreach (var (directory, range) in ranges)
        {
            if (directory < 0 || directory >= count || range.Start <= directory || range.Length <= 0
                || (long)range.Start + range.Length > count)
            {
                throw new InvalidDataException("Corrupt child range.");
            }

            for (var i = range.Start; i < range.Start + range.Length; i++)
            {
                if (index.Parents[i] != directory)
                {
                    throw new InvalidDataException("Child range does not match parent links.");
                }
            }
        }
    }
}
