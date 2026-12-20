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
            var overwrite = r.GetValue(overwriteOpt);
            var fileCount = 0;
            var conflicts = new List<string>();
            var checkConflicts = !overwrite && Output.Console.Profile.Capabilities.Interactive
                && !Console.IsInputRedirected && !Console.IsOutputRedirected;
            foreach (var node in archive.Vfs.EnumerateNodes())
            {
                if (node.Type != NodeType.File) continue;
                fileCount++;
                if (!checkConflicts || node.FullPath.Length == 0) continue;
                try
                {
                    var target = ArchiveExtractor.GetDestinationPath(output, node.FullPath);
                    if (File.Exists(target)) conflicts.Add(target);
                }
                catch (Exception ex)
                {
                    Log.Debug(ex, "Skipping conflict pre-scan for {Path}", node.FullPath);
                    conflicts.Clear();
                    checkConflicts = false;
                }
            }

            Func<string, Task<ConflictDecision>>? resolveConflict = null;
            if (conflicts.Count > 0)
            {
                var action = PromptConflictDecision(conflicts, output);
                Log.Information("Extraction conflict decision: {Action} for {Count} existing file(s)", action, conflicts.Count);
                switch (action)
                {
                    case ConflictAction.Cancel:
                        Output.Warning("Extraction cancelled.");
                        return 130;
                    case ConflictAction.Replace:
                        overwrite = true;
                        break;
                    case ConflictAction.Rename:
                        resolveConflict = _ => Task.FromResult(new ConflictDecision(ConflictAction.Rename, true));
                        break;
                }
            }

            await Output.StartProgressAsync($"Extracting [cyan]{Markup.Escape(Path.GetFileName(path))}[/] [dim](progress by file)[/]",
                async ctx =>
                {
                    var task = ctx.AddTask(Output.FileProgressDescription(0, fileCount, null), maxValue: 100);
                    var progress = Output.FileProgress(task, fileCount, perFileBytes: fileCount == 1);
                    try
                    {
                        result = listing is null
                            ? await ArchiveExtractor.ExtractAsync([archive.Vfs.Root], output, overwrite, progress, ct, resolveConflict: resolveConflict)
                            : await ArchiveExtractor.ExtractAsync([archive.Vfs.Root], output, listing.Report, overwrite, progress, ct, resolveConflict: resolveConflict);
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

            var written = result!.Extracted + result.Overwritten;
            Log.Information("Extract complete: {Extracted} extracted, {Skipped} skipped", written, result.Skipped);
            if (written == 0 && result.Skipped > 0)
                Output.Warning($"Extracted 0 files to [cyan]{Markup.Escape(output)}[/]: {result.Skipped} existing file(s) skipped. Use --overwrite to replace them.");
            else
                Output.Success($"Extracted [cyan]{written}[/] files to [cyan]{Markup.Escape(output)}[/]; skipped {result.Skipped}");
            return 0;
        });

        return command;
    }

    private static ConflictAction PromptConflictDecision(IReadOnlyList<string> conflicts, string destination)
    {
        var sample = string.Join(", ", conflicts.Take(3).Select(p => Path.GetRelativePath(destination, p)));
        if (conflicts.Count > 3) sample += $", +{conflicts.Count - 3} more";
        var choice = Output.Console.Prompt(
            new SelectionPrompt<string>()
                .Title($"[yellow]{conflicts.Count} existing file(s) in destination:[/] {Markup.Escape(sample)}\nWhat should happen?")
                .AddChoices(
                    "Skip existing files",
                    "Overwrite existing files",
                    "Keep both (rename extracted files)",
                    "Cancel extraction"));
        return choice switch
        {
            "Overwrite existing files" => ConflictAction.Replace,
            "Keep both (rename extracted files)" => ConflictAction.Rename,
            "Skip existing files" => ConflictAction.Skip,
            _ => ConflictAction.Cancel,
        };
    }

}
