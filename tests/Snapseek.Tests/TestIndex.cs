using Snapseek.Core.Indexing;

namespace Snapseek.Tests;

/// <summary>Builds small in-memory indexes from path lists. A trailing '\' marks a directory.</summary>
internal static class TestIndex
{
    public static FileIndex FromPaths(params string[] paths)
    {
        var index = new FileIndex();
        foreach (var raw in paths)
        {
            Add(index, raw);
        }

        return index;
    }

    public static int Add(FileIndex index, string raw)
    {
        var isDirectory = raw.EndsWith('\\');
        var parts = raw.TrimEnd('\\').Split('\\');
        var current = index.FindRoot(parts[0]);
        if (current < 0)
        {
            current = index.AddRoot(parts[0]);
        }

        for (var i = 1; i < parts.Length; i++)
        {
            var last = i == parts.Length - 1;
            var child = index.FindChild(current, parts[i]);
            if (child < 0)
            {
                child = index.AddEntry(current, parts[i], !last || isDirectory, 0);
            }

            current = child;
        }

        return current;
    }
}
