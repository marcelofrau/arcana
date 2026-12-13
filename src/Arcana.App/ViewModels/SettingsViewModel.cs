using Arcana.App.Localization;
using Arcana.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace Arcana.App.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private static readonly ILogger Log = Serilog.Log.ForContext<SettingsViewModel>();

    private readonly SettingsService _service;
    private readonly FileAssociationService _fileAssociations;

    public string[] Formats { get; } = { "zip", "7z", "zstd", "tar" };
    public int[] Levels { get; } = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 };
    public string[] LogLevels { get; } = { "trace", "debug", "info", "warn", "error", "fatal" };
    public IReadOnlyList<LocalizationManager.LanguageInfo> Languages { get; } = LocalizationManager.Instance.Languages;

    [ObservableProperty]
    private string _defaultFormat = "zip";

    [ObservableProperty]
    private int _defaultCompressionLevel = 5;

    [ObservableProperty]
    private int _threadCount = Environment.ProcessorCount;

    [ObservableProperty]
    private bool _enableParallel = true;

    [ObservableProperty]
    private string _logLevel = "info";

    [ObservableProperty]
    private LocalizationManager.LanguageInfo? _language;

    [ObservableProperty]
    private bool _fileAssociationsRegistered;

    [ObservableProperty]
    private string _fileAssociationStatus = string.Empty;

    public bool FileAssociationsSupported => _fileAssociations.IsSupported;

    public SettingsViewModel(SettingsService service, FileAssociationService fileAssociations)
    {
        _service = service;
        _fileAssociations = fileAssociations;
        var s = service.Load();
        DefaultFormat = s.DefaultFormat;
        DefaultCompressionLevel = s.DefaultCompressionLevel;
        ThreadCount = s.ThreadCount;
        EnableParallel = s.EnableParallel;
        LogLevel = s.LogLevel;
        Language = Languages.FirstOrDefault(x => x.Code == s.Language);
        RefreshFileAssociationStatus();
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void RegisterFileAssociations()
    {
        try
        {
            _fileAssociations.Register();
            RefreshFileAssociationStatus();
            FileAssociationStatus = LocalizationManager.T("dialog.settings.fileAssociationsRegistered");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to register Arcana archive file associations");
            FileAssociationStatus = LocalizationManager.T("dialog.settings.fileAssociationsFailed", ex.Message);
        }
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void UnregisterFileAssociations()
    {
        try
        {
            _fileAssociations.Unregister();
            RefreshFileAssociationStatus();
            FileAssociationStatus = LocalizationManager.T("dialog.settings.fileAssociationsRemoved");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to remove Arcana archive file associations");
            FileAssociationStatus = LocalizationManager.T("dialog.settings.fileAssociationsFailed", ex.Message);
        }
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenFileAssociationSettings()
    {
        try
        {
            _fileAssociations.OpenDefaultApps();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to open Windows default apps settings");
            FileAssociationStatus = LocalizationManager.T("dialog.settings.fileAssociationsFailed", ex.Message);
        }
    }

    private void RefreshFileAssociationStatus()
    {
        FileAssociationsRegistered = _fileAssociations.IsRegistered();
        FileAssociationStatus = FileAssociationsSupported
            ? LocalizationManager.T(FileAssociationsRegistered
                ? "dialog.settings.fileAssociationsCurrent"
                : "dialog.settings.fileAssociationsAvailable")
            : LocalizationManager.T("dialog.settings.fileAssociationsUnsupported");
    }

    public void Save()
    {
        _service.Save(new AppSettings
        {
            DefaultFormat = DefaultFormat,
            DefaultCompressionLevel = DefaultCompressionLevel,
            ThreadCount = ThreadCount,
            EnableParallel = EnableParallel,
            LogLevel = LogLevel,
            Language = Language?.Code ?? "en",
        });
        Log.Information("Settings dialog saved (format {Format}, level {Level}, log {LogLevel}, language {Language})",
            DefaultFormat, DefaultCompressionLevel, LogLevel, Language);
    }
}
