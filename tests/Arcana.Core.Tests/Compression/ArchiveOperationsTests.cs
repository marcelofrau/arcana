using Arcana.Core.Compression;
using Arcana.Core.Compression.Formats;
using Arcana.Core.Filesystem;
using FluentAssertions;

namespace Arcana.Core.Tests.Compression;

public class ArchiveOperationsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "arcana-operations", Guid.NewGuid().ToString("N"));

    public ArchiveOperationsTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public async Task DisposingArchive_ReleasesTheFileSoItCanBeDeleted()
    {
        // The GUI offers "delete the archive after extracting". Windows refuses to delete a
        // file this process still has open, so Dispose must close every volume handle.
        var path = Path.Combine(_directory, "sample.zip");
        var source = new Archive
        {
            Format = CompressionFormat.Zip,
            FormatEngine = new ZipEngine(),
            Vfs = new VirtualFileSystem(),
        };
        source.Vfs.AddFile("a.txt", new MemoryStream("hello"u8.ToArray()));

        await using (var stream = File.Create(path))
            await new ZipEngine().SaveAsync(source, stream, new CompressionOptions { Format = CompressionFormat.Zip });
        source.Dispose();

        var opened = await ArchiveFactory.OpenAsync(path);
        opened.Entries.Should().ContainSingle();
        var node = opened.Vfs.FindNode("a.txt");
        node.Should().NotBeNull();
        await using (var content = node!.OpenRead())
            await content.CopyToAsync(Stream.Null); // touch the lazy stream first

        opened.Dispose();

        var delete = () => File.Delete(path);
        delete.Should().NotThrow();
    }

    [Fact]
    public async Task LinkAboveDestination_IsAllowed_LinkInsideIsRejected()
    {
        // macOS mounts /var and /tmp through symlinks, so walking above the destination used to
        // reject every extraction into a temp folder. Links inside the destination stay forbidden.
        if (OperatingSystem.IsWindows()) return; // creating a symlink needs elevated rights here

        var real = Path.Combine(_directory, "real");
        var link = Path.Combine(_directory, "link");
        Directory.CreateDirectory(real);
        Directory.CreateSymbolicLink(link, real);

        using var vfs = new VirtualFileSystem();
        vfs.AddFile("a.txt", new MemoryStream("hello"u8.ToArray()));
        var destination = Path.Combine(link, "out");
        await ArchiveExtractor.ExtractAsync([vfs.FindNode("a.txt")!], destination);
        File.ReadAllText(Path.Combine(real, "out", "a.txt")).Should().Be("hello");

        Directory.CreateSymbolicLink(Path.Combine(destination, "inner"), Path.Combine(_directory, "elsewhere"));
        using var nested = new VirtualFileSystem();
        nested.AddFile("inner/b.txt", new MemoryStream("no"u8.ToArray()));
        Func<Task> throughLink = () => ArchiveExtractor.ExtractAsync([nested.FindNode("inner/b.txt")!], destination);
        await throughLink.Should().ThrowAsync<IOException>();
    }

    [Fact]
    public async Task CorruptedEntry_DoesNotReplaceExistingFile()
    {
        using var vfs = new VirtualFileSystem();
        var node = vfs.AddFile("existing.txt", new MemoryStream("corrupted"u8.ToArray()));
        node.Crc32 = 123;
        var target = Path.Combine(_directory, "existing.txt");
        File.WriteAllText(target, "original");
        Func<Task> extract = () => ArchiveExtractor.ExtractAsync([node], _directory, overwrite: true);
        await extract.Should().ThrowAsync<InvalidDataException>();
        File.ReadAllText(target).Should().Be("original");
        Directory.GetFiles(_directory).Should().ContainSingle();
    }

    [Fact]
    public async Task KeepBothWithApplyToAll_PreservesAllFiles()
    {
        using var vfs = new VirtualFileSystem();
        foreach (var name in new[] { "a.txt", "b.txt" })
        {
            File.WriteAllText(Path.Combine(_directory, name), "original");
            vfs.AddFile(name, new MemoryStream("new"u8.ToArray()));
        }
        var prompts = 0;
        await ArchiveExtractor.ExtractAsync([vfs.Root], _directory, resolveConflict: _ =>
        {
            prompts++;
            return Task.FromResult(new ConflictDecision(ConflictAction.Rename, ApplyToAll: true));
        });
        prompts.Should().Be(1);
        File.ReadAllText(Path.Combine(_directory, "a.txt")).Should().Be("original");
        File.ReadAllText(Path.Combine(_directory, "a (1).txt")).Should().Be("new");
        File.ReadAllText(Path.Combine(_directory, "b (1).txt")).Should().Be("new");
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("folder/../../outside.txt")]
    [InlineData("C:/outside.txt")]
    [InlineData("//server/share/file")]
    [InlineData("file.txt:stream")]
    [InlineData("NUL.txt")]
    [InlineData("folder./file")]
    public void UnsafePaths_AreRejected(string path)
    {
        Action act = () => ArchiveExtractor.GetDestinationPath(_directory, path);
        act.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public async Task SelectedFile_AndEmptyDirectory_AreExtracted()
    {
        using var vfs = new VirtualFileSystem();
        var selected = vfs.AddFile("folder/selected.txt", new MemoryStream("selected"u8.ToArray()));
        vfs.AddFile("other.txt", new MemoryStream("other"u8.ToArray()));
        var empty = vfs.AddDirectory("empty");
        var result = await ArchiveExtractor.ExtractAsync([selected, empty], _directory);
        result.Extracted.Should().Be(1);
        File.ReadAllText(Path.Combine(_directory, "folder", "selected.txt")).Should().Be("selected");
        Directory.Exists(Path.Combine(_directory, "empty")).Should().BeTrue();
        File.Exists(Path.Combine(_directory, "other.txt")).Should().BeFalse();
    }

    [Fact]
    public async Task ExistingFile_IsSkippedUnlessOverwriteWasRequested()
    {
        using var vfs = new VirtualFileSystem();
        vfs.AddFile("existing.txt", new MemoryStream("new"u8.ToArray()));
        var target = Path.Combine(_directory, "existing.txt");
        File.WriteAllText(target, "original");
        (await ArchiveExtractor.ExtractAsync([vfs.Root], _directory)).Skipped.Should().Be(1);
        File.ReadAllText(target).Should().Be("original");
        (await ArchiveExtractor.ExtractAsync([vfs.Root], _directory, overwrite: true)).Overwritten.Should().Be(1);
        File.ReadAllText(target).Should().Be("new");
    }

    [Fact]
    public async Task FileCallbackReportsEveryCompletedResultWithParallelExtraction()
    {
        using var vfs = new VirtualFileSystem();
        for (var i = 0; i < 30; i++)
            vfs.AddFile($"nested/file-{i:D2}.txt", new MemoryStream([1, 2, 3]));
        Directory.CreateDirectory(Path.Combine(_directory, "nested"));
        File.WriteAllText(Path.Combine(_directory, "nested", "file-00.txt"), "existing");
        var reported = new System.Collections.Concurrent.ConcurrentBag<ExtractedFile>();
        var result = await ArchiveExtractor.ExtractAsync([vfs.Root], _directory, reported.Add, maxParallel: 4);
        reported.Should().HaveCount(30);
        reported.Select(f => f.RelativePath).Distinct().Should().HaveCount(30);
        reported.Count(f => f.Status == ExtractStatus.Skipped).Should().Be(1);
        reported.Count(f => f.Status == ExtractStatus.Extracted).Should().Be(29);
        result.Extracted.Should().Be(29);
        File.ReadAllText(Path.Combine(_directory, "nested", "file-00.txt")).Should().Be("existing");
    }

    [Fact]
    public async Task FileCallbackFailureStopsExtractionWithoutBlockingProducer()
    {
        using var vfs = new VirtualFileSystem();
        for (var i = 0; i < 30; i++)
            vfs.AddFile($"file-{i:D2}.txt", new MemoryStream([1]));
        Action<ExtractedFile> fail = _ => throw new IOException("Output failed");
        Func<Task> extract = () => ArchiveExtractor.ExtractAsync([vfs.Root], _directory, fail, maxParallel: 1)
            .WaitAsync(TimeSpan.FromSeconds(10));
        await extract.Should().ThrowAsync<IOException>().WithMessage("Output failed");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrCancelledWrite_PreservesDestinationAndRemovesTemporary(bool cancel)
    {
        var target = Path.Combine(_directory, "existing.zip");
        File.WriteAllText(target, "original");
        using var cts = new CancellationTokenSource();
        Func<Task> act = () => AtomicFile.WriteAsync(target, async (stream, ct) =>
        {
            await stream.WriteAsync("incomplete"u8.ToArray(), ct);
            if (cancel) cts.Cancel();
            else throw new IOException("Simulated write failure");
        }, cts.Token);
        await act.Should().ThrowAsync<Exception>();
        File.ReadAllText(target).Should().Be("original");
        Directory.GetFiles(_directory).Should().ContainSingle();
    }

    [Fact]
    public async Task TraversalIsValidatedBeforeAnyFileIsWritten()
    {
        using var vfs = new VirtualFileSystem();
        vfs.AddFile("valid.txt", new MemoryStream("hello"u8.ToArray()));
        vfs.AddFile("../outside.txt", new MemoryStream("invalid"u8.ToArray()));
        Func<Task> act = () => ArchiveExtractor.ExtractAsync([vfs.Root], _directory);
        await act.Should().ThrowAsync<InvalidDataException>();
        Directory.GetFiles(_directory).Should().BeEmpty();
    }

    [Fact]
    public async Task SaveUsesDestinationFormat_AndCanReplaceAnOpenedArchive()
    {
        using var vfs = new VirtualFileSystem();
        vfs.AddFile("hello.txt", new MemoryStream("hello"u8.ToArray()));
        using var archive = new Archive { Vfs = vfs, FormatEngine = new ZipEngine() };
        var path = Path.Combine(_directory, "archive.zip");
        await ArchiveWriter.SaveAsync(archive, path, new CompressionOptions());
        using var opened = await ArchiveFactory.OpenAsync(path);
        await ArchiveWriter.SaveAsync(opened, path, new CompressionOptions());
        var converted = Path.Combine(_directory, "converted.7z");
        await ArchiveWriter.SaveAsync(opened, converted, new CompressionOptions { Format = CompressionFormat.SevenZip });
        using var reopened = await ArchiveFactory.OpenAsync(converted);
        reopened.Format.Should().Be(CompressionFormat.SevenZip);
        using var content = reopened.Vfs.FindNode("hello.txt")!.OpenRead();
        new StreamReader(content).ReadToEnd().Should().Be("hello");
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
