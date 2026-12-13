using Arcana.App.Services;
using FluentAssertions;

namespace Arcana.App.Tests.Integration;

public sealed class FileAssociationServiceTests
{
    [Fact]
    public void IsSupported_ShouldMatchCurrentPlatform()
    {
        new FileAssociationService().IsSupported.Should().Be(OperatingSystem.IsWindows());
    }

    [Fact]
    public void Register_ShouldRejectUnsupportedPlatform()
    {
        if (OperatingSystem.IsWindows())
            return;

        var act = () => new FileAssociationService().Register();
        act.Should().Throw<PlatformNotSupportedException>();
    }

    [Fact]
    public void Unregister_ShouldRejectUnsupportedPlatform()
    {
        if (OperatingSystem.IsWindows())
            return;

        var act = () => new FileAssociationService().Unregister();
        act.Should().Throw<PlatformNotSupportedException>();
    }
}
