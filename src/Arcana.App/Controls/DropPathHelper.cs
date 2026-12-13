using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace Arcana.App.Controls;

internal static class DropPathHelper
{
    public static IReadOnlyList<string> GetLocalPaths(IDataTransfer data)
    {
        if (!data.Formats.Contains(DataFormat.File))
            return [];

        var files = DataTransferExtensions.TryGetFiles(data);
        if (files is not { Length: > 0 })
            return [];

        return files
            .Select(file => file.TryGetLocalPath() ?? file.Path.LocalPath)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
