using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Arcana.App.Services;
using Arcana.App.ViewModels;

namespace Arcana.App.Views.Dialogs;

public partial class FileBrowserDialog : Window
{
    public FileBrowserDialog()
    {
        InitializeComponent();
    }

    private FileBrowserViewModel? Vm => DataContext as FileBrowserViewModel;

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        Vm?.SetSelection(FilesGrid.SelectedItems.Cast<FileBrowserItem>().ToArray());
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (FilesGrid.SelectedItem is not FileBrowserItem item || Vm == null) return;
        Vm.OpenItem(item);
        if (Vm.Confirmed) Close();
    }

    private void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.Confirmed == true) Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();

    private void OnOpenActionClick(object? sender, RoutedEventArgs e) => CompleteAction(FileBrowserAction.Open);
    private void OnAddActionClick(object? sender, RoutedEventArgs e) => CompleteAction(FileBrowserAction.AddToArchive);
    private void OnExtractToActionClick(object? sender, RoutedEventArgs e) => CompleteAction(FileBrowserAction.ExtractTo);
    private void OnExtractHereActionClick(object? sender, RoutedEventArgs e) => CompleteAction(FileBrowserAction.ExtractHere);
    private void OnTestActionClick(object? sender, RoutedEventArgs e) => CompleteAction(FileBrowserAction.Test);

    private void CompleteAction(FileBrowserAction action)
    {
        if (Vm?.ChooseAction(action) == true)
            Close();
    }

    private void OnPathKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox { Text: { } path }) return;
        Vm?.Navigate(path.Trim());
        e.Handled = true;
    }

    private void OnLocationChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: string path })
            Vm?.Navigate(path);
    }
}
