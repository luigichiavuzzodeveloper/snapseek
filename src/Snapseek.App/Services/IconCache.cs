using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Snapseek.App.Interop;
using Snapseek.Core.Logging;

namespace Snapseek.App.Services;

/// <summary>
/// Shell icons cached per extension (not per file), loaded on a background STA thread.
/// SHGFI_USEFILEATTRIBUTES means the file itself is never touched, so lookups are fast and safe.
/// </summary>
internal sealed class IconCache : IDisposable
{
    private const string FolderKey = "<folder>";
    private const string NoExtensionKey = "<none>";

    private readonly ConcurrentDictionary<string, Task<ImageSource?>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly BlockingCollection<(string Key, TaskCompletionSource<ImageSource?> Completion)> _requests = new();
    private readonly Thread _worker;
    private readonly ILog _log;

    public IconCache(ILog log)
    {
        _log = log;
        _worker = new Thread(Work) { IsBackground = true, Name = "Snapseek icon loader", Priority = ThreadPriority.BelowNormal };
        _worker.SetApartmentState(ApartmentState.STA);
        _worker.Start();
    }

    public static string KeyFor(string path, bool isDirectory)
    {
        if (isDirectory)
        {
            return FolderKey;
        }

        var extension = Path.GetExtension(path);
        return string.IsNullOrEmpty(extension) ? NoExtensionKey : extension.ToLowerInvariant();
    }

    /// <summary>Returns the cached icon immediately when it is ready, else null (use <see cref="GetAsync"/>).</summary>
    public ImageSource? TryGetCached(string path, bool isDirectory) =>
        _cache.TryGetValue(KeyFor(path, isDirectory), out var task) && task.IsCompletedSuccessfully ? task.Result : null;

    public Task<ImageSource?> GetAsync(string path, bool isDirectory)
    {
        return _cache.GetOrAdd(KeyFor(path, isDirectory), key =>
        {
            var completion = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_requests.IsAddingCompleted)
            {
                _requests.Add((key, completion));
            }
            else
            {
                completion.SetResult(null);
            }

            return completion.Task;
        });
    }

    public void Dispose()
    {
        _requests.CompleteAdding();
    }

    private void Work()
    {
        foreach (var (key, completion) in _requests.GetConsumingEnumerable())
        {
            completion.TrySetResult(Load(key));
        }
    }

    private ImageSource? Load(string key)
    {
        var info = default(NativeMethods.SHFILEINFOW);
        var (path, attributes) = key switch
        {
            FolderKey => ("folder", NativeMethods.FILE_ATTRIBUTE_DIRECTORY),
            NoExtensionKey => ("file", NativeMethods.FILE_ATTRIBUTE_NORMAL),
            _ => ("file" + key, NativeMethods.FILE_ATTRIBUTE_NORMAL),
        };
        var flags = NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON | NativeMethods.SHGFI_USEFILEATTRIBUTES;
        var result = NativeMethods.SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFOW>(), flags);
        if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
        {
            _log.Debug($"No shell icon for {key}");
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (COMException ex)
        {
            _log.Warn($"Cannot convert icon for {key}", ex);
            return null;
        }
        finally
        {
            NativeMethods.DestroyIcon(info.hIcon);
        }
    }
}
