using System.Collections.ObjectModel;
using Arcana.App.Localization;
using Arcana.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace Arcana.App.ViewModels;

public sealed partial class FileBrowserViewModel : ObservableObject
{
    private static readonly ILogger Log = Serilog.Log.ForContext<FileBrowserViewModel>();
    private readonly FileBrowserService _service;
    private readonly Stack<string> _back = new();
    private readonly Stack<string> _forward = new();

    public ObservableCollection<FileBrowserItem> Items { get; } = [];
    public ObservableCollection<string> Locations { get; } = [];
    public IReadOnlyList<FileBrowserItem> Selection { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoUpCommand))]
    private string _currentPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public bool Confirmed => Action != FileBrowserAction.Cancel;
    public FileBrowserAction Action { get; private set; } = FileBrowserAction.Cancel;
    public string? OpenPath => Selection.Count == 1 && !Selection[0].IsDirectory
        ? Selection[0].FullPath
        : null;

    public FileBrowserViewModel(FileBrowserService service, string? initialPath = null)
    {
        _service = service;
        foreach (var location in service.GetLocations())
            Locations.Add(location);

        if (!string.IsNullOrWhiteSpace(initialPath) && Directory.Exists(initialPath))
            CurrentPath = initialPath;
        else if (!Directory.Exists(CurrentPath))
            CurrentPath = Locations.FirstOrDefault() ?? Directory.GetCurrentDirectory();

        Refresh();
    }

    [RelayCommand]
    private void Refresh()
    {
        Items.Clear();
        foreach (var item in _service.GetItems(CurrentPath))
            Items.Add(item);
        Selection = [];
        OnPropertyChanged(nameof(OpenPath));
        Log.Debug("Browsing filesystem path {Path} with {Count} item(s)", CurrentPath, Items.Count);
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack()
    {
        if (_back.Count == 0) return;
        _forward.Push(CurrentPath);
        CurrentPath = _back.Pop();
        Refresh();
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void GoForward()
    {
        if (_forward.Count == 0) return;
        _back.Push(CurrentPath);
        CurrentPath = _forward.Pop();
        Refresh();
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
    }

    private bool CanGoBack() => _back.Count > 0;
    private bool CanGoForward() => _forward.Count > 0;

    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private void GoUp()
    {
        var parent = Directory.GetParent(CurrentPath);
        if (parent != null) Navigate(parent.FullName);
    }

    private bool CanGoUp() => Directory.GetParent(CurrentPath) != null;

    public void Navigate(string path)
    {
        if (!Directory.Exists(path) || string.Equals(path, CurrentPath, StringComparison.OrdinalIgnoreCase))
            return;
        _back.Push(CurrentPath);
        _forward.Clear();
        CurrentPath = path;
        Refresh();
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
        GoUpCommand.NotifyCanExecuteChanged();
    }

    public void SetSelection(IReadOnlyList<FileBrowserItem> items)
    {
        Selection = items;
        OnPropertyChanged(nameof(OpenPath));
        OpenCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void Open()
    {
        if (Selection.Count == 1 && Selection[0].IsDirectory)
        {
            Navigate(Selection[0].FullPath);
            return;
        }

        Action = FileBrowserAction.Open;
        Log.Information("File browser selected {Count} filesystem item(s) under {Path}", Selection.Count, CurrentPath);
    }

    private bool CanOpen() => Selection.Count > 0;

    public void OpenItem(FileBrowserItem item)
    {
        if (item.IsDirectory)
            Navigate(item.FullPath);
        else
        {
            Selection = [item];
            Action = FileBrowserAction.Open;
        }
    }

    public bool ChooseAction(FileBrowserAction action)
    {
        if (Selection.Count == 0)
            return false;

        Action = action;
        Log.Information("File browser action {Action} selected for {Count} item(s)", action, Selection.Count);
        return true;
    }

    public string Title => LocalizationManager.T("browser.title");
}
