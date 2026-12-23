using Arcana.Cli.Commands;
using Arcana.Core.Compression;
using FluentAssertions;

namespace Arcana.Cli.Tests;

public class ArchiveCommandTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "arcana-cli", Guid.NewGuid().ToString("N"));
    public ArchiveCommandTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void FormatAssemblyManifestIncludesFallbackFormats()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("Arcana.FormatAssemblies");
        stream.Should().NotBeNull();
        using var reader = new StreamReader(stream!);
        reader.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries).Should().Contain("FileFormat.Ar");
    }

    [Fact]
    public async Task CompressReportsUnsupportedEncryptionWithoutUnhandledException()
    {
        var source = Path.Combine(_directory, "input.txt");
        var output = Path.Combine(_directory, "output.7z");
        File.WriteAllText(source, "content");
        var exitCode = await CompressCommand.Create()
            .Parse([source, "-f", "7z", "-o", output, "-p", "test-only"]).InvokeAsync();
        exitCode.Should().Be(1);
        File.Exists(output).Should().BeFalse();
    }

    [Fact]
    public async Task CompressCancelledDuringPreparationPreservesDestination()
    {
        var source = Path.Combine(_directory, "input.txt");
        var output = Path.Combine(_directory, "output.7z");
        File.WriteAllText(source, "content");
        File.WriteAllText(output, "existing");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var exitCode = await CompressCommand.Create()
            .Parse([source, "-f", "7z", "-o", output]).InvokeAsync(cancellationToken: cts.Token);

        exitCode.Should().Be(130);
        File.ReadAllText(output).Should().Be("existing");
    }

    [Theory]
    [InlineData("zip", CompressionFormat.Zip)]
    [InlineData("7z", CompressionFormat.SevenZip)]
    [InlineData("tar.gz", CompressionFormat.TarGz)]
    public async Task CompressProducesRequestedFormat(string format, CompressionFormat expected)
    {
        var source = Path.Combine(_directory, "input.txt");
        var output = Path.Combine(_directory, "output." + format);
        File.WriteAllText(source, "command integration");
        (await CompressCommand.Create().Parse([source, "-f", format, "-o", output]).InvokeAsync()).Should().Be(0);
        using var archive = await ArchiveFactory.OpenAsync(output);
        archive.Format.Should().Be(expected);
        using var content = archive.Vfs.FindNode("input.txt")!.OpenRead();
        new StreamReader(content).ReadToEnd().Should().Be("command integration");
    }

    [Fact]
    public async Task ExtractPassesPasswordAndRespectsOverwriteFlag()
    {
        var source = Path.Combine(_directory, "input.txt");
        var zip = Path.Combine(_directory, "protected.zip");
        var destination = Path.Combine(_directory, "out");
        File.WriteAllText(source, "archive content");
        (await CompressCommand.Create().Parse([source, "-o", zip, "-p", "test-only"]).InvokeAsync()).Should().Be(0);
        Directory.CreateDirectory(destination);
        var extracted = Path.Combine(destination, "input.txt");
        File.WriteAllText(extracted, "keep me");
        (await ExtractCommand.Create().Parse([zip, destination, "-p", "test-only"]).InvokeAsync()).Should().Be(0);
        File.ReadAllText(extracted).Should().Be("keep me");
        (await ExtractCommand.Create().Parse([zip, destination, "-p", "test-only", "--overwrite"]).InvokeAsync()).Should().Be(0);
        File.ReadAllText(extracted).Should().Be("archive content");
    }

    [Fact]
    public async Task ExtractWithoutOverwriteKeepsExistingFilesAndReportsSkipped()
    {
        var source = Path.Combine(_directory, "input.txt");
        var zip = Path.Combine(_directory, "archive.zip");
        var destination = Path.Combine(_directory, "out");
        File.WriteAllText(source, "new content");
        (await CompressCommand.Create().Parse([source, "-o", zip]).InvokeAsync()).Should().Be(0);
        Directory.CreateDirectory(destination);
        var extracted = Path.Combine(destination, "input.txt");
        File.WriteAllText(extracted, "keep me");

        var originalOut = Console.Out;
        using var captured = new StringWriter();
        Console.SetOut(captured);
        try
        {
            Output.SetNoColor(true);
            (await ExtractCommand.Create().Parse([zip, destination]).InvokeAsync()).Should().Be(0);
        }
        finally
        {
            Output.SetNoColor(false);
            Console.SetOut(originalOut);
        }

        File.ReadAllText(extracted).Should().Be("keep me");
        var output = System.Text.RegularExpressions.Regex.Replace(captured.ToString(), @"\s+", " ");
        output.Should().Contain("--overwrite").And.Contain("1 existing file(s) skipped");
    }

    [Fact]
    public async Task ExtractRejectsConflictingVerboseModes()
    {
        var exitCode = await ExtractCommand.Create()
            .Parse(["missing.zip", "--verbose", "--verbose-all"]).InvokeAsync();
        exitCode.Should().Be(1);
    }

    [Fact]
    public async Task ConvertUsesCompoundDestinationFormat()
    {
        var source = Path.Combine(_directory, "input.txt");
        var zip = Path.Combine(_directory, "input.zip");
        var output = Path.Combine(_directory, "output.tar.xz");
        File.WriteAllText(source, "convert me");
        (await CompressCommand.Create().Parse([source, "-o", zip]).InvokeAsync()).Should().Be(0);
        (await ConvertCommand.Create().Parse([zip, "-o", output]).InvokeAsync()).Should().Be(0);
        using var archive = await ArchiveFactory.OpenAsync(output);
        archive.Format.Should().Be(CompressionFormat.TarXz);
        using var content = archive.Vfs.FindNode("input.txt")!.OpenRead();
        new StreamReader(content).ReadToEnd().Should().Be("convert me");
    }

    [Fact]
    public async Task HashVerifyExitCodeReflectsResult()
    {
        var file = Path.Combine(_directory, "copy [1].txt");
        var sums = Path.Combine(_directory, "sums.sha256");
        File.WriteAllText(file, "abc");
        const string good = "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD";
        var bad = new string('0', 64);
        Task<int> Hash(params string[] args) => HashCommand.Create().Parse(args).InvokeAsync();

        (await Hash(file)).Should().Be(0);
        (await Hash(file, "--verify", good)).Should().Be(0);
        (await Hash(file, "--verify", bad)).Should().Be(1);
        (await Hash(file, "--verify", "ab12")).Should().Be(1);
        (await Hash(file + ".missing")).Should().Be(1);

        File.WriteAllText(sums, $"{good} *{file}\n");
        (await Hash("--verify", sums)).Should().Be(0);
        File.WriteAllText(sums, $"{good}  {file}\n{bad}  {file}\n");
        (await Hash("--verify", sums)).Should().Be(1);
        File.WriteAllText(sums, "");
        (await Hash("--verify", sums)).Should().Be(1);
    }

    [Theory]
    [InlineData("data.2024.001", "data.2024")]
    [InlineData("movie.part001.iso", "movie.iso")]
    public async Task JoinIntoDirectoryRestoresOriginalName(string part, string expected)
    {
        var source = Path.Combine(_directory, part);
        var output = Path.Combine(_directory, "joined");
        Directory.CreateDirectory(output);
        File.WriteAllText(source, "content");

        (await JoinCommand.Create().Parse([source, "-o", output]).InvokeAsync()).Should().Be(0);
        File.ReadAllText(Path.Combine(output, expected)).Should().Be("content");
        (await JoinCommand.Create().Parse([source, "-o", output]).InvokeAsync()).Should().Be(1);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
