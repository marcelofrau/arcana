using FluentAssertions;

namespace Arcana.App.Tests;

public class FormatAssemblyManifestTests
{
    [Fact]
    public void ManifestIncludesFallbackFormats()
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("Arcana.FormatAssemblies");
        stream.Should().NotBeNull();
        using var reader = new StreamReader(stream!);
        reader.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries).Should().Contain("FileFormat.Ar");
    }
}
