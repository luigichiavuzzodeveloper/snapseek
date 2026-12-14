using System.Text.Json;
using Snapseek.Core.Logging;
using Snapseek.Core.Search;

namespace Snapseek.Core.Services;

public sealed record RecentItem(string Path, int Count, DateTime LastUsedUtc);

/// <summary>
/// Items opened through Snapseek, ranked by "frecency" (frequency with a recency half-life).
/// Stored locally in %LOCALAPPDATA%\Snapseek\recent.json. Thread-safe.
/// </summary>
public sealed class RecentStore
{
    public const int MaxItems = 200;
    private static readonly TimeSpan HalfLife = TimeSpan.FromDays(14);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly object _gate = new();
    private readonly object _saveGate = new();
    private readonly Dictionary<string, RecentItem> _items = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _file;
    private readonly ILog _log;
    private readonly Func<DateTime> _utcNow;

    public RecentStore(string? file, ILog? log = null, Func<DateTime>? utcNow = null)
    {
        _file = file;
        _log = log ?? NullLog.Instance;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public event EventHandler? Changed;

    public void Load()
    {
        if (_file is null || !File.Exists(_file))
        {
            return;
        }

        try
        {
            var items = JsonSerializer.Deserialize<List<RecentItem>>(File.ReadAllText(_file), JsonOptions) ?? new();
            lock (_gate)
            {
                _items.Clear();
                foreach (var item in items.Where(i => !string.IsNullOrWhiteSpace(i.Path) && i.Count > 0))
                {
                    _items[item.Path] = item;
                }
            }
        }
        catch (JsonException ex)
        {
            _log.Warn("Recent items file is corrupt; starting empty", ex);
        }
        catch (IOException ex)
        {
            _log.Warn("Cannot read recent items", ex);
        }
    }

    public void Record(string path)
    {
        lock (_gate)
        {
            var now = _utcNow();
            _items[path] = _items.TryGetValue(path, out var existing)
                ? existing with { Count = existing.Count + 1, LastUsedUtc = now }
                : new RecentItem(path, 1, now);
            Prune(now);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        SaveInBackground();
    }

    public void Remove(string path)
    {
        bool removed;
        lock (_gate)
        {
            removed = _items.Remove(path);
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
            SaveInBackground();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _items.Clear();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        SaveInBackground();
    }

    /// <summary>Items ordered by frecency, best first.</summary>
    public IReadOnlyList<RecentItem> GetTop(int count)
    {
        lock (_gate)
        {
            var now = _utcNow();
            return _items.Values.OrderByDescending(i => Frecency(i, now)).ThenByDescending(i => i.LastUsedUtc).Take(count).ToList();
        }
    }

    /// <summary>Search boost per path, scaled to 0..<see cref="Scoring.MaxBoost"/>.</summary>
    public IReadOnlyDictionary<string, int> GetBoosts()
    {
        lock (_gate)
        {
            var now = _utcNow();
            var result = new Dictionary<string, int>(_items.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var item in _items.Values)
            {
                result[item.Path] = (int)(Scoring.MaxBoost * Math.Min(1.0, Frecency(item, now)));
            }

            return result;
        }
    }

    /// <summary>~0.25 for one use today, 1.0 for 15+ uses today, halves every 14 days.</summary>
    internal static double Frecency(RecentItem item, DateTime now)
    {
        var age = Math.Max(0, (now - item.LastUsedUtc).TotalDays);
        var frequency = Math.Log2(1 + item.Count) / 4.0;
        return frequency * Math.Pow(0.5, age / HalfLife.TotalDays);
    }

    public void Save()
    {
        if (_file is null)
        {
            return;
        }

        List<RecentItem> snapshot;
        lock (_gate)
        {
            snapshot = _items.Values.ToList();
        }

        try
        {
            lock (_saveGate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                var temp = _file + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(snapshot, JsonOptions));
                File.Move(temp, _file, overwrite: true);
            }
        }
        catch (IOException ex)
        {
            _log.Warn("Cannot save recent items", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            _log.Warn("Cannot save recent items", ex);
        }
    }

    private void SaveInBackground()
    {
        if (_file is not null)
        {
            Task.Run(Save);
        }
    }

    private void Prune(DateTime now)
    {
        if (_items.Count <= MaxItems)
        {
            return;
        }

        foreach (var item in _items.Values.OrderBy(i => Frecency(i, now)).Take(_items.Count - MaxItems).ToList())
        {
            _items.Remove(item.Path);
        }
    }
}
