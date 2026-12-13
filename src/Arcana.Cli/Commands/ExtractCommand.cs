using System.CommandLine;
using System.CommandLine.Parsing;
using Arcana.Core.Compression;
using Arcana.Core.Compression.Formats;
using Arcana.Core.Filesystem;
using Serilog;
using Spectre.Console;

namespace Arcana.Cli.Commands;

public static class ExtractCommand
{
    private static readonly ILogger Log = Serilog.Log.ForContext(typeof(ExtractCommand));

    public static Command Create()
    {
        var command = new Command("extract", "Extract files from an archive");

        var archiveArg = new Argument<string>("archive") { Description = "Path to archive" };
        var outputArg = new Argument<string>("output-directory") { Description = "Extraction target directory", DefaultValueFactory = _ => "." };
        var passwordOpt = new Option<string>("--password", "-p") { Description = "Decryption password" };
        var overwriteOpt = new Option<bool>("--overwrite") { Description = "Overwrite existing files" };
        var verboseOpt = new Option<bool>("--verbose", "-v") { Description = "Show the last 10 extracted files" };
        var verboseAllOpt = new Option<bool>("--verbose-all") { Description = "Show every extracted file" };

        command.Add(archiveArg);
        command.Add(outputArg);
        command.Add(passwordOpt);
        command.Add(overwriteOpt);
        command.Add(verboseOpt);
        command.Add(verboseAllOpt);

        command.SetAction(async (ParseResult r, CancellationToken ct) =>
        {
            var path = r.GetValue(archiveArg)!;
            var output = r.GetValue(outputArg) ?? ".";
            var verbose = r.GetValue(verboseOpt);
            var verboseAll = r.GetValue(verboseAllOpt);
            if (verbose && verboseAll)
            {
                Output.Error("Choose either --verbose or --verbose-all, not both.");
                return 1;
            }
            var listing = verbose || verboseAll ? new ExtractionListing(verboseAll) : null;
            Log.Information("Extract start: {ArchivePath} -> {OutputDir}", path, output);
            using var archive = await Output.StartStatusAsync($"Opening [cyan]{Markup.Escape(Path.GetFileName(path))}[/]",
                _ => ArchiveFactory.OpenAsync(path, r.GetValue(passwordOpt), ct: ct));
            ExtractResult? result = null;
            var fileCount = archive.Vfs.EnumerateNodes().Count(n => n.Type == NodeType.File);

            await Output.StartProgressAsync($"Extracting [cyan]{Markup.Escape(Path.GetFileName(path))}[/] [dim](progress by file)[/]",
                async ctx =>
                {
                    var task = ctx.AddTask(Output.FileProgressDescription(0, fileCount, null), maxValue: 100);
                    var progress = Output.FileProgress(task, fileCount, perFileBytes: fileCount == 1);
                    try
                    {
                        result = listing is null
                            ? await ArchiveExtractor.ExtractAsync([archive.Vfs.Root], output, r.GetValue(overwriteOpt), progress, ct)
                            : await ArchiveExtractor.ExtractAsync([archive.Vfs.Root], output, listing.Report, r.GetValue(overwriteOpt), progress, ct);
                        task.Description = Output.FileProgressDescription(fileCount, fileCount, "Complete");
                        task.Value = 100;
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex, "Extraction failed: {Message}", ex.Message);
                        throw;
                    }
                    finally
                    {
                        listing?.Complete();
                    }
                }, listing is null ? null : listing.Render);

            Log.Information("Extract complete: {Extracted} extracted, {Skipped} skipped", result!.Extracted + result.Overwritten, result.Skipped);
            Output.Success($"Extracted [cyan]{result.Extracted + result.Overwritten}[/] files to [cyan]{Markup.Escape(output)}[/]; skipped {result.Skipped}");
            return 0;
        });

        return command;
    }

}
