using System.IO;
using GlazeShell.App.Presentation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace GlazeShell.App;

public sealed partial class ExplorerWindow
{
    private readonly List<ExplorerViewModel.FolderTab> _tabs = [];

    private void OnShelf(object sender, RoutedEventArgs args) => ShelfWindow.ShowShelf();

    private void OnAddressKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is not (VirtualKey.Enter or VirtualKey.Escape)) return;
        args.Handled = true;
        var path = Environment.ExpandEnvironmentVariables(Address.Text.Trim().Trim('"'));
        if (args.Key == VirtualKey.Enter && Path.IsPathFullyQualified(path) && Directory.Exists(path))
            _ = ViewModel.NavigateAsync(path);
        else Address.Text = ViewModel.CurrentPath;
    }

    private void OnNewTab(object sender, RoutedEventArgs args) => AddTab(ViewModel.CurrentPath);

    private void AddTab(string path)
    {
        if (path.Length == 0) return;
        var tab = new ExplorerViewModel.FolderTab(path);
        _tabs.Add(tab);
        _ = ViewModel.SelectTabAsync(tab);
    }

    private void RenderTabs()
    {
        FolderTabs.Children.Clear();
        foreach (var tab in _tabs)
        {
            var active = tab == ViewModel.ActiveTab;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            var title = Path.GetFileName(Path.TrimEndingDirectorySeparator(tab.Path));
            var button = new Button { Content = title.Length == 0 ? tab.Path : title, MaxWidth = 210,
                CornerRadius = new CornerRadius(14), Opacity = active ? 1 : .68 };
            ToolTipService.SetToolTip(button, tab.Path);
            button.Click += (_, _) => { if (!active) _ = ViewModel.SelectTabAsync(tab); };
            row.Children.Add(button);
            if (_tabs.Count > 1)
            {
                var close = new Button { Content = "×", CornerRadius = new CornerRadius(14) };
                ToolTipService.SetToolTip(close, "Закрыть вкладку");
                close.Click += (_, _) =>
                {
                    var index = _tabs.IndexOf(tab);
                    _tabs.RemoveAt(index);
                    if (active) _ = ViewModel.SelectTabAsync(_tabs[Math.Min(index, _tabs.Count - 1)]);
                    else RenderTabs();
                };
                row.Children.Add(close);
            }
            FolderTabs.Children.Add(row);
        }
    }
}
