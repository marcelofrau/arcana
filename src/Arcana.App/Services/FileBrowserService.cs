using Serilog;

namespace Arcana.App.Services;

public sealed class FileBrowserService
{
    private static readonly ILogger Log = Serilog.Log.ForContext<FileBrowserService>();

    public IReadOnlyList<string> GetLocations()
    {
        return DriveInfo.GetDrives()
            .Where(drive => drive.IsReady)
            .Select(drive => drive.RootDirectory.FullName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<FileBrowserItem> GetItems(string path)
    {
        if (!Directory.Exists(path))
            return [];

        var items = new List<FileBrowserItem>();
        TryAdd(items, path, Directory.EnumerateDirectories(path), isDirectory: true);
        TryAdd(items, path, Directory.EnumerateFiles(path), isDirectory: false);
        return items.OrderBy(item => item.IsDirectory ? 0 : 1)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static void TryAdd(List<FileBrowserItem> items, string parent, IEnumerable<string> paths, bool isDirectory)
    {
        try
        {
            foreach (var path in paths)
            {
                try
                {
                    var info = isDirectory ? (FileSystemInfo)new DirectoryInfo(path) : new FileInfo(path);
                    items.Add(new FileBrowserItem(info.Name, info.FullName, isDirectory,
                        isDirectory ? 0 : ((FileInfo)info).Length));
                }
                catch (IOException ex)
                {
                    Log.Warning(ex, "Skipped filesystem item under {Path}", parent);
                }
                catch (UnauthorizedAccessException ex)
                {
                    Log.Warning(ex, "Skipped inaccessible filesystem item under {Path}", parent);
                }
            }
        }
        catch (IOException ex)
        {
            Log.Warning(ex, "Could not enumerate {Path}", parent);
        }
        catch (UnauthorizedAccessException ex)
        {
            Log.Warning(ex, "Cannot access filesystem path {Path}", parent);
        }
    }
}

public sealed record FileBrowserItem(string Name, string FullPath, bool IsDirectory, long Size)
{
    public string Type => IsDirectory ? "Folder" : Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
    public string SizeText => IsDirectory ? string.Empty : FormatSize(Size);

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024 * 1024 * 1024 => $"{bytes / 1024.0 / 1024.0:0.#} MB",
        _ => $"{bytes / 1024.0 / 1024.0 / 1024.0:0.#} GB",
    };
}
