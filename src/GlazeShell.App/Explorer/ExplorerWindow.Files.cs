using System.IO;
using GlazeShell.App.Presentation;
using GlazeShell.Windows.FileSystem;
using GlazeShell.Windows.Shell;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace GlazeShell.App;

public sealed partial class ExplorerWindow
{
    private readonly ExplorerJournal _journal = new();
    private (string Source, bool Copy)? _transfer;
    private bool _operation;

    private void OnExplorerKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Handled || args.OriginalSource is TextBox || Address.FocusState != FocusState.Unfocused) return;
        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
        var selected = (IconView.Visibility == Visibility.Visible ? IconView.SelectedItem : ItemsList.SelectedItem) as ExplorerItemViewModel;
        switch (ctrl, args.Key)
        {
            case (true, VirtualKey.T): AddTab(ViewModel.CurrentPath); break;
            case (true, VirtualKey.L): Address.Focus(FocusState.Keyboard); Address.SelectAll(); break;
            case (true, VirtualKey.W) when _tabs.Count > 1:
                var index = _tabs.IndexOf(ViewModel.ActiveTab);
                _tabs.RemoveAt(index);
                _ = ViewModel.SelectTabAsync(_tabs[Math.Min(index, _tabs.Count - 1)]);
                break;
            case (true, VirtualKey.C) when selected is not null: PrepareTransfer(selected, true); break;
            case (true, VirtualKey.X) when selected != null: PrepareTransfer(selected, false); break;
            case (true, VirtualKey.V): Paste(); break;
            case (true, VirtualKey.Z): Undo(); break;
            case (false, VirtualKey.F2) when selected != null: EditName(selected); break;
            case (false, VirtualKey.Delete) when selected != null: Recycle(selected); break;
            default: return;
        }
        args.Handled = true;
    }

    private void OnPaste(object sender, RoutedEventArgs args) => Paste();
    private void OnUndo(object sender, RoutedEventArgs args) => Undo();
    private void OnCreateFolder(object sender, RoutedEventArgs args) => EditName(null);
    private void OnRecycle(object sender, RoutedEventArgs args) => ShellTargets.Open("shell:RecycleBinFolder");

    private void PrepareTransfer(ExplorerItemViewModel item, bool copy)
    {
        _transfer = (item.FullPath, copy);
        ViewModel.ReportOperation($"Откройте целевую папку в этом окне и нажмите Ctrl+V · {item.Name}");
    }

    private void Paste()
    {
        if (_transfer is not { } entry)
        {
            ViewModel.ReportOperation("Выберите «Копировать» или «Переместить» в этом окне.");
            return;
        }
        var target = ViewModel.CurrentPath;
        RunOperation(async () =>
        {
            var path = ExplorerJournal.Child(target, Path.GetFileName(entry.Source));
            await Task.Run(() => _journal.Transfer(entry.Source, path, entry.Copy));
            if (!entry.Copy && entry == _transfer) _transfer = null;
        });
    }

    private void EditName(ExplorerItemViewModel? item)
    {
        var target = ViewModel.CurrentPath;
        RunOperation(async () =>
        {
            var text = new TextBox { Text = item?.Name ?? "Новая папка", MaxLength = 255 };
            var dialog = new ContentDialog { XamlRoot = Root.XamlRoot, Title = item is null ? "Создать папку" : "Переименовать",
                Content = text, PrimaryButtonText = "Сохранить", CloseButtonText = "Отмена" };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var name = text.Text;
            await Task.Run(() =>
            {
                if (item is null) _journal.CreateFolder(target, name);
                else _journal.Transfer(item.FullPath, ExplorerJournal.Child(Path.GetDirectoryName(item.FullPath)!, name), false);
            });
        });
    }

    private void Recycle(ExplorerItemViewModel item) => RunOperation(async () =>
    {
        var dialog = new ContentDialog { XamlRoot = Root.XamlRoot, Title = "Переместить в корзину?",
            Content = item.FullPath + "\nВосстановление доступно через корзину Windows.",
            PrimaryButtonText = "В корзину", CloseButtonText = "Отмена" };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var owner = WinRT.Interop.WindowNative.GetWindowHandle(this);
        await Task.Run(() => ShellRecycleBin.TryMove(owner, [item.FullPath]));
    });

    private void Undo() => RunOperation(async () =>
    {
        if (_journal.UndoName is not { } name) throw new IOException("Нет операций для отмены.");
        var dialog = new ContentDialog { XamlRoot = Root.XamlRoot, Title = "Отменить последнюю операцию?",
            Content = name, PrimaryButtonText = "Отменить операцию", CloseButtonText = "Назад" };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var owner = WinRT.Interop.WindowNative.GetWindowHandle(this);
        await Task.Run(() => _journal.Undo(owner));
    });

    private async void RunOperation(Func<Task> action)
    {
        if (_operation || ViewModel.IsBusy) return;
        _operation = true;
        try
        {
            await action();
            await ViewModel.RefreshAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ViewModel.ReportOperation(ex.Message); }
        finally { _operation = false; }
    }
}
