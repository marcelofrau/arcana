namespace Arcana.App.ViewModels;

public sealed record FileBrowserResult(FileBrowserAction Action, IReadOnlyList<string> Paths);

public enum FileBrowserAction
{
    Cancel,
    Open,
    AddToArchive,
    ExtractTo,
    ExtractHere,
    Test,
}
