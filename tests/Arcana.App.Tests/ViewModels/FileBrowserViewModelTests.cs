using Arcana.App.Services;
using Arcana.App.ViewModels;
using FluentAssertions;

namespace Arcana.App.Tests.ViewModels;

public sealed class FileBrowserViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arcana-browser-vm-" + Guid.NewGuid().ToString("N"));

    public FileBrowserViewModelTests()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "a.zip"), "zip");
        File.WriteAllText(Path.Combine(_root, "b.rar"), "rar");
        Directory.CreateDirectory(Path.Combine(_root, "folder"));
    }

    [Fact]
    public void ChooseAction_ShouldRequireSelection()
    {
        var vm = new FileBrowserViewModel(new FileBrowserService(), _root);

        vm.ChooseAction(FileBrowserAction.ExtractTo).Should().BeFalse();
        vm.Action.Should().Be(FileBrowserAction.Cancel);
    }

    [Fact]
    public void Navigate_ShouldEnterSelectedFolder()
    {
        var vm = new FileBrowserViewModel(new FileBrowserService(), _root);
        var folder = vm.Items.Single(item => item.IsDirectory);

        vm.OpenItem(folder);

        vm.CurrentPath.Should().Be(folder.FullPath);
        vm.Confirmed.Should().BeFalse();
    }

    [Fact]
    public void ChooseAction_ShouldReturnAllSelectedPaths()
    {
        var vm = new FileBrowserViewModel(new FileBrowserService(), _root);
        var files = vm.Items.Where(item => !item.IsDirectory).ToArray();

        vm.SetSelection(files);
        vm.ChooseAction(FileBrowserAction.Test).Should().BeTrue();
        vm.Action.Should().Be(FileBrowserAction.Test);
        vm.Selection.Should().HaveCount(2);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
