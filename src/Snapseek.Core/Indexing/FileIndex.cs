using Snapseek.Core.Text;

namespace Snapseek.Core.Indexing;

[Flags]
public enum EntryFlags : byte
{
    None = 0,
    Directory = 1,
    Deleted = 2,
    Root = 4,
}

/// <summary>
/// Compact in-memory index of file system entries.
/// </summary>
/// <remarks>
/// Layout is struct-of-arrays: no object per file. All names live in one char buffer
/// (separated by '\0'), with a folded (lowercase, accent-free) copy in a second buffer of the same
/// layout, so a substring search over every name is one vectorized scan.
/// Children of a directory written in one block (scan, compaction) form a contiguous range; children
/// added later by live updates are kept in a small side list. Removed entries are tombstoned and
/// physically dropped by <see cref="Compact"/>.
/// The class is not thread-safe by itself: readers and writers synchronize through <see cref="Lock"/>.
/// </remarks>
public sealed class FileIndex
{
    internal const char NameSeparator = '\0';
    private const int InitialEntries = 1024;
    private const int InitialChars = 16 * 1024;

    internal int[] NameOffsets;
    internal ushort[] NameLengths;
    internal int[] Parents;
    internal EntryFlags[] Flags;
    internal uint[] Modified;
    internal ushort[] PathLengths;
    internal char[] Names;
    internal char[] Folded;
    internal int Count;
    internal int CharCount;

    private readonly Dictionary<int, ChildRange> _childRanges = new();
    private readonly Dictionary<int, List<int>> _extraChildren = new();
    private readonly List<int> _roots = new();
    private int _openParent = -1;
    private int _openStart;

    public FileIndex()
        : this(InitialEntries, InitialChars)
    {
    }

    /// <summary>Creates an index pre-sized for a bulk build (e.g. a re-scan sized from the previous index).</summary>
    public FileIndex(int entryCapacity, int charCapacity)
    {
        entryCapacity = Math.Max(entryCapacity, 16);
        charCapacity = Math.Max(charCapacity, 256);
        NameOffsets = new int[entryCapacity];
        NameLengths = new ushort[entryCapacity];
        Parents = new int[entryCapacity];
        Flags = new EntryFlags[entryCapacity];
        Modified = new uint[entryCapacity];
        PathLengths = new ushort[entryCapacity];
        Names = new char[charCapacity];
        Folded = new char[charCapacity];
    }

    public ReaderWriterLockSlim Lock { get; } = new(LockRecursionPolicy.NoRecursion);

    /// <summary>Incremented on every change; lets callers cache derived data.</summary>
    public long Version { get; private set; }

    public int TotalCount => Count;
    public int DeletedCount { get; private set; }
    public int LiveCount => Count - DeletedCount;

    /// <summary>Entries added outside a contiguous block (live updates) since the last compaction.</summary>
    public int ScatteredCount { get; private set; }

    public IReadOnlyList<int> Roots => _roots;

    internal readonly record struct ChildRange(int Start, int Length);

    // ---- Reading -------------------------------------------------------------------------

    public ReadOnlySpan<char> GetName(int index) => Names.AsSpan(NameOffsets[index], NameLengths[index]);

    internal ReadOnlySpan<char> GetFoldedName(int index) => Folded.AsSpan(NameOffsets[index], NameLengths[index]);

    public int GetParent(int index) => Parents[index];

    public bool IsDirectory(int index) => (Flags[index] & EntryFlags.Directory) != 0;

    public bool IsDeleted(int index) => (Flags[index] & EntryFlags.Deleted) != 0;

    public bool IsRoot(int index) => (Flags[index] & EntryFlags.Root) != 0;

    public DateTime GetModifiedUtc(int index) => TimeStamp.ToDateTime(Modified[index]);

    /// <summary>Approximate managed memory held by the index arrays, in bytes.</summary>
    public long EstimateMemoryBytes()
    {
        long perEntry = sizeof(int) + sizeof(ushort) + sizeof(int) + sizeof(byte) + sizeof(uint) + sizeof(ushort);
        return (perEntry * NameOffsets.LongLength) + (2L * sizeof(char) * Names.LongLength)
            + (_childRanges.Count * 24L) + (ScatteredCount * 8L);
    }

    public string GetFullPath(int index)
    {
        var length = ComputePathLength(index);
        return string.Create(length, (Index: this, Entry: index), static (span, state) =>
        {
            var ix = state.Index;
            var pos = span.Length;
            var current = state.Entry;
            if (ix.IsRoot(current))
            {
                ix.GetName(current).CopyTo(span);
                if (span.Length > ix.NameLengths[current])
                {
                    span[^1] = '\\';
                }

                return;
            }

            while (true)
            {
                var name = ix.GetName(current);
                pos -= name.Length;
                name.CopyTo(span[pos..]);
                pos--;
                span[pos] = '\\';
                current = ix.Parents[current];
                if (ix.IsRoot(current))
                {
                    ix.GetName(current).CopyTo(span);
                    return;
                }
            }
        });
    }

    private int ComputePathLength(int index)
    {
        if (IsRoot(index))
        {
            return RootPathLength(index);
        }

        var length = 0;
        var current = index;
        while (!IsRoot(current))
        {
            length += NameLengths[current] + 1;
            current = Parents[current];
        }

        return length + NameLengths[current];
    }

    /// <summary>"C:" is shown as "C:\"; other root names (used for test roots) are shown as-is.</summary>
    private int RootPathLength(int root)
    {
        var name = GetName(root);
        return name.Length > 0 && name[^1] == ':' ? name.Length + 1 : name.Length;
    }

    /// <summary>Live children of a directory (contiguous block first, then later additions).</summary>
    public IEnumerable<int> EnumerateChildren(int directory)
    {
        if (_childRanges.TryGetValue(directory, out var range))
        {
            for (var i = range.Start; i < range.Start + range.Length; i++)
            {
                if (!IsDeleted(i))
                {
                    yield return i;
                }
            }
        }

        if (_extraChildren.TryGetValue(directory, out var extra))
        {
            // Copy: callers may modify the index while enumerating.
            foreach (var i in extra.ToArray())
            {
                if (!IsDeleted(i))
                {
                    yield return i;
                }
            }
        }
    }

    /// <summary>Finds a live child by name (case-insensitive, like NTFS). Returns -1 if absent.</summary>
    public int FindChild(int directory, ReadOnlySpan<char> name)
    {
        if (_childRanges.TryGetValue(directory, out var range))
        {
            for (var i = range.Start; i < range.Start + range.Length; i++)
            {
                if (!IsDeleted(i) && GetName(i).Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }

        if (_extraChildren.TryGetValue(directory, out var extra))
        {
            foreach (var i in extra)
            {
                if (!IsDeleted(i) && GetName(i).Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }

        return -1;
    }

    public int FindRoot(ReadOnlySpan<char> name)
    {
        foreach (var root in _roots)
        {
            if (!IsDeleted(root) && GetName(root).Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return root;
            }
        }

        return -1;
    }

    /// <summary>Resolves a full path to a live entry. Returns -1 if it is not indexed.</summary>
    public int FindPath(ReadOnlySpan<char> path)
    {
        path = path.TrimEnd('\\');
        var root = FindRootFor(path, out var rest);
        if (root < 0)
        {
            return -1;
        }

        var current = root;
        while (!rest.IsEmpty)
        {
            var separator = rest.IndexOf('\\');
            var part = separator < 0 ? rest : rest[..separator];
            rest = separator < 0 ? ReadOnlySpan<char>.Empty : rest[(separator + 1)..];
            if (part.IsEmpty)
            {
                continue;
            }

            current = FindChild(current, part);
            if (current < 0)
            {
                return -1;
            }
        }

        return current;
    }

    /// <summary>Longest root whose path is a prefix of <paramref name="path"/> at a separator boundary.</summary>
    private int FindRootFor(ReadOnlySpan<char> path, out ReadOnlySpan<char> rest)
    {
        var best = -1;
        var bestLength = -1;
        foreach (var root in _roots)
        {
            if (IsDeleted(root))
            {
                continue;
            }

            var name = GetName(root);
            if (name.Length > bestLength && path.StartsWith(name, StringComparison.OrdinalIgnoreCase)
                && (path.Length == name.Length || path[name.Length] == '\\'))
            {
                best = root;
                bestLength = name.Length;
            }
        }

        rest = best < 0 ? default : path[Math.Min(path.Length, bestLength + 1)..];
        return best;
    }

    // ---- Writing -------------------------------------------------------------------------

    /// <summary>Adds a root such as "C:" (shown as "C:\") or an absolute folder path without trailing separator.</summary>
    public int AddRoot(ReadOnlySpan<char> name, uint modified = 0)
    {
        if (_openParent >= 0)
        {
            throw new InvalidOperationException("Cannot add a root inside a child block.");
        }

        var index = Append(-1, name.TrimEnd('\\'), EntryFlags.Directory | EntryFlags.Root, modified);
        PathLengths[index] = ClampPath(RootPathLength(index));
        _roots.Add(index);
        return index;
    }

    /// <summary>Starts a block: entries added for <paramref name="directory"/> until <see cref="EndChildren"/> are contiguous.</summary>
    public void BeginChildren(int directory)
    {
        if (_openParent >= 0)
        {
            throw new InvalidOperationException("A child block is already open.");
        }

        if (!IsDirectory(directory))
        {
            throw new ArgumentException("Entry is not a directory.", nameof(directory));
        }

        _openParent = directory;
        _openStart = Count;
    }

    public void EndChildren()
    {
        if (_openParent < 0)
        {
            throw new InvalidOperationException("No child block is open.");
        }

        var length = Count - _openStart;
        if (length > 0)
        {
            if (_childRanges.ContainsKey(_openParent))
            {
                // The directory already has a block (e.g. re-scanned): keep the new children on the side.
                var extra = GetExtraList(_openParent);
                for (var i = _openStart; i < Count; i++)
                {
                    extra.Add(i);
                }

                ScatteredCount += length;
            }
            else
            {
                _childRanges[_openParent] = new ChildRange(_openStart, length);
            }
        }

        _openParent = -1;
    }

    public int AddEntry(int parent, ReadOnlySpan<char> name, bool isDirectory, uint modified)
    {
        if ((uint)parent >= (uint)Count || !IsDirectory(parent))
        {
            throw new ArgumentException("Parent must be an existing directory.", nameof(parent));
        }

        var index = Append(parent, name, isDirectory ? EntryFlags.Directory : EntryFlags.None, modified);
        PathLengths[index] = ClampPath(PathLengths[parent] + (IsRoot(parent) && GetName(parent)[^1] == ':' ? 0 : 1) + name.Length);
        if (parent != _openParent)
        {
            GetExtraList(parent).Add(index);
            ScatteredCount++;
        }

        return index;
    }

    /// <summary>Tombstones an entry and, for directories, everything below it.</summary>
    public void Remove(int index)
    {
        if (IsDeleted(index))
        {
            return;
        }

        var stack = new Stack<int>();
        stack.Push(index);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (IsDeleted(current))
            {
                continue;
            }

            if (IsDirectory(current))
            {
                foreach (var child in EnumerateChildren(current))
                {
                    stack.Push(child);
                }
            }

            Flags[current] |= EntryFlags.Deleted;
            DeletedCount++;
        }

        if (IsRoot(index))
        {
            _roots.Remove(index);
        }

        Version++;
    }

    public void SetModified(int index, uint modified)
    {
        Modified[index] = modified;
        Version++;
    }

    private List<int> GetExtraList(int directory)
    {
        if (!_extraChildren.TryGetValue(directory, out var list))
        {
            list = new List<int>(4);
            _extraChildren[directory] = list;
        }

        return list;
    }

    private int Append(int parent, ReadOnlySpan<char> name, EntryFlags flags, uint modified)
    {
        if (name.IsEmpty || name.Length > ushort.MaxValue)
        {
            throw new ArgumentException("Name length is out of range.", nameof(name));
        }

        if (name.Contains(NameSeparator))
        {
            throw new ArgumentException("Name contains a NUL character.", nameof(name));
        }

        EnsureEntryCapacity(Count + 1);
        EnsureCharCapacity(CharCount + name.Length + 1);

        var index = Count++;
        NameOffsets[index] = CharCount;
        NameLengths[index] = (ushort)name.Length;
        Parents[index] = parent;
        Flags[index] = flags;
        Modified[index] = modified;

        name.CopyTo(Names.AsSpan(CharCount));
        CharFolding.Fold(name, Folded.AsSpan(CharCount));
        CharCount += name.Length;
        Names[CharCount] = NameSeparator;
        Folded[CharCount] = NameSeparator;
        CharCount++;

        Version++;
        return index;
    }

    private static ushort ClampPath(int length) => (ushort)Math.Min(length, ushort.MaxValue);

    private void EnsureEntryCapacity(int required)
    {
        if (required <= NameOffsets.Length)
        {
            return;
        }

        var size = Math.Max(required, Grow(NameOffsets.Length));
        Array.Resize(ref NameOffsets, size);
        Array.Resize(ref NameLengths, size);
        Array.Resize(ref Parents, size);
        Array.Resize(ref Flags, size);
        Array.Resize(ref Modified, size);
        Array.Resize(ref PathLengths, size);
    }

    private void EnsureCharCapacity(int required)
    {
        if (required <= Names.Length)
        {
            return;
        }

        var size = Math.Max(required, Grow(Names.Length));
        Array.Resize(ref Names, size);
        Array.Resize(ref Folded, size);
    }

    /// <summary>
    /// Doubles small arrays; large ones grow by a quarter, so a live addition to a big trimmed index
    /// does not allocate twice its size.
    /// </summary>
    private static int Grow(int length) =>
        (int)Math.Min(Array.MaxLength, length < 1 << 20 ? length * 2L : length + (length / 4L));

    /// <summary>
    /// Releases unused array capacity (call after a bulk build), keeping ~1/64 headroom for live additions.
    /// </summary>
    public void TrimExcess()
    {
        var entries = Count + (Count / 64) + 64;
        var chars = CharCount + (CharCount / 64) + 1024;
        if (NameOffsets.Length > entries)
        {
            Array.Resize(ref NameOffsets, entries);
            Array.Resize(ref NameLengths, entries);
            Array.Resize(ref Parents, entries);
            Array.Resize(ref Flags, entries);
            Array.Resize(ref Modified, entries);
            Array.Resize(ref PathLengths, entries);
        }

        if (Names.Length > chars)
        {
            Array.Resize(ref Names, chars);
            Array.Resize(ref Folded, chars);
        }
    }

    // ---- Bulk operations -----------------------------------------------------------------

    /// <summary>Returns a new index with tombstones dropped and every directory's children contiguous.</summary>
    public FileIndex Compact()
    {
        var result = new FileIndex();
        result.CopyTreesFrom(this, _roots);
        result.TrimExcess();
        result.Version = Version + 1;
        return result;
    }

    /// <summary>Copies the live trees under <paramref name="roots"/> of <paramref name="source"/> into this index.</summary>
    public void CopyTreesFrom(FileIndex source, IEnumerable<int> roots)
    {
        var queue = new Queue<(int Source, int Target)>();
        foreach (var root in roots.ToArray())
        {
            if (source.IsDeleted(root))
            {
                continue;
            }

            var newRoot = AddRoot(source.GetName(root), source.Modified[root]);
            queue.Enqueue((root, newRoot));
        }

        CopyBreadthFirst(source, queue);
    }

    /// <summary>
    /// Copies everything below <paramref name="sourceDirectory"/> of <paramref name="source"/> under
    /// <paramref name="targetDirectory"/> of this index (used to apply a re-scanned subtree).
    /// </summary>
    public void GraftChildren(FileIndex source, int sourceDirectory, int targetDirectory)
    {
        var queue = new Queue<(int Source, int Target)>();
        queue.Enqueue((sourceDirectory, targetDirectory));
        CopyBreadthFirst(source, queue);
    }

    /// <summary>Removes every live child of a directory (the directory itself stays).</summary>
    public void RemoveChildren(int directory)
    {
        foreach (var child in EnumerateChildren(directory).ToArray())
        {
            Remove(child);
        }
    }

    private void CopyBreadthFirst(FileIndex source, Queue<(int Source, int Target)> queue)
    {
        while (queue.Count > 0)
        {
            var (from, to) = queue.Dequeue();
            BeginChildren(to);
            foreach (var child in source.EnumerateChildren(from))
            {
                var isDirectory = source.IsDirectory(child);
                var added = AddEntry(to, source.GetName(child), isDirectory, source.Modified[child]);
                if (isDirectory)
                {
                    queue.Enqueue((child, added));
                }
            }

            EndChildren();
        }
    }

    // ---- Persistence support -------------------------------------------------------------

    internal IReadOnlyDictionary<int, ChildRange> ChildRanges => _childRanges;

    internal bool HasScatteredChildren => _extraChildren.Count > 0;

    /// <summary>Rebuilds derived state after raw arrays were loaded from disk.</summary>
    internal void RestoreAfterLoad(int count, int charCount, IEnumerable<KeyValuePair<int, ChildRange>> ranges)
    {
        Count = count;
        CharCount = charCount;
        CharFolding.Fold(Names.AsSpan(0, charCount), Folded.AsSpan(0, charCount));
        _childRanges.Clear();
        foreach (var pair in ranges)
        {
            _childRanges[pair.Key] = pair.Value;
        }

        _roots.Clear();
        DeletedCount = 0;
        for (var i = 0; i < count; i++)
        {
            if ((Flags[i] & EntryFlags.Root) != 0)
            {
                _roots.Add(i);
            }

            if ((Flags[i] & EntryFlags.Deleted) != 0)
            {
                DeletedCount++;
            }
        }

        Version++;
    }
}
