using System.Diagnostics;
using System.Globalization;

namespace Snapseek.App.Services;

/// <summary>One-line memory snapshot for the debug log (used to profile startup and idle).</summary>
internal static class MemoryReport
{
    private const double MB = 1024 * 1024;

    public static string Describe()
    {
        var info = GC.GetGCMemoryInfo();
        using var process = Process.GetCurrentProcess();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"managed {GC.GetTotalMemory(false) / MB:F1} MB (heap {info.HeapSizeBytes / MB:F1}, committed {info.TotalCommittedBytes / MB:F1}, " +
            $"LOH {info.GenerationInfo[3].SizeAfterBytes / MB:F1}), working set {process.WorkingSet64 / MB:F1} MB, " +
            $"private {process.PrivateMemorySize64 / MB:F1} MB, threads {process.Threads.Count} (pool {ThreadPool.ThreadCount}), CPU {process.TotalProcessorTime.TotalSeconds:F2} s");
    }
}
