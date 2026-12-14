using System.Text;
using Snapseek.Core.Indexing;

namespace Snapseek.Bench;

/// <summary>Deterministic synthetic file tree with realistic names (words, separators, camelCase, digits, accents).</summary>
internal static class SyntheticIndex
{
    private static readonly string[] Words =
    {
        "report", "invoice", "budget", "project", "notes", "draft", "final", "meeting", "summary", "photo",
        "image", "screenshot", "backup", "config", "settings", "readme", "license", "setup", "install", "data",
        "export", "import", "sample", "test", "client", "server", "main", "index", "style", "theme",
        "document", "letter", "contract", "proposal", "quarterly", "annual", "monthly", "weekly", "plan", "roadmap",
        "design", "logo", "banner", "icon", "video", "audio", "music", "podcast", "slides", "presentation",
        "resume", "cover", "family", "holiday", "vacation", "wedding", "birthday", "school", "homework", "thesis",
        "chapter", "book", "recipe", "travel", "ticket", "receipt", "statement", "tax", "payroll", "salary",
        "customer", "order", "product", "catalog", "price", "list", "inventory", "stock", "sales", "marketing",
        "user", "account", "profile", "manual", "guide", "tutorial", "lesson", "course", "exam", "result",
        "archive", "old", "new", "copy", "temp", "work", "personal", "shared", "public", "private",
        "helper", "utils", "service", "controller", "model", "view", "component", "module", "package", "library",
        "build", "release", "debug", "log", "error", "trace", "cache", "session", "token", "schema",
    };

    private static readonly string[] Accented = { "résumé", "café", "crème", "naïve", "über", "señor", "façade", "Ångström", "città", "perché" };

    private static readonly string[] Extensions =
    {
        ".pdf", ".docx", ".xlsx", ".pptx", ".txt", ".md", ".jpg", ".png", ".mp4", ".mp3",
        ".zip", ".cs", ".js", ".ts", ".json", ".xml", ".html", ".css", ".py", ".dll",
        ".exe", ".csv", ".log", ".ini", ".svg", ".psd", ".mov", ".wav", ".7z", ".iso",
    };

    private static readonly string[] TopFolders =
    {
        "Users", "Program Files", "Program Files (x86)", "ProgramData", "Projects", "Data", "Backup", "Games", "Tools", "Media",
    };

    public static FileIndex Build(int target, int seed = 42)
    {
        var random = new Random(seed);
        var index = new FileIndex();
        var root = index.AddRoot(@"C:\", Stamp(random));
        var queue = new Queue<(int Entry, int Depth)>();

        index.BeginChildren(root);
        foreach (var name in TopFolders)
        {
            queue.Enqueue((index.AddEntry(root, name, true, Stamp(random)), 1));
        }

        index.EndChildren();
        var builder = new StringBuilder(64);
        while (queue.Count > 0 && index.TotalCount < target)
        {
            var (directory, depth) = queue.Dequeue();
            var folders = depth < 9 ? random.Next(depth < 3 ? 3 : 0, 7) : 0;
            var files = random.Next(4, 40);
            index.BeginChildren(directory);
            for (var i = 0; i < folders && index.TotalCount < target; i++)
            {
                var child = index.AddEntry(directory, Name(random, builder, folder: true), true, Stamp(random));
                queue.Enqueue((child, depth + 1));
            }

            for (var i = 0; i < files && index.TotalCount < target; i++)
            {
                index.AddEntry(directory, Name(random, builder, folder: false), false, Stamp(random));
            }

            index.EndChildren();
        }

        return index;
    }

    private static uint Stamp(Random random) => (uint)random.Next(1_300_000_000, 1_800_000_000);

    private static string Name(Random random, StringBuilder builder, bool folder)
    {
        builder.Clear();
        var words = random.Next(1, 4);
        var style = random.Next(5); // 0 space, 1 underscore, 2 dash, 3 dot, 4 camelCase
        for (var w = 0; w < words; w++)
        {
            var word = random.Next(100) < 2 ? Accented[random.Next(Accented.Length)] : Words[random.Next(Words.Length)];
            if (w > 0)
            {
                builder.Append(style switch { 0 => " ", 1 => "_", 2 => "-", 3 => ".", _ => string.Empty });
            }

            var capitalize = style == 4 ? w > 0 || random.Next(2) == 0 : random.Next(4) == 0;
            builder.Append(capitalize ? char.ToUpperInvariant(word[0]) + word[1..] : word);
        }

        if (random.Next(3) == 0)
        {
            builder.Append(random.Next(2) == 0 ? " " : "_").Append(random.Next(2000, 2027));
        }
        else if (random.Next(4) == 0)
        {
            builder.Append(" (").Append(random.Next(1, 9)).Append(')');
        }

        if (!folder)
        {
            builder.Append(Extensions[random.Next(Extensions.Length)]);
        }

        return builder.ToString();
    }
}
