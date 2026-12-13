using System.Diagnostics;
using Arcana.Core.Filesystem;
using FluentAssertions;

namespace Arcana.Core.Tests.Vfs;

public class ImportLinkTests
{
    [Fact]
    public void AddPath_ExplicitDirectoryLink_ImportsTargetUnderLinkName()
    {
        var root = Path.Combine(Path.GetTempPath(), "arcana-link-" + Guid.NewGuid().ToString("N"));
        var target = Path.Combine(root, "target");
        var link = Path.Combine(root, "selected");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "file.txt"), "linked content");
        try
        {
            CreateDirectoryLink(link, target);
            using var vfs = new VirtualFileSystem();
            vfs.AddPath(link);
            var file = vfs.FindNode("selected/file.txt");
            file.Should().NotBeNull();
            using var reader = new StreamReader(file!.OpenRead());
            reader.ReadToEnd().Should().Be("linked content");
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void AddPath_NestedDirectoryLink_RejectsCycle()
    {
        var root = Path.Combine(Path.GetTempPath(), "arcana-link-" + Guid.NewGuid().ToString("N"));
        var link = Path.Combine(root, "cycle");
        Directory.CreateDirectory(root);
        try
        {
            CreateDirectoryLink(link, root);
            using var vfs = new VirtualFileSystem();
            Action import = () => vfs.AddPath(root);
            import.Should().Throw<IOException>().WithMessage("*Symbolic link import is not supported*");
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
            Directory.Delete(root, true);
        }
    }

    private static void CreateDirectoryLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        process.WaitForExit();
        process.ExitCode.Should().Be(0);
    }
}
