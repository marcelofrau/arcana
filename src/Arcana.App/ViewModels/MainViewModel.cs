using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Arcana.App.Icons;
using Arcana.App.Localization;
using static Arcana.App.Localization.LocalizationManager;
using Arcana.App.Services;
using Arcana.App.Themes;
using Arcana.App.Views.Dialogs;
using Arcana.Core.Compression;
using Arcana.Core.Cryptography;
using Arcana.Core.Filesystem;
using Arcana.Core.Logging;
using Arcana.Core.Tools;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace Arcana.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private static readonly ILogger Log = Serilog.Log.ForContext<MainViewModel>();

    private readonly ArchiveService _archiveService;
    private readonly DialogService _dialogs;
    private readonly IconThemeService _themes;
    private readonly ColorThemeService _colorThemes;
    private readonly SettingsService _settingsService;
    private readonly FavoritesService _favorites;
    private readonly RecentArchivesService _recent;
    private readonly DefaultIconProvider _defaultIcons;

    private AppSettings _settings;

    public ArchiveViewModel Archive { get; }
    public PreviewViewModel Preview { get; }
    public ObservableCollection<ToolBarButton> Toolbar { get; } = [];
    public ObservableCollection<ThemeMenuItem> ThemeMenuItems { get; } = [];
    public ObservableCollection<ThemeMenuItem> ColorThemeMenuItems { get; } = [];
    public IReadOnlyList<FavoriteItem> Favorites => _favorites.Items;
    public IReadOnlyList<RecentItem> RecentItems => _recent.Items;

    [ObservableProperty]
    private string _statusText = "Ready";

    [ObservableProperty]
    private string _archiveName = "";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _busyText = "";

    [ObservableProperty]
    private bool _menuBarVisible = true;

    [ObservableProperty]
    private bool _toolbarVisible = true;

    [ObservableProperty]
    private bool _fileListVisible = true;

    [ObservableProperty]
    private bool _commentsVisible = true;

    /// <summary>Width of the folder-tree column. Collapses to 0 when the file list
    /// toggle is off so the file table expands to fill the window.</summary>
    [ObservableProperty]
    private Avalonia.Controls.GridLength _fileListPaneWidth = new(240);

    /// <summary>Width of the preview column. Collapses to 0 when the preview toggle
    /// is off so the file table expands to fill the window.</summary>
    [ObservableProperty]
    private Avalonia.Controls.GridLength _previewPaneWidth = new(320);

    private string? _currentPath;
    private string? _currentPassword;
    private readonly List<string> _externalDirectories = [];
    private CancellationTokenSource? _openingCts;

    public IconThemeService IconThemes => _themes;
    public ColorThemeService ColorThemes => _colorThemes;

    public MainViewModel(ArchiveService archiveService, PreviewService previewService,
                         DialogService dialogs, IconThemeService themes,
                         DefaultIconProvider defaultIcons,
                         SettingsService settingsService, FavoritesService favoritesService,
                         RecentArchivesService recentService,
                         ColorThemeService colorThemes)
    {
        _archiveService = archiveService;
        _dialogs = dialogs;
        _themes = themes;
        _settingsService = settingsService;
        _favorites = favoritesService;
        _recent = recentService;
        _defaultIcons = defaultIcons;
        _colorThemes = colorThemes;
        _settings = _settingsService.Load();
        Archive = new ArchiveViewModel();
        Preview = new PreviewViewModel(previewService);
        IconRuntime.Current = themes.Current;

        Archive.SelectionChanged += (_, item) =>
        {
            Preview.Show(item);
            RefreshSelectionCommands();
        };
        Archive.ContentsChanged += (_, _) => UpdateStatus();

        themes.Changed += (_, _) =>
        {
            IconRuntime.Current = themes.Current;
            RefreshToolbarIcons();
            Archive.RefreshCurrent();
            RefreshThemes();
        };

        _colorThemes.Changed += (_, _) =>
        {
            _defaultIcons.UpdateGlyphColor(_colorThemes.Current.TextPrimary);
            RefreshColorThemes();
        };
        _defaultIcons.UpdateGlyphColor(_colorThemes.Current.TextPrimary);

        _favorites.RebindCommands(_ => OpenFavoriteCommand);
        _recent.RebindCommands(_ => OpenRecentCommand);
        _recent.Changed += (_, _) =>
        {
            RebindRecentCommands();
            OnPropertyChanged(nameof(RecentItems));
        };

        MenuBarVisible = _settings.ShowMenuBar;
        ToolbarVisible = _settings.ShowToolbar;
        FileListVisible = _settings.ShowFileList;
        CommentsVisible = _settings.ShowComments;
        FileListPaneWidth = new GridLength(FileListVisible ? 240 : 0);
        PreviewPaneWidth = new GridLength(CommentsVisible ? 320 : 0);

        BuildToolbar();
        RefreshThemes();
        RefreshColorThemes();
        Log.Debug("MainViewModel initialized (icon theme {IconTheme}, color theme {ColorTheme})",
            themes.Current.Name, _colorThemes.Current.Id);
    }

    // ---- Toolbar / theme helpers ----

    private void BuildToolbar()
    {
        Toolbar.Clear();
        AddToolButton(IconKey.Open, T("toolbar.open"), T("toolbar.openTooltip"), OpenArchiveCommand);
        AddToolButton(IconKey.Add, T("toolbar.new"), T("toolbar.newTooltip"), NewArchiveCommand);
        AddToolButton(IconKey.Extract, T("toolbar.extract"), T("toolbar.extractTooltip"), ExtractCommand);
        AddToolButton(IconKey.Test, T("toolbar.test"), T("toolbar.testTooltip"), TestCommand);
        AddToolButton(IconKey.Delete, T("toolbar.delete"), T("toolbar.deleteTooltip"), DeleteCommand);
        AddToolButton(IconKey.Find, T("toolbar.find"), T("toolbar.findTooltip"), FindCommand);
        AddToolButton(IconKey.Info, T("toolbar.info"), T("toolbar.infoTooltip"), InfoCommand);
        RefreshToolbarIcons();
    }

    private void AddToolButton(IconKey key, string label, string toolTip, System.Windows.Input.ICommand command)
    {
        var button = new ToolBarButton { Icon = key, Label = label, ToolTip = toolTip, Command = command };
        Toolbar.Add(button);
    }

    private void RefreshToolbarIcons()
    {
        var size = _themes.Current.ToolbarSize;
        foreach (var button in Toolbar)
        {
            button.Image = _themes.Current.GetIcon(button.Icon);
            button.Size = size;
        }
    }

    private void RefreshThemes()
    {
        ThemeMenuItems.Clear();
        foreach (var name in _themes.BuiltInThemes)
        {
            AddThemeItem(name);
        }
        foreach (var theme in _themes.InstalledThemes)
        {
            var title = theme.Title;
            ThemeMenuItems.Add(new ThemeMenuItem
            {
                Name = title,
                ApplyCommand = new RelayCommand(() => ApplyTheme(title)),
                IsCurrent = _themes.Current.Name == title,
            });
        }
    }

    private void AddThemeItem(string name)
    {
        ThemeMenuItems.Add(new ThemeMenuItem
        {
            Name = name,
            ApplyCommand = new RelayCommand(() => ApplyTheme(name)),
            IsCurrent = _themes.Current.Name == name,
        });
    }

    private void RefreshColorThemes()
    {
        ColorThemeMenuItems.Clear();
        foreach (var theme in _colorThemes.Themes)
        {
            ColorThemeMenuItems.Add(new ThemeMenuItem
            {
                Name = theme.Id,
                Label = theme.DisplayName,
                ApplyCommand = new RelayCommand(() => ApplyColorTheme(theme.Id)),
                IsCurrent = _colorThemes.Current.Id == theme.Id,
            });
        }
    }

    // ---- Commands ----

    [RelayCommand]
    private async Task OpenArchive()
    {
        var path = await _dialogs.PickArchiveAsync();
        if (path == null)
            return;
        await OpenPathAsync(path);
    }

    [RelayCommand]
    private async Task OpenSelected()
    {
        if (Archive.SelectedItem is not { } item) return;
        if (item.IsDirectory)
        {
            Archive.NavigateTo(item.Node);
            return;
        }
        var directory = Path.Combine(Path.GetTempPath(), "ArcanaOpen", Guid.NewGuid().ToString("N"));
        _externalDirectories.Add(directory);
        if (!await RunProgressAsync(T("msg.busy.extracting"), false, item.Node.OriginalSize,
            async (progress, ct) => { await ArchiveExtractor.ExtractAsync([item.Node], directory, progress: progress, ct: ct); })) return;
        try
        {
            var path = ArchiveExtractor.GetDestinationPath(directory, item.Node.FullPath);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            Log.Information("Opened extracted file with its associated application: {Path}", path);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not open associated application");
            await _dialogs.ShowInfoAsync(T("msg.error"), ex.Message);
        }
    }

    public void ReleaseResources()
    {
        Preview.Clear();
        Archive.Close();
        _archiveService.Close();
        foreach (var directory in _externalDirectories)
        {
            try { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
            catch (Exception ex) { Log.Warning(ex, "Could not clean external-open temporary {Path}", directory); }
        }
        _externalDirectories.Clear();
        Log.Debug("Released archive and preview resources");
    }

    [RelayCommand]
    private Task NewArchive() => CreateFromPathsAsync([]);

    public async Task CreateFromPathsAsync(IReadOnlyList<string> initialFiles)
    {
        if (!await ConfirmCloseAsync()) return;
        var choice = await _dialogs.ShowCreateWizardAsync(initialFiles: initialFiles);
        if (choice == null)
            return;

        var format = ParseFormat(choice.Format);
        if (!await RunProgressAsync(T("msg.busy.creating"), true, choice.Files.Sum(f => File.Exists(f) ? new FileInfo(f).Length : 0),
            async (progress, ct) =>
            {
                var engine = ArchiveFactory.GetFormat(format);
                var archive = new Archive
                {
                    Format = format,
                    FormatEngine = engine,
                    Entries = Array.Empty<ArchiveEntry>(),
                    Vfs = new VirtualFileSystem(),
                };
                foreach (var file in choice.Files)
                {
                    archive.Vfs.AddPath(file, ct: ct);
                }

                var options = BuildOptions(format, choice.Level);
                if (!string.IsNullOrEmpty(choice.Password))
                    options.Encryption = new EncryptionOptions { Password = choice.Password };
                try
                {
                    await _archiveService.SaveAsync(archive, choice.Path, options, progress, ct);
                }
                finally
                {
                    archive.Dispose();
                }
            })) return;

        await OpenPathAsync(choice.Path, choice.Password, checkUnsaved: false);
    }

    public async Task OpenPathAsync(string path, string? password = null, bool checkUnsaved = true)
    {
        if (checkUnsaved && !await ConfirmCloseAsync()) return;
        if (path == _currentPath) password ??= _currentPassword;
        Log.Information("Opening archive {Path}", path);
        if (!await RunOpeningAsync(T("msg.busy.opening", Path.GetFileName(path)), async (progress, ct) =>
        {
            Archive archive;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    archive = await _archiveService.OpenAsync(path, ct, password, progress);
                    break;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (ex is SharpCompress.Common.CryptographicException
                    or System.Security.Cryptography.CryptographicException)
                {
                    Log.Information("Password required or rejected for {Path}", path);
                    password = await Dispatcher.UIThread.InvokeAsync(() => _dialogs.ShowPasswordAsync(T("dialog.password.title")));
                    if (string.IsNullOrEmpty(password)) throw new OperationCanceledException("Archive opening cancelled.");
                }
            }
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Archive.LoadArchive(archive, Path.GetFileName(path));
                _currentPath = path;
                _currentPassword = password;
                ArchiveName = Path.GetFileName(path);
                RefreshSelectionCommands();
            });
        })) return;
        _recent.Add(path);
    }

    /// <summary>
    /// Runs archive opening with the non-modal overlay (keeps app responsive).
    /// Returns true on success, false on cancel/error.
    /// </summary>
    private async Task<bool> RunOpeningAsync(string busyText, Func<IProgress<ProgressReport>, CancellationToken, Task> work)
    {
        _openingCts = new CancellationTokenSource();
        var cts = _openingCts;
        IsBusy = true;
        BusyText = busyText;
        StatusText = busyText;
        
        try
        {
            Log.Debug("Opening archive: {BusyText}", busyText);
            await Task.Run(() => work(new Progress<ProgressReport>(r => Dispatcher.UIThread.Post(() => UpdateOpeningProgress(r, busyText))), cts.Token), cts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            Log.Information("Archive opening cancelled");
            return false;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Archive opening failed: {BusyText}", busyText);
            await _dialogs.ShowInfoAsync(T("msg.error"), ex.Message);
            StatusText = T("msg.error");
            return false;
        }
        finally
        {
            if (_openingCts == cts) _openingCts = null;
            IsBusy = false;
            BusyText = "";
            UpdateStatus();
        }
    }

    /// <summary>
    /// Cancels any ongoing archive opening operation.
    /// </summary>
    public void CancelCurrentOperation()
    {
        _openingCts?.Cancel();
        _openingCts = null;
    }

    private void UpdateOpeningProgress(ProgressReport r, string busyText)
    {
        if (r.TotalFiles > 0)
        {
            var done = Math.Clamp(r.FilesProcessed, 0, r.TotalFiles);
            BusyText = $"{busyText} - {done}/{r.TotalFiles}";
        }
        else
        {
            BusyText = $"{busyText} - {r.FilesProcessed} entries read";
        }
    }

    [RelayCommand(CanExecute = nameof(CanExtract))]
    private async Task Extract()
    {
        var nodes = Archive.SelectedNodes;
        if (nodes.Count == 0)
            nodes = Archive.CurrentNode != null ? new[] { Archive.CurrentNode } : Array.Empty<ArchiveNode>();
        if (nodes.Count == 0)
            return;

        var folderName = Path.GetFileNameWithoutExtension(_currentPath ?? "archive");
        var archiveDir = _currentPath != null ? Path.GetDirectoryName(_currentPath) : null;
        var choice = await _dialogs.ShowExtractWizardAsync(defaultDestination: archiveDir, archiveFolderName: folderName);
        if (choice == null)
            return;

        var targetDir = string.IsNullOrWhiteSpace(choice.SubfolderName)
            ? choice.DestinationDir
            : Path.Combine(choice.DestinationDir, choice.SubfolderName);
        var archive = Archive.Archive;
        if (archive == null)
            return;

        if (choice.SmartSubfolder && !string.IsNullOrWhiteSpace(choice.SubfolderName))
        {
            var topFolders = archive.Vfs.Root.Children
                .Where(c => c.Type == NodeType.Directory)
                .ToList();
            if (topFolders.Count == 1 && NamesSimilar(topFolders[0].Name, choice.SubfolderName))
            {
                Log.Information("Smart subfolder: single root folder {Name} matches subfolder; extracting to {Dir}",
                    topFolders[0].Name, choice.DestinationDir);
                targetDir = choice.DestinationDir;
            }
        }

        var extractedFiles = new List<ExtractedFile>();
        var extractOptions = BuildOptions(archive.Format);
        if (!await RunProgressAsync(T("msg.busy.extracting"), false, nodes.Sum(n => n.OriginalSize),
            async (progress, ct) =>
            {
                var r = await ArchiveExtractor.ExtractAsync(nodes, targetDir, choice.Overwrite, progress, ct, choice.PreserveStructure,
                    async path => await Dispatcher.UIThread.InvokeAsync(() => _dialogs.ResolveConflictAsync(path)),
                    extractOptions.EnableParallel ? extractOptions.ThreadCount : null);
                extractedFiles.AddRange(r.Files);
            })) return;

        Log.Information("Extracted {Count} node(s) to {Target}", nodes.Count, targetDir);
        var extracted = extractedFiles.Count(f => f.Status == ExtractStatus.Extracted);
        var skipped = extractedFiles.Count(f => f.Status == ExtractStatus.Skipped);
        var overwritten = extractedFiles.Count(f => f.Status == ExtractStatus.Overwritten);
        var summary = T("msg.extractSummary", extracted, skipped, overwritten);
        await _dialogs.ShowExtractCompleteAsync(T("msg.extractComplete"), summary, targetDir, extractedFiles);

        if (choice.DeleteAfterExtract && _currentPath != null)
        {
            // Windows refuses to delete a file the process still has open, and the open
            // archive keeps every volume handle alive. Close it first, then delete.
            var archivePath = _currentPath;
            CloseCurrentArchive();
            await DeleteArchiveFilesAsync(archivePath);
        }
    }

    /// <summary>
    /// Drops the open archive so its file handles are released and the tree no longer points
    /// at it. Used when the archive's own files are about to be deleted.
    /// </summary>
    private void CloseCurrentArchive()
    {
        Log.Information("Closing archive {Path} to release its files", _currentPath);
        Preview.Clear();
        Archive.Close();
        _archiveService.Close();
        _currentPath = null;
        _currentPassword = null;
        ArchiveName = "";
        RefreshSelectionCommands();
        UpdateStatus();
    }

    private async Task DeleteArchiveFilesAsync(string archivePath)
    {
        var failed = new List<string>();
        try
        {
            var filesToDelete = FindMultiVolumeParts(archivePath).Where(File.Exists).ToList();
            if (filesToDelete.Count == 0)
                return;

            var confirm = await _dialogs.ConfirmDeleteArchiveFilesAsync(filesToDelete);
            if (!confirm)
            {
                Log.Information("User cancelled archive file deletion");
                return;
            }

            // One locked volume must not abort the rest: delete what can be deleted and
            // report the leftovers instead of failing silently.
            foreach (var file in filesToDelete)
            {
                try
                {
                    File.Delete(file);
                    Log.Information("Deleted archive part: {Path}", file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed.Add(file);
                    Log.Warning(ex, "Could not delete archive part: {Path}", file);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not delete archive file(s) after extraction: {Path}", archivePath);
            failed.Add(archivePath);
        }

        if (failed.Count > 0)
            await _dialogs.ShowInfoAsync(T("msg.error"), T("msg.deleteArchiveFailed", failed.Count));
    }

    private static IEnumerable<string> FindMultiVolumeParts(string archivePath)
    {
        var dir = Path.GetDirectoryName(archivePath) ?? "";
        var fileName = Path.GetFileName(archivePath);
        var ext = Path.GetExtension(fileName);
        var baseName = Path.GetFileNameWithoutExtension(fileName);

        yield return archivePath;

        if (baseName.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
            || baseName.EndsWith(".part1", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(baseName, @"\.part\d+$", RegexOptions.IgnoreCase))
        {
            var prefix = Regex.Replace(baseName, @"\.part\d+$", "", RegexOptions.IgnoreCase);
            var pattern = prefix + ".part*" + ext;
            foreach (var part in Directory.EnumerateFiles(dir, pattern))
            {
                if (!string.Equals(part, archivePath, StringComparison.OrdinalIgnoreCase))
                    yield return part;
            }
        }
        else if (baseName.EndsWith(".001", StringComparison.OrdinalIgnoreCase))
        {
            var prefix = baseName[..^4];
            var pattern = prefix + ".*" + ext;
            foreach (var part in Directory.EnumerateFiles(dir, pattern))
            {
                if (!string.Equals(part, archivePath, StringComparison.OrdinalIgnoreCase))
                    yield return part;
            }
        }
        else
        {
            var pattern = baseName + ".part*" + ext;
            foreach (var part in Directory.EnumerateFiles(dir, pattern))
                yield return part;

            pattern = baseName + ".*" + ext;
            foreach (var part in Directory.EnumerateFiles(dir, pattern))
            {
                if (!string.Equals(part, archivePath, StringComparison.OrdinalIgnoreCase) && part.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    yield return part;
            }
        }
    }

    /// <summary>
    /// True when two folder names are equal or close enough to be considered the
    /// same extracted root (used by the smart subfolder option). Short names must
    /// match exactly; longer ones allow a small number of edits.
    /// </summary>
    private static bool NamesSimilar(string a, string b)
    {
        a = a.Trim();
        b = b.Trim();
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
            return true;
        if (a.Length < 4 || b.Length < 4)
            return false;
        int maxDist = Math.Max(1, (int)(Math.Min(a.Length, b.Length) * 0.25));
        return LevenshteinDistance(a, b) <= maxDist;
    }

    private static int LevenshteinDistance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
            prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }
        return prev[b.Length];
    }

    private bool CanExtract() => Archive.HasArchive;

    [RelayCommand(CanExecute = nameof(CanExtract))]
    private async Task ExtractToCurrent()
    {
        var nodes = Archive.SelectedNodes;
        if (nodes.Count == 0)
            nodes = Archive.CurrentNode != null ? new[] { Archive.CurrentNode } : Array.Empty<ArchiveNode>();
        if (nodes.Count == 0 || _currentPath == null)
            return;

        var dest = Path.GetDirectoryName(_currentPath) ?? Environment.CurrentDirectory;
        var folderName = Path.GetFileNameWithoutExtension(_currentPath);
        var targetDir = Path.Combine(dest, string.IsNullOrEmpty(folderName) ? "extracted" : folderName);
        var archive = Archive.Archive;
        if (archive == null)
            return;

        var extractedFiles = new List<ExtractedFile>();
        var extractOptions = BuildOptions(archive.Format);
        if (!await RunProgressAsync(T("msg.busy.extracting"), false, nodes.Sum(n => n.OriginalSize),
            async (progress, ct) =>
            {
                var r = await ArchiveExtractor.ExtractAsync(nodes, targetDir, overwrite: false, progress, ct, preserveStructure: true,
                    resolveConflict: async path => await Dispatcher.UIThread.InvokeAsync(() => _dialogs.ResolveConflictAsync(path)),
                    maxParallel: extractOptions.EnableParallel ? extractOptions.ThreadCount : null);
                extractedFiles.AddRange(r.Files);
            })) return;

        Log.Information("Extracted {Count} node(s) to {Target}", nodes.Count, targetDir);
        var extracted = extractedFiles.Count(f => f.Status == ExtractStatus.Extracted);
        var skipped = extractedFiles.Count(f => f.Status == ExtractStatus.Skipped);
        var overwritten = extractedFiles.Count(f => f.Status == ExtractStatus.Overwritten);
        var summary = T("msg.extractSummary", extracted, skipped, overwritten);
        await _dialogs.ShowExtractCompleteAsync(T("msg.extractComplete"), summary, targetDir, extractedFiles);
    }

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task Test()
    {
        var archive = Archive.Archive;
        var node = Archive.CurrentNode ?? Archive.Root;
        if (archive == null || node == null)
            return;

        IReadOnlyList<TestResult> results = Array.Empty<TestResult>();
        var entries = archive.Vfs.EnumerateNodes()
            .Where(e => e.Type == NodeType.File && e.FullPath.StartsWith(node.FullPath, StringComparison.Ordinal))
            .Sum(e => e.OriginalSize);
        if (!await RunProgressAsync(T("msg.busy.testing"), false, entries,
            async (progress, ct) =>
            {
                results = await _archiveService.TestAsync(archive, node, progress, ct);
            })) return;

        var ok = results.Count(r => r.Success);
        Log.Information("Archive test finished: {Ok} OK, {Failed} failed", ok, results.Count - ok);
        var failed = results.Where(r => !r.Success).ToList();
        await _dialogs.ShowTestResultAsync(new TestResultViewModel
        {
            Title = T("msg.testResult"),
            Total = results.Count,
            Ok = ok,
            FailedItems = failed,
        });
    }

    private bool CanTest() => Archive.HasArchive;

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task AddToArchive()
    {
        var files = await _dialogs.PickFilesAsync(T("msg.addFilesPicker"), allowMultiple: true);
        if (files.Count == 0)
            return;
        await AddFilesToArchiveAsync(files);
    }

    /// <summary>Imports files and folders as pending edits, shared by the picker and drop handler.</summary>
    public async Task AddFilesToArchiveAsync(IReadOnlyList<string> paths)
    {
        if (IsBusy) return;
        var archive = Archive.Archive;
        if (archive == null || paths.Count == 0)
            return;

        Log.Debug("Adding {Count} file(s) to archive", paths.Count);

        var prefix = Archive.CurrentNode?.FullPath.TrimStart('/') ?? "";
        await RunProgressAsync(T("msg.busy.adding"), false, 0,
            (progress, ct) =>
            {
                foreach (var path in paths)
                    archive.Vfs.AddPath(path, prefix, ct);
                return Task.CompletedTask;
            });
        Archive.RefreshCurrent();
        UpdateStatus();
    }

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task AddFolder()
    {
        var folder = await _dialogs.PickDirectoryAsync(T("msg.addFolder"));
        if (folder != null) await AddFilesToArchiveAsync([folder]);
    }

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task SaveArchive() => await SaveChangesAsync();

    private async Task<bool> SaveChangesAsync()
    {
        var archive = Archive.Archive;
        if (archive == null) return false;
        var writable = !archive.IsMultiVolume && archive.FormatEngine.CanWrite && (!archive.IsEncrypted || archive.FormatEngine.CanEncrypt);
        var target = writable ? _currentPath : await _dialogs.PickSaveCopyAsync(Path.GetFileNameWithoutExtension(ArchiveName) + "-copy.zip");
        if (target == null) return false;
        var format = writable ? archive.Format : CompressionFormat.Zip;
        if (!await RunProgressAsync(T("msg.busy.savingCopy"), true, TotalArchiveBytes(archive),
            (progress, ct) => _archiveService.SaveAsync(archive, target, BuildOptions(format), progress, ct))) return false;
        archive.Vfs.MarkAllClean();
        await OpenPathAsync(target, checkUnsaved: false);
        return true;
    }

    public async Task<bool> ConfirmCloseAsync()
    {
        // Cancel any ongoing archive opening first
        if (IsBusy)
        {
            CancelCurrentOperation();
            // Wait briefly for the operation to actually cancel
            await Task.Delay(100);
        }
        if (Archive.Archive?.Vfs.HasDirtyNodes != true) return true;
        return await _dialogs.ConfirmUnsavedAsync() switch
        {
            UnsavedChoice.Save => await SaveChangesAsync(),
            UnsavedChoice.Discard => true,
            _ => false,
        };
    }

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task SaveCopyAs()
    {
        var archive = Archive.Archive;
        if (archive == null)
            return;

        var path = await _dialogs.PickSaveCopyAsync(archive.FormatEngine.CanWrite && (!archive.IsEncrypted || archive.FormatEngine.CanEncrypt)
            ? ArchiveName : Path.GetFileNameWithoutExtension(ArchiveName) + ".zip");
        if (path == null)
            return;

        if (!await RunProgressAsync(T("msg.busy.savingCopy"), true, TotalArchiveBytes(archive),
            async (progress, ct) =>
            {
                var targetFormat = ArchiveFormats.FromPath(path);
                await _archiveService.SaveAsync(archive, path, BuildOptions(targetFormat), progress, ct);
            })) return;

        await _dialogs.ShowInfoAsync(T("msg.saveComplete"), T("msg.savedCopy", path));
    }

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task SplitArchive()
    {
        if (_currentPath == null)
            return;

        var dest = await _dialogs.PickDirectoryAsync(T("msg.selectFolderForSplit"));
        if (dest == null)
            return;

        var sizeMb = await _dialogs.ShowPromptAsync(T("dialog.split.partSize"), "100");
        if (sizeMb == null || !double.TryParse(sizeMb, out var mb) || mb <= 0)
            return;

        var totalOriginal = _currentPath != null && File.Exists(_currentPath)
            ? new FileInfo(_currentPath).Length
            : 0;
        var sourcePath = _currentPath!;
        if (!await RunProgressAsync(T("msg.busy.splitting"), false, totalOriginal,
            async (progress, ct) =>
            {
                var splitter = new FileSplitter();
                await splitter.SplitAsync(sourcePath, dest, (long)(mb * 1024 * 1024), progress, ct);
            })) return;
    }

    [RelayCommand]
    private async Task SplitFile()
    {
        var files = await _dialogs.PickFilesAsync(T("msg.selectFileToSplit"), false);
        if (files.Count == 0)
            return;

        var choice = await _dialogs.ShowSplitFileAsync(files[0]);
        if (choice == null)
            return;

        var totalOriginal = File.Exists(choice.SourcePath) ? new FileInfo(choice.SourcePath).Length : 0;
        if (!await RunProgressAsync(T("msg.busy.splitting"), false, totalOriginal,
            async (progress, ct) =>
            {
                var splitter = new FileSplitter();
                await splitter.SplitAsync(choice.SourcePath, choice.DestinationDir,
                    (long)(choice.PartSizeMb * 1024 * 1024), progress, ct, hjsplitMode: choice.HjsplitMode);
            })) return;
        Log.Information("Split {Source} into {PartSize}MB parts at {Dest}",
            choice.SourcePath, choice.PartSizeMb, choice.DestinationDir);
    }

    [RelayCommand]
    private async Task JoinFile()
    {
        var choice = await _dialogs.ShowJoinFileAsync();
        if (choice == null)
            return;

        var parts = FileJoiner.AutoDiscoverParts(choice.FirstPart);
        var totalBytes = parts.Sum(p => File.Exists(p) ? new FileInfo(p).Length : 0);
        if (!await RunProgressAsync(T("msg.busy.joining"), false, totalBytes,
            async (progress, ct) =>
            {
                var joiner = new FileJoiner();
                await joiner.JoinAsync(parts, choice.OutputPath, progress, ct);
            })) return;
        Log.Information("Joined {Count} part(s) into {Output}", parts.Count, choice.OutputPath);
    }

    [RelayCommand]
    private async Task HashFile()
    {
        var files = await _dialogs.PickFilesAsync(T("msg.selectFileToHash"), false);
        if (files.Count == 0)
            return;

        var choice = await _dialogs.ShowHashFileAsync(files[0]);
        if (choice == null)
            return;

        var algorithm = choice.Algorithm switch
        {
            "MD5" => HashAlgorithm.Md5,
            "SHA-1" => HashAlgorithm.Sha1,
            "SHA-512" => HashAlgorithm.Sha512,
            _ => HashAlgorithm.Sha256,
        };

        var hash = "";
        var totalBytes = File.Exists(choice.FilePath) ? new FileInfo(choice.FilePath).Length : 0;
        if (!await RunProgressAsync(T("msg.busy.hashing"), false, totalBytes,
            async (progress, ct) =>
            {
                var calc = new HashCalculator();
                await using var stream = new ProgressStream(File.OpenRead(choice.FilePath), progress, totalBytes: totalBytes, operation: "Hashing");
                hash = await calc.ComputeHashAsync(stream, algorithm, ct);
            })) return;

        if (hash.Length > 0)
        {
            Log.Information("Computed {Algorithm} hash for {File}", choice.Algorithm, choice.FilePath);
            await _dialogs.ShowInfoAsync($"{choice.Algorithm} hash", hash);
        }
    }

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task ConvertArchive()
    {
        var archive = Archive.Archive;
        if (archive == null)
            return;

        var baseName = Path.GetFileNameWithoutExtension(ArchiveName.Length > 0 ? ArchiveName : "archive");
        var choice = await _dialogs.ShowConvertWizardAsync(baseName + ".zip");
        if (choice == null)
            return;

        if (!await RunProgressAsync(T("msg.busy.converting"), true, TotalArchiveBytes(archive),
            async (progress, ct) =>
            {
                var targetFormat = ParseFormat(choice.Format);
                await _archiveService.SaveAsync(archive, choice.Path, BuildOptions(targetFormat, choice.Level), progress, ct);
            })) return;
        Log.Information("Converted archive to {Target}", choice.Path);
        await _dialogs.ShowInfoAsync(T("msg.convertComplete"), T("msg.converted", choice.Path));
    }

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task SetPassword()
    {
        var archive = Archive.Archive;
        if (archive == null)
            return;

        var password = await _dialogs.ShowPasswordAsync(T("dialog.password.title"));
        if (string.IsNullOrEmpty(password))
            return;

        var inPlace = _currentPath != null && archive.Format == CompressionFormat.Zip && !archive.IsMultiVolume;
        var targetPath = inPlace
            ? _currentPath!
            : await _dialogs.PickSaveCopyAsync(Path.GetFileNameWithoutExtension(ArchiveName) + ".zip");
        if (targetPath == null)
            return;

        Log.Information("Setting password on archive (output {Target}, in-place {InPlace})",
            targetPath, inPlace);
        if (!await RunProgressAsync(T("msg.busy.encrypting"), true, TotalArchiveBytes(archive),
            async (progress, ct) =>
            {
                var options = new CompressionOptions
                {
                    Format = CompressionFormat.Zip,
                    Level = CompressionLevel.Normal,
                    Encryption = new EncryptionOptions { Password = password },
                };
                await _archiveService.SaveAsync(archive, targetPath, options, progress, ct);
            })) return;

        await OpenPathAsync(targetPath, password);
    }

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task CompareArchives()
    {
        var first = Archive.Archive;
        if (first == null)
            return;

        var path = await _dialogs.PickArchiveAsync();
        if (path == null)
            return;

        Archive? second = null;
        try
        {
            second = await _archiveService.OpenAsync(path);
            var a = IndexEntries(first);
            var b = IndexEntries(second);

            var onlyA = a.Keys.Where(k => !b.ContainsKey(k)).OrderBy(k => k).ToList();
            var onlyB = b.Keys.Where(k => !a.ContainsKey(k)).OrderBy(k => k).ToList();
            var different = a.Keys.Where(k => b.ContainsKey(k) &&
                (a[k].Size != b[k].Size || a[k].Packed != b[k].Packed)).OrderBy(k => k).ToList();

            var lines = new List<string>
            {
                $"{Path.GetFileName(_currentPath)}: {a.Count} files",
                $"{Path.GetFileName(path)}: {b.Count} files",
                "",
                $"Only in first: {onlyA.Count}",
                $"Only in second: {onlyB.Count}",
                $"Different size/packed: {different.Count}",
            };
            Log.Debug("Compared archives: {First} vs {Second} ({OnlyA} only first, {OnlyB} only second, {Diff} different)",
                Path.GetFileName(_currentPath), Path.GetFileName(path), onlyA.Count, onlyB.Count, different.Count);
            if (onlyA.Count > 0)
                lines.Add("\nOnly in first:\n  " + string.Join("\n  ", onlyA.Take(10)));
            if (onlyB.Count > 0)
                lines.Add("\nOnly in second:\n  " + string.Join("\n  ", onlyB.Take(10)));
            if (different.Count > 0)
                lines.Add("\nDifferent:\n  " + string.Join("\n  ", different.Take(10)));

            await _dialogs.ShowInfoAsync(T("msg.compare"), string.Join("\n", lines));
        }
        finally
        {
            second?.Dispose();
        }
    }

    [RelayCommand(CanExecute = nameof(CanSelectAll))]
    private void SelectAll()
    {
        Archive.SelectAllCommand.Execute(null);
    }

    private bool CanSelectAll() => Archive.HasArchive;

    [RelayCommand]
    private async Task OpenSettings()
    {
        var vm = await _dialogs.ShowSettingsAsync();
        if (vm == null)
            return;

        _settings = new AppSettings
        {
            DefaultFormat = vm.DefaultFormat,
            DefaultCompressionLevel = vm.DefaultCompressionLevel,
            ThreadCount = vm.ThreadCount,
            EnableParallel = vm.EnableParallel,
            LogLevel = vm.LogLevel,
            Language = vm.Language?.Code ?? "en",
            ShowMenuBar = MenuBarVisible,
            ShowToolbar = ToolbarVisible,
            ShowFileList = FileListVisible,
            ShowComments = CommentsVisible,
        };
        _settingsService.Save(_settings);
        LocalizationManager.Instance.SetCulture(vm.Language?.Code ?? "en");
        LogConfig.SetLevel(vm.LogLevel);
        Log.Information("Settings saved (default format {Format}, log level {LogLevel})",
            _settings.DefaultFormat, vm.LogLevel);
    }

    [RelayCommand]
    private async Task AddFavorite()
    {
        if (_currentPath == null)
            return;

        var name = await _dialogs.ShowPromptAsync(T("msg.addToFavoritesPrompt"), ArchiveName);
        if (string.IsNullOrWhiteSpace(name))
            return;

        _favorites.Add(name.Trim(), _currentPath);
        Log.Debug("Added favorite {Name}", name.Trim());
    }

    [RelayCommand]
    private async Task OpenFavorite(FavoriteItem item)
    {
        if (string.IsNullOrEmpty(item.Path) || !File.Exists(item.Path))
        {
            Log.Warning("Favorite {Name} points to missing file {Path}", item.Name, item.Path);
            await _dialogs.ShowInfoAsync(T("msg.favoriteNotFound"), T("msg.favoriteMissing", item.Path));
            return;
        }
        await OpenPathAsync(item.Path);
    }

    [RelayCommand]
    private async Task OpenRecent(RecentItem item)
    {
        if (string.IsNullOrEmpty(item.Path) || !File.Exists(item.Path))
        {
            Log.Warning("Recent {Name} points to missing file {Path}", item.Name, item.Path);
            await _dialogs.ShowInfoAsync(T("msg.recentNotFound"), T("msg.favoriteMissing", item.Path));
            _recent.Remove(item);
            return;
        }
        await OpenPathAsync(item.Path);
    }

    [RelayCommand]
    private void ClearRecent()
    {
        Log.Debug("Clearing recent archives from File menu");
        _recent.Clear();
    }

    private void RebindRecentCommands()
    {
        _recent.RebindCommands(_ => OpenRecentCommand);
    }

    private async Task ExtractBatchAsync(IReadOnlyList<string> paths, bool chooseDestination)
    {
        var archives = paths.Where(File.Exists).ToArray();
        if (archives.Length == 0) return;

        var destination = chooseDestination
            ? await _dialogs.PickDirectoryAsync(T("msg.selectDest"))
            : Path.GetDirectoryName(archives[0]);
        if (string.IsNullOrWhiteSpace(destination)) return;

        var failures = new List<string>();
        foreach (var path in archives)
        {
            var target = Path.Combine(destination, Path.GetFileNameWithoutExtension(path));
            var completed = await RunProgressAsync(T("msg.busy.extracting"), false,
                new FileInfo(path).Length, async (progress, ct) =>
                {
                    using var archive = await ArchiveFactory.OpenAsync(path, mode: AccessMode.Read, ct: ct, progress: progress);
                    await ArchiveExtractor.ExtractAsync([archive.Vfs.Root], target, overwrite: false,
                        progress, ct, preserveStructure: true,
                        resolveConflict: conflict => Dispatcher.UIThread.InvokeAsync(() => _dialogs.ResolveConflictAsync(conflict)));
                });
            if (!completed) failures.Add(Path.GetFileName(path));
            Log.Information("Batch extraction {Result} for {Path} to {Target}", completed ? "completed" : "cancelled or failed", path, target);
        }

        await _dialogs.ShowInfoAsync(T("msg.extractComplete"), failures.Count == 0
            ? T("browser.batchExtractSuccess", archives.Length)
            : T("browser.batchPartial", archives.Length - failures.Count, failures.Count, string.Join("\n", failures)));
    }

    private async Task TestBatchAsync(IReadOnlyList<string> paths)
    {
        var archives = paths.Where(File.Exists).ToArray();
        if (archives.Length == 0) return;

        var results = new List<(string Name, int Ok, int Failed, string? Error)>();
        foreach (var path in archives)
        {
            var error = default(string);
            var ok = 0;
            var failed = 0;
            var completed = await RunProgressAsync(T("msg.busy.testing"), false, new FileInfo(path).Length,
                async (progress, ct) =>
                {
                    using var archive = await ArchiveFactory.OpenAsync(path, mode: AccessMode.Read, ct: ct, progress: progress);
                    var testResults = await _archiveService.TestAsync(archive, archive.Vfs.Root, progress, ct);
                    ok = testResults.Count(result => result.Success);
                    failed = testResults.Count - ok;
                });
            if (!completed)
                error = T("browser.batchTestFailed");
            results.Add((Path.GetFileName(path), ok, failed, error));
        }

        var lines = results.Select(result => result.Error != null
            ? $"{result.Name}: ERROR - {result.Error}"
            : $"{result.Name}: {result.Ok} OK, {result.Failed} failed");
        await _dialogs.ShowInfoAsync(T("msg.testResult"), string.Join("\n", lines));
    }

    [RelayCommand]
    private async Task OrganizeFavorites()
    {
        if (_favorites.Items.Count == 0)
        {
            await _dialogs.ShowInfoAsync(T("msg.favorites"), T("msg.noFavorites"));
            return;
        }

        var list = _favorites.Items.Select(f => f.Name).ToList();
        await _dialogs.ShowInfoAsync(T("msg.favorites"),
            string.Join("\n", list) + "\n\nRemove via Favorites menu → right-click not supported yet.");
    }

    [RelayCommand]
    private void ToggleMenuBar() => ToggleSetting(nameof(MenuBarVisible), MenuBarVisible = !MenuBarVisible);
    [RelayCommand]
    private void ToggleToolbar() => ToggleSetting(nameof(ToolbarVisible), ToolbarVisible = !ToolbarVisible);
    [RelayCommand]
    private void ToggleFileList()
    {
        FileListVisible = !FileListVisible;
        FileListPaneWidth = new GridLength(FileListVisible ? 240 : 0);
        ToggleSetting(nameof(FileListVisible), FileListVisible);
    }

    [RelayCommand]
    private void TogglePreview()
    {
        CommentsVisible = !CommentsVisible;
        PreviewPaneWidth = new GridLength(CommentsVisible ? 320 : 0);
        ToggleSetting(nameof(CommentsVisible), CommentsVisible);
    }

    [RelayCommand]
    private async Task HelpTopics()
    {
        await _dialogs.ShowInfoAsync(T("msg.helpTitle"), T("msg.helpDetail"));
    }

    [RelayCommand]
    private void OpenArchiveWith() { }
    [RelayCommand]
    private void RepairArchive() { }
    [RelayCommand]
    private void ProtectArchive() { }
    [RelayCommand]
    private void LockArchive() { }
    [RelayCommand]
    private void Wizard() { }
    [RelayCommand]
    private void BackupWizard() { }
    [RelayCommand]
    private void OrganizeDefaults() { }
    [RelayCommand]
    private async Task ChangeDrive() => await Browse();
    [RelayCommand]
    private async Task Browse()
    {
        var initialPath = Path.GetDirectoryName(_currentPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var result = await _dialogs.ShowFileBrowserAsync(initialPath);
        var paths = result.Paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
        if (paths.Length == 0)
            return;

        switch (result.Action)
        {
            case FileBrowserAction.Open:
                if (paths.Length > 1)
                    Log.Warning("Browser open selected {Count} files; opening only {Path}", paths.Length, paths[0]);
                await OpenPathAsync(paths[0]);
                break;
            case FileBrowserAction.AddToArchive:
                if (!Archive.HasArchive)
                    await _dialogs.ShowInfoAsync(T("msg.error"), T("browser.noArchiveOpen"));
                else
                    await AddFilesToArchiveAsync(paths);
                break;
            case FileBrowserAction.ExtractTo:
                await ExtractBatchAsync(paths, chooseDestination: true);
                break;
            case FileBrowserAction.ExtractHere:
                await ExtractBatchAsync(paths, chooseDestination: false);
                break;
            case FileBrowserAction.Test:
                await TestBatchAsync(paths);
                break;
        }
    }
    [RelayCommand]
    private void OptimizeImages() { }
    [RelayCommand]
    private void DuplicateFinder() { }
    [RelayCommand]
    private void SecureErase() { }

    private void ToggleSetting(string prop, bool value)
    {
        switch (prop)
        {
            case nameof(MenuBarVisible): _settings.ShowMenuBar = value; break;
            case nameof(ToolbarVisible): _settings.ShowToolbar = value; break;
            case nameof(FileListVisible): _settings.ShowFileList = value; break;
            case nameof(CommentsVisible): _settings.ShowComments = value; break;
        }
        _settingsService.Save(_settings);
    }

    private static CompressionFormat ParseFormat(string name) => ArchiveFormats.Parse(name);

    private static bool IsWritableFormat(CompressionFormat format) => format switch
    {
        CompressionFormat.Zip or CompressionFormat.SevenZip or CompressionFormat.Zstandard
            or CompressionFormat.Tar or CompressionFormat.TarGz or CompressionFormat.TarBz2
            or CompressionFormat.TarXz or CompressionFormat.TarZstd or CompressionFormat.GZip
            or CompressionFormat.BZip2 or CompressionFormat.Xz or CompressionFormat.Lzma
            or CompressionFormat.Brotli or CompressionFormat.Lz4 or CompressionFormat.Snappy => true,
        _ => false,
    };

    private CompressionOptions BuildOptions(CompressionFormat format, int level = 5)
    {
        return new CompressionOptions
        {
            Format = format,
            Level = (CompressionLevel)Math.Clamp(level, 0, 10),
            ThreadCount = _settings.ThreadCount,
            EnableParallel = _settings.EnableParallel,
        };
    }

    private static Dictionary<string, (long Size, long Packed)> IndexEntries(Archive archive)
    {
        return archive.Entries
            .Where(e => !e.IsDirectory)
            .GroupBy(e => e.Path)
            .ToDictionary(g => g.Key, g => (g.First().Size, g.First().CompressedSize));
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        Archive.DeleteCommand.Execute(null);
    }

    private bool CanDelete() => Archive.SelectedItem != null;

    [RelayCommand(CanExecute = nameof(CanRename))]
    private async Task Rename()
    {
        var item = Archive.SelectedItem;
        if (item == null)
            return;

        var newName = await _dialogs.ShowPromptAsync(T("msg.rename"), item.Name);
        if (string.IsNullOrWhiteSpace(newName) || newName == item.Name)
            return;

        if (!await RunBusyAsync(T("msg.rename"), () =>
            {
                Archive.Archive?.Vfs.RenameNode(item.Node, newName);
                return Task.CompletedTask;
            })) return;
        Archive.RefreshCurrent();
    }

    private bool CanRename() => Archive.SelectedItem is { IsParent: false };

    [RelayCommand(CanExecute = nameof(CanInfo))]
    private async Task Info()
    {
        var item = Archive.SelectedItem;
        if (item != null)
        {
            await ShowItemPropertiesAsync(item);
            return;
        }

        if (Archive.Archive is not { } archive || Archive.Root is not { } root)
            return;

        var files = archive.Entries.Count(e => !e.IsDirectory);
        var totalOriginal = archive.Entries.Sum(e => e.Size);
        var totalPacked = archive.Entries.Sum(e => e.CompressedSize);
        var ratio = totalOriginal > 0 ? totalPacked / (double)totalOriginal : 1;
        var rows = new List<PropertyRow>
        {
            new(T("msg.propertyName"), root.Name),
            new(T("msg.propertyType"), $"{FormatLabel(archive.Format)} {T("msg.typeArchive")}"),
            new(T("msg.propertyEntries"), files.ToString()),
            new(T("msg.propertySize"), ByteFormat.Format(totalOriginal)),
            new(T("msg.propertyPacked"), ByteFormat.Format(totalPacked)),
            new(T("props.ratio"), totalOriginal > 0 ? ratio.ToString("0.0%", System.Globalization.CultureInfo.InvariantCulture) : "—"),
            new(T("props.savings"), totalOriginal > 0 ? (1 - ratio).ToString("0.0%", System.Globalization.CultureInfo.InvariantCulture) : "—"),
        };

        Log.Debug("Showing archive properties {Name} ({Format}, {Files} files, {Original} -> {Packed})",
            root.Name, archive.Format, files, totalOriginal, totalPacked);
        await _dialogs.ShowPropertiesAsync(new PropertiesViewModel
        {
            Title = root.Name,
            Icon = IconKey.FileArchive,
            Description = $"{T("msg.typeArchive")} · {ByteFormat.Format(totalOriginal)}",
            Rows = rows,
            OriginalBytes = totalOriginal,
            CompressedBytes = totalPacked,
        });
    }

    private async Task ShowItemPropertiesAsync(FileEntryItem item)
    {
        var n = item.Node;
        var type = n.Type == NodeType.Directory ? T("msg.typeFolder") : T("msg.typeFile");
        var ratio = n.OriginalSize > 0 ? n.CompressedSize / (double)n.OriginalSize : 1;
        var rows = new List<PropertyRow>
        {
            new(T("msg.propertyName"), n.FullPath),
            new(T("msg.propertyType"), type),
            new(T("msg.propertySize"), ByteFormat.Format(n.OriginalSize)),
            new(T("msg.propertyPacked"), ByteFormat.Format(n.CompressedSize)),
            new(T("props.ratio"), n.OriginalSize > 0 ? ratio.ToString("0.0%", System.Globalization.CultureInfo.InvariantCulture) : "—"),
            new(T("props.savings"), n.OriginalSize > 0 ? (1 - ratio).ToString("0.0%", System.Globalization.CultureInfo.InvariantCulture) : "—"),
            new(T("msg.propertyModified"), n.LastModified.ToString("yyyy-MM-dd HH:mm:ss")),
        };

        Log.Debug("Showing properties for {Path} ({Original} -> {Packed})",
            n.FullPath, n.OriginalSize, n.CompressedSize);
        await _dialogs.ShowPropertiesAsync(new PropertiesViewModel
        {
            Title = n.Name,
            Icon = n.Type == NodeType.Directory ? IconKey.Folder : IconKey.FileArchive,
            Description = $"{type} · {ByteFormat.Format(n.OriginalSize)}",
            Rows = rows,
            OriginalBytes = n.OriginalSize,
            CompressedBytes = n.CompressedSize,
        });
    }

    private static string FormatLabel(CompressionFormat format) => format switch
    {
        CompressionFormat.Zip => "ZIP",
        CompressionFormat.SevenZip => "7z",
        CompressionFormat.Zstandard => "ZSTD",
        CompressionFormat.Brotli => "BR",
        CompressionFormat.Lz4 => "LZ4",
        CompressionFormat.Lzma => "LZMA",
        CompressionFormat.Xz => "XZ",
        CompressionFormat.BZip2 => "BZIP2",
        CompressionFormat.GZip => "GZIP",
        CompressionFormat.Tar => "TAR",
        CompressionFormat.TarGz => "TAR.GZ",
        CompressionFormat.TarBz2 => "TAR.BZ2",
        CompressionFormat.TarXz => "TAR.XZ",
        CompressionFormat.TarZstd => "TAR.ZSTD",
        CompressionFormat.Rar => "RAR",
        CompressionFormat.Ace => "ACE",
        CompressionFormat.Arj => "ARJ",
        CompressionFormat.Cab => "CAB",
        CompressionFormat.Lzh => "LZH",
        CompressionFormat.Hawkynt => "RAW",
        CompressionFormat.Snappy => "SNAPPY",
        CompressionFormat.Iso => "ISO",
        _ => format.ToString(),
    };

    private bool CanInfo() => Archive.HasArchive;

    [RelayCommand]
    private async Task Find()
    {
        var term = await _dialogs.ShowPromptAsync(T("msg.findInFolder"), Archive.Filter);
        if (term == null)
            return;
        Archive.Filter = term;
    }

    private void ApplyTheme(string name)
    {
        Log.Debug("Applying icon theme {Theme}", name);
        _themes.ApplyTheme(name);
    }

    private void ApplyColorTheme(string id)
    {
        Log.Debug("Applying color theme {Theme}", id);
        _colorThemes.Apply(id);
    }

    [RelayCommand]
    private async Task InstallTheme()
    {
        var path = await _dialogs.PickThemeAsync();
        if (path == null)
            return;

        if (_themes.InstallTheme(path))
            StatusText = T("msg.themeInstalled");
        else
            await _dialogs.ShowInfoAsync(T("msg.installFailed"), T("msg.installFailedDetail"));
    }

    [RelayCommand]
    private void OpenThemesFolder()
    {
        _themes.OpenThemesFolder();
    }

    [RelayCommand]
    private async Task About()
    {
        await _dialogs.ShowAboutAsync();
    }

    [RelayCommand]
    private void Exit()
    {
        _dialogs.MainWindow?.Close();
    }

    // ---- Plumbing ----

    private async Task<bool> RunBusyAsync(string busyText, Func<Task> work)
    {
        IsBusy = true;
        BusyText = busyText;
        StatusText = busyText;
        try
        {
            Log.Debug("Busy: {BusyText}", busyText);
            await Task.Run(work);
            return true;
        }
        catch (OperationCanceledException)
        {
            Log.Information("Operation cancelled: {Operation}", busyText);
            return false;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Operation failed: {BusyText}", busyText);
            await _dialogs.ShowInfoAsync(T("msg.error"), ex.Message);
            StatusText = T("msg.error");
            return false;
        }
        finally
        {
            IsBusy = false;
            BusyText = "";
            UpdateStatus();
        }
    }

    /// <summary>
    /// Runs a long operation behind a modal progress dialog. <paramref name="showChart"/>
    /// turns on the live compression-ratio chart (needs <paramref name="totalOriginalBytes"/>),
    /// otherwise the dialog shows a per-file / byte bar. Returns true only on success.
    /// </summary>
    private async Task<bool> RunProgressAsync(
        string title, bool showChart, long totalOriginalBytes,
        Func<IProgress<ProgressReport>, CancellationToken, Task> work)
    {
        var owner = _dialogs.MainWindow;
        if (owner == null)
        {
            return await RunBusyAsync(title, async () => await work(new Progress<ProgressReport>(_ => { }), CancellationToken.None));
        }

        Log.Debug("Progress: {Title} (chart {Chart})", title, showChart);
        IsBusy = true;
        try
        {
            await ProgressDialog.ShowAsync(owner, title, showChart, totalOriginalBytes,
                async (p, ct) => await work(p, ct));
            IsBusy = false;
            UpdateStatus();
            return true;
        }
        catch (OperationCanceledException)
        {
            Log.Information("Operation cancelled: {Title}", title);
            StatusText = T("status.ready");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Operation failed: {Title}", title);
            await _dialogs.ShowInfoAsync(T("msg.error"), ex.Message);
            StatusText = T("msg.error");
        }
        finally { IsBusy = false; }
        return false;
    }

    private static long TotalArchiveBytes(Archive archive)
        => archive.Vfs.EnumerateNodes().Where(e => e.Type == NodeType.File).Sum(e => e.OriginalSize);

    private void RefreshSelectionCommands()
    {
        DeleteCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        InfoCommand.NotifyCanExecuteChanged();
        ExtractCommand.NotifyCanExecuteChanged();
        ExtractToCurrentCommand.NotifyCanExecuteChanged();
        TestCommand.NotifyCanExecuteChanged();
        AddToArchiveCommand.NotifyCanExecuteChanged();
        SaveCopyAsCommand.NotifyCanExecuteChanged();
        SaveArchiveCommand.NotifyCanExecuteChanged();
        AddFolderCommand.NotifyCanExecuteChanged();
        SplitArchiveCommand.NotifyCanExecuteChanged();
        ConvertArchiveCommand.NotifyCanExecuteChanged();
        SetPasswordCommand.NotifyCanExecuteChanged();
        CompareArchivesCommand.NotifyCanExecuteChanged();
        SelectAllCommand.NotifyCanExecuteChanged();
    }

    private void UpdateStatus()
    {
        if (IsBusy)
            return;
        StatusText = Archive.HasArchive
            ? $"{ArchiveName}{(Archive.Archive?.Vfs.HasDirtyNodes == true ? " *" : "")} · {Archive.BuildStatusText()}"
            : T("status.ready");
    }
}
