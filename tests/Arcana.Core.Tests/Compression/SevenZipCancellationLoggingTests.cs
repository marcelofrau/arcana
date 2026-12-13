using Arcana.Core.Compression;
using Arcana.Core.Compression.Formats;
using Arcana.Core.Filesystem;
using FluentAssertions;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Arcana.Core.Tests.Compression;

[CollectionDefinition("Serilog global logger", DisableParallelization = true)]
public class SerilogGlobalLoggerCollection;

[Collection("Serilog global logger")]
public class SevenZipCancellationLoggingTests
{
    [Fact]
    public async Task CancelledSaveIsNotLoggedAsAnError()
    {
        var previousLogger = Log.Logger;
        var sink = new RecordingSink();
        using var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        Log.Logger = logger;
        try
        {
            var engine = new SevenZipEngine();
            var vfs = new VirtualFileSystem();
            vfs.AddFile("input.txt", new MemoryStream([1]));
            using var archive = new Archive { Format = CompressionFormat.SevenZip, FormatEngine = engine, Vfs = vfs };
            using var output = new MemoryStream();
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Func<Task> save = () => engine.SaveAsync(archive, output,
                new CompressionOptions { Format = CompressionFormat.SevenZip }, ct: cts.Token);

            await save.Should().ThrowAsync<OperationCanceledException>();
            sink.Events.Should().Contain(e => e.Level == LogEventLevel.Information && e.RenderMessage() == "7z save cancelled");
            sink.Events.Should().NotContain(e => e.Level >= LogEventLevel.Error);
        }
        finally
        {
            Log.Logger = previousLogger;
        }
    }

    private sealed class RecordingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];
        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
