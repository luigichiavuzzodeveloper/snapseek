using System.Diagnostics;

namespace Snapseek.Tests;

/// <summary>A throw-away folder tree under %TEMP%\Snapseek.Tests, deleted on dispose.</summary>
internal sealed class TempTree : IDisposable
{
    public TempTree()
    {
        Root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Snapseek.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Path(string relative) => System.IO.Path.Combine(Root, relative);

    /// <summary>Creates files (and their folders); a trailing '\' creates a folder.</summary>
    public TempTree Create(params string[] relativePaths)
    {
        foreach (var relative in relativePaths)
        {
            var full = Path(relative);
            if (relative.EndsWith('\\'))
            {
                Directory.CreateDirectory(full);
            }
            else
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
                File.WriteAllText(full, relative);
            }
        }

        return this;
    }

    /// <summary>Creates an NTFS junction (no admin rights needed, unlike symbolic links).</summary>
    public void CreateJunction(string relativeLink, string relativeTarget)
    {
        var info = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path(relativeLink)}\" \"{Path(relativeTarget)}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(info)!;
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("mklink failed: " + process.StandardError.ReadToEnd());
        }
    }

    public void Dispose()
    {
        // A file system watcher that was just disposed can hold the folder for a moment: retry briefly.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Junctions are removed as links: Directory.Delete(recursive) does not follow them.
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }

                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 10)
            {
                Thread.Sleep(50);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"Could not clean {Root}: {ex.Message}");
                return;
            }
        }
    }
}
