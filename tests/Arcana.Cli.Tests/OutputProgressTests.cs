using Arcana.Core.Compression;
using FluentAssertions;
using Spectre.Console;

namespace Arcana.Cli.Tests;

public class OutputProgressTests
{
    [Fact]
    public void FileProgressKeepsCountAndEscapesFileNames()
    {
        var task = new ProgressTask(0, "Preparing", 100);
        var progress = Output.FileProgress(task, 12, perFileBytes: true);
        progress.Report(new ProgressReport
        {
            FilesProcessed = 1, TotalFiles = 12, BytesProcessed = 50, TotalBytes = 100,
            CurrentFile = "long [file].txt",
        });
        task.Value.Should().BeApproximately(12.5, 0.001);
        task.Description.Should().Contain(" 1/12 files").And.Contain("long [[file]].txt");
        progress.Report(new ProgressReport { FilesProcessed = 0, TotalFiles = 12, CurrentFile = "older" });
        task.Value.Should().BeApproximately(12.5, 0.001);
        task.Description.Should().NotContain("older");
        progress.Report(new ProgressReport { FilesProcessed = 12, TotalFiles = 12 });
        task.Value.Should().Be(99.9);
    }

    [Fact]
    public void ByteProgressShowsCurrentPartAndBytes()
    {
        var task = new ProgressTask(0, "Preparing", 100);
        var progress = Output.ByteProgress(task, 2);
        progress.Report(new ProgressReport { CurrentFile = "a.001", BytesProcessed = 1024, TotalBytes = 2048, TotalFiles = 2 });
        task.Value.Should().Be(50);
        task.Description.Should().Contain("part 1/2").And.Contain("1.0 KiB/2.0 KiB");
        progress.Report(new ProgressReport { CurrentFile = "a.002", BytesProcessed = 2048, TotalBytes = 2048, FilesProcessed = 1, TotalFiles = 2 });
        task.Description.Should().Contain("part 2/2");
        task.Value.Should().Be(99.9);
    }

    [Fact]
    public void FileProgressRemovesControlCharacters()
    {
        Output.FileProgressDescription(0, 1, "bad\u001b[31m.txt")
            .Should().NotContain("\u001b").And.Contain("bad[[31m.txt");
    }
}
