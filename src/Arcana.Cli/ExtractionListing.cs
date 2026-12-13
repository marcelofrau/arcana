using Arcana.Core.Compression;
using Serilog;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Arcana.Cli;

internal sealed class ExtractionListing
{
    private static readonly ILogger Log = Serilog.Log.ForContext<ExtractionListing>();
    private readonly object _gate = new();
    private readonly Queue<string> _recent = new();
    private readonly bool _all;
    private readonly bool _interactive;

    public ExtractionListing(bool all)
    {
        _all = all;
        var capabilities = Output.Console.Profile.Capabilities;
        _interactive = capabilities.Interactive && capabilities.Ansi;
        Log.Debug("Extraction file listing enabled: all={All}, interactive={Interactive}", all, _interactive);
    }

    public void Report(ExtractedFile file)
    {
        if (file.Status == ExtractStatus.Skipped) return;
        var name = new string(file.RelativePath.Where(c => !char.IsControl(c)).ToArray());
        lock (_gate)
        {
            if (_all)
            {
                if (_interactive)
                    Output.Console.Write(new Text("  " + name + Environment.NewLine));
                else
                    System.Console.Out.WriteLine(name);
            }
            else
            {
                if (_recent.Count == 10) _recent.Dequeue();
                _recent.Enqueue(name);
            }
        }
    }

    public IRenderable Render(IRenderable progress)
    {
        if (_all || !_interactive) return progress;
        lock (_gate)
        {
            var visible = Math.Max(1, Output.Console.Profile.Height - 3);
            var rows = _recent.TakeLast(visible)
                .Select(name => (IRenderable)new Text("  " + name).Overflow(Overflow.Ellipsis))
                .Append(progress);
            return new Rows(rows);
        }
    }

    public void Complete()
    {
        if (_all || _interactive) return;
        lock (_gate)
            foreach (var name in _recent)
                System.Console.Out.WriteLine(name);
    }
}
