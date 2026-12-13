using Arcana.App.Services;
using FluentAssertions;

namespace Arcana.App.Tests.Integration;

public sealed class FileBrowserServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arcana-browser-" + Guid.NewGuid().ToString("N"));

    public FileBrowserServiceTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void GetItems_ShouldSortFoldersBeforeFiles()
    {
        Directory.CreateDirectory(Path.Combine(_root, "z-folder"));
        File.WriteAllText(Path.Combine(_root, "a-file.txt"), "abc");

        var items = new FileBrowserService().GetItems(_root);

        items.Select(item => item.Name).Should().ContainInOrder("z-folder", "a-file.txt");
        items[0].IsDirectory.Should().BeTrue();
        items[1].Size.Should().Be(3);
    }

    [Fact]
    public void GetItems_ShouldReturnEmptyForMissingPath()
    {
        new FileBrowserService().GetItems(Path.Combine(_root, "missing")).Should().BeEmpty();
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
