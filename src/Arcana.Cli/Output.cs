using Spectre.Console;
using Spectre.Console.Rendering;
using Arcana.Core.Compression;
using System.Diagnostics;
using Serilog;

namespace Arcana.Cli;

public static class Output
{
    private static readonly ILogger Log = Serilog.Log.ForContext(typeof(Output));
    private static IAnsiConsole? _console;
    private static bool _noColor;

    public static IAnsiConsole Console => _console ??= CreateConsole();

    public static void SetNoColor(bool value)
    {
        _noColor = value;
        _console = null;
    }

    private static IAnsiConsole CreateConsole()
    {
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            ColorSystem = _noColor ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect,
            Ansi = AnsiSupport.Detect,
        });
        // Redirected output is read by scripts: never wrap a path or hash at 80 columns.
        if (System.Console.IsOutputRedirected) console.Profile.Width = 4096;
        return console;
    }

    private static Progress Progress
    {
        get
        {
            var wide = Console.Profile.Width >= 65;
            var columns = new List<ProgressColumn>
            {
                new SpinnerColumn(Spinner.Known.Dots),
                new ProgressBarColumn { Width = wide ? 18 : 10 },
                new PercentageColumn(),
            };
            if (wide) columns.Add(new ElapsedTimeColumn());
            columns.Add(new FixedDescriptionColumn());
            return Console.Progress().Columns(columns.ToArray());
        }
    }
    private static Status Status => Console.Status().Spinner(Spinner.Known.Dots);

    public static void MarkupLine(string markup) => Console.MarkupLine(markup);
    public static void Markup(string markup) => Console.Markup(markup);

    public static void Info(string message) => Console.MarkupLine($"[blue]ℹ[/] {message}");
    public static void Success(string message) => Console.MarkupLine($"[green]✔[/] {message}");
    public static void Warning(string message) => Console.MarkupLine($"[yellow]⚠[/] {message}");
    public static void Error(string message) => Console.MarkupLine($"[red]✘[/] {Spectre.Console.Markup.Escape(message)}");

    public static void Write(IRenderable renderable) => Console.Write(renderable);

    public static void StartProgress(string title, Action<ProgressContext> action)
        => Progress.Start(ctx =>
        {
            ctx.Refresh();
            action(ctx);
        });

    public static async Task StartProgressAsync(string title, Func<ProgressContext, Task> action,
        Func<IRenderable, IRenderable>? renderHook = null)
    {
        Log.Debug("Starting CLI progress display");
        Console.MarkupLine(title);
        var display = Progress.ExcludeVerticalPadding();
        if (renderHook != null)
            display.UseRenderHook((renderable, _) => renderHook(renderable));
        await display.StartAsync(async ctx =>
        {
            ctx.Refresh();
            await action(ctx);
        });
    }

    public static string FileProgressDescription(int completed, int total, string? file)
    {
        var width = Math.Max(1, total.ToString().Length);
        var prefix = $"{Math.Clamp(completed, 0, total).ToString().PadLeft(width)}/{total} files";
        return ProgressDescription(prefix, file);
    }

    public static IProgress<ProgressReport> FileProgress(ProgressTask task, int total, bool perFileBytes = false)
    {
        var lastValue = 0d;
        var lastDone = 0;
        var gate = new object();
        var clock = Stopwatch.StartNew();
        long lastUpdate = -100;
        return new InlineProgress(report =>
        {
            if (report.TotalFiles <= 0) return;
            lock (gate)
            {
                var done = Math.Clamp(report.FilesProcessed, 0, total);
                if (done < lastDone) return;
                lastDone = done;
                var now = clock.ElapsedMilliseconds;
                if (now - lastUpdate < 100 && done < total) return;
                lastUpdate = now;
                var fraction = perFileBytes && report.TotalBytes > 0
                    ? Math.Clamp((double)report.BytesProcessed / report.TotalBytes, 0, 1)
                    : 0;
                var value = total > 0 ? Math.Min(99.9, (done + fraction) * 100 / total) : 0;
                lastValue = Math.Max(lastValue, value);
                task.Value = lastValue;
                task.Description = FileProgressDescription(done, total, report.CurrentFile);
            }
        });
    }

    public static IProgress<ProgressReport> ByteProgress(ProgressTask task, int totalParts)
    {
        var clock = Stopwatch.StartNew();
        long lastUpdate = -100;
        return new InlineProgress(report =>
        {
            var now = clock.ElapsedMilliseconds;
            if (now - lastUpdate < 100 && report.BytesProcessed < report.TotalBytes) return;
            lastUpdate = now;
            var part = Math.Min(report.FilesProcessed + 1, totalParts);
            task.Value = report.TotalBytes > 0 ? Math.Min(99.9, report.Percentage) : 0;
            var prefix = $"part {part}/{totalParts} · {FormatBytes(report.BytesProcessed)}/{FormatBytes(report.TotalBytes)}";
            task.Description = ProgressDescription(prefix, report.CurrentFile);
        });
    }

    private static string ProgressDescription(string prefix, string? file)
    {
        var name = string.IsNullOrEmpty(file) ? "Preparing..." : new string(file.Where(c => !char.IsControl(c)).ToArray());
        var columnWidth = DescriptionWidth(Console.Profile.Width);
        var available = Math.Max(4, columnWidth - new Segment(prefix).CellCount() - 1);
        var segment = new Segment(name);
        if (segment.CellCount() > available)
            name = (Segment.Truncate(segment, available - 1)?.Text ?? "") + "…";
        return $"[dim]{Spectre.Console.Markup.Escape(prefix)}[/] [cyan]{Spectre.Console.Markup.Escape(name)}[/]";
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => FormattableString.Invariant($"{bytes / 1024d:F1} KiB"),
        < 1024L * 1024 * 1024 => FormattableString.Invariant($"{bytes / (1024d * 1024):F1} MiB"),
        _ => FormattableString.Invariant($"{bytes / (1024d * 1024 * 1024):F2} GiB"),
    };

    private sealed class InlineProgress(Action<ProgressReport> report) : IProgress<ProgressReport>
    {
        public void Report(ProgressReport value) => report(value);
    }

    private sealed class FixedDescriptionColumn : ProgressColumn
    {
        public override int? GetColumnWidth(RenderOptions options) =>
            DescriptionWidth(options.ConsoleSize.Width);

        public override IRenderable Render(RenderOptions options, ProgressTask task, TimeSpan deltaTime) =>
            new Spectre.Console.Markup(task.Description).Overflow(Overflow.Ellipsis).Justify(Justify.Left);
    }

    private static int DescriptionWidth(int width) => Math.Clamp(width - (width >= 65 ? 44 : 26), 4, 36);

    public static void StartStatus(string message, Action<StatusContext> action)
        => Status.Start(message, action);

    public static async Task StartStatusAsync(string message, Func<StatusContext, Task> action)
        => await Status.StartAsync(message, action);

    public static async Task<T> StartStatusAsync<T>(string message, Func<StatusContext, Task<T>> action)
        => await Status.StartAsync(message, action);
}
