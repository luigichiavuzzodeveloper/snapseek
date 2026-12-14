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
        var (path, attributes) = key switch
        {
            FolderKey => ("folder", NativeMethods.FILE_ATTRIBUTE_DIRECTORY),
            NoExtensionKey => ("file", NativeMethods.FILE_ATTRIBUTE_NORMAL),
            _ => ("file" + key, NativeMethods.FILE_ATTRIBUTE_NORMAL),
        };

        // 48 px from the system image list stays sharp at 150-200% scaling; 32 px is the fallback.
        var icon = LoadExtraLarge(path, attributes);
        if (icon == IntPtr.Zero)
        {
            var info = default(NativeMethods.SHFILEINFOW);
            var flags = NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON | NativeMethods.SHGFI_USEFILEATTRIBUTES;
            if (NativeMethods.SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFOW>(), flags) != IntPtr.Zero)
            {
                icon = info.hIcon;
            }
        }

        if (icon == IntPtr.Zero)
        {
            _log.Debug($"No shell icon for {key}");
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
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
            NativeMethods.DestroyIcon(icon);
        }
    }

    private IntPtr LoadExtraLarge(string path, uint attributes)
    {
        var info = default(NativeMethods.SHFILEINFOW);
        var flags = NativeMethods.SHGFI_SYSICONINDEX | NativeMethods.SHGFI_USEFILEATTRIBUTES;
        if (NativeMethods.SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFOW>(), flags) == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        try
        {
            var iid = NativeMethods.IID_IImageList;
            if (NativeMethods.SHGetImageList(NativeMethods.SHIL_EXTRALARGE, ref iid, out var list) != 0 || list is null)
            {
                return IntPtr.Zero;
            }

            try
            {
                return list.GetIcon(info.iIcon, NativeMethods.ILD_TRANSPARENT, out var icon) == 0 ? icon : IntPtr.Zero;
            }
            finally
            {
                Marshal.ReleaseComObject(list);
            }
        }
        catch (COMException ex)
        {
            _log.Debug($"System image list unavailable: {ex.Message}");
            return IntPtr.Zero;
        }
    }
}
