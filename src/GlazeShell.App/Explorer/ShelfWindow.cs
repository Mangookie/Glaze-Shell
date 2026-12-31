using System.Collections.ObjectModel;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Streams;

namespace GlazeShell.App;

internal sealed partial class ShelfWindow : Window
{
    private sealed record Entry(string Label, IStorageItem? File = null, RandomAccessStreamReference? Image = null, bool Pinned = false)
    {
        public Guid Id { get; } = Guid.NewGuid();
        public long Added { get; init; } = Environment.TickCount64;
        public override string ToString() => (Pinned ? "★  " : "") + Label;
    }

    private static ShelfWindow? _current;
    private readonly ObservableCollection<Entry> _items = [];
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Multiple, CanDragItems = true };
    private readonly TextBlock _message = new() { Text = "Перетащите файлы, ссылку или текст. Закрытие окна очищает полку.", TextWrapping = TextWrapping.Wrap };

    private ShelfWindow()
    {
        Title = "Glaze Shelf";
        var root = new Grid { Padding = new Thickness(18), RowSpacing = 12, AllowDrop = true,
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["GlazeBackgroundBrush"] };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var header = new StackPanel { Spacing = 8 };
        header.Children.Add(_message);
        var expiry = new ComboBox { Header = "Очистка незакреплённых", ItemsSource = new List<string>
            { "При закрытии", "Через 5 минут", "Через 30 минут", "Через час" }, SelectedIndex = 0 };
        var cleanup = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        cleanup.Tick += (_, _) =>
        {
            var minutes = expiry.SelectedIndex switch { 1 => 5, 2 => 30, 3 => 60, _ => 0 };
            if (minutes == 0) return;
            foreach (var item in _items.Where(i => !i.Pinned && Environment.TickCount64 - i.Added >= minutes * 60000L).ToArray())
                _items.Remove(item);
        };
        expiry.SelectionChanged += (_, _) =>
        {
            if (expiry.SelectedIndex > 0) cleanup.StartManaged();
            else cleanup.StopManaged();
        };
        header.Children.Add(expiry);
        root.Children.Add(header);
        Grid.SetRow(_list, 1);
        _list.ItemsSource = _items;
        _list.DragItemsStarting += (_, e) =>
        {
            e.Data.RequestedOperation = DataPackageOperation.Copy;
            Fill(e.Data, e.Items.Cast<Entry>().ToList());
        };
        root.Children.Add(_list);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        Grid.SetRow(actions, 2);
        root.Children.Add(actions);
        void Action(string label, RoutedEventHandler handler)
        {
            var button = new Button { Content = label, CornerRadius = new CornerRadius(12) };
            button.Click += handler;
            actions.Children.Add(button);
        }
        Action("Вставить", async (_, _) =>
        {
            try { await AcceptAsync(Clipboard.GetContent()); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { _message.Text = "Буфер недоступен"; }
        });
        Action("Копировать", (_, _) =>
        {
            if (_list.SelectedItems.Count == 0) return;
            var data = new DataPackage();
            Fill(data, _list.SelectedItems.Cast<Entry>().ToList());
            try { Clipboard.SetContent(data); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { _message.Text = "Буфер недоступен"; }
        });
        Action("Убрать", (_, _) =>
        {
            foreach (var item in _list.SelectedItems.Cast<Entry>().ToArray()) _items.Remove(item);
        });
        Action("★ Закрепить / снять", (_, _) =>
        {
            foreach (var item in _list.SelectedItems.Cast<Entry>().ToArray())
                _items[_items.IndexOf(item)] = item with { Pinned = !item.Pinned, Added = Environment.TickCount64 };
        });
        Action("Очистить", (_, _) =>
        {
            foreach (var item in _items.Where(i => !i.Pinned).ToArray()) _items.Remove(item);
        });
        root.DragOver += (_, e) => e.AcceptedOperation = DataPackageOperation.Copy;
        root.Drop += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            try { await AcceptAsync(e.DataView); }
            finally { deferral.Complete(); }
        };
        Content = root;
        Closed += (_, _) =>
        {
            cleanup.StopManaged();
            _items.Clear();
            _current = null;
        };
        AuroraWindowPlacement.Center(this, 720, 460);
    }

    internal static void CloseShelf() => _current?.Close();

    internal static ShelfWindow ShowShelf()
    {
        var shelf = _current ??= new ShelfWindow();
        shelf.Activate();
        return shelf;
    }

    internal static async void AddPath(string path)
    {
        var shelf = ShowShelf();
        try
        {
            IStorageItem file = Directory.Exists(path) ? await StorageFolder.GetFolderFromPathAsync(path) :
                await StorageFile.GetFileFromPathAsync(path);
            shelf.Add(new(path, file));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { shelf._message.Text = "Объект недоступен"; }
    }

    private void Add(Entry entry)
    {
        if (_items.Count < 64) _items.Add(entry);
        else _message.Text = "На полке уже 64 объекта";
    }

    private async Task AcceptAsync(DataPackageView data)
    {
        try
        {
            if (data.Contains(StandardDataFormats.StorageItems))
            {
                foreach (var file in await data.GetStorageItemsAsync()) Add(new(file.Path, file));
            }
            else if (data.Contains(StandardDataFormats.Bitmap)) Add(new("Изображение", Image: await data.GetBitmapAsync()));
            else if (data.Contains(StandardDataFormats.WebLink)) Add(new((await data.GetWebLinkAsync()).AbsoluteUri));
            else if (data.Contains(StandardDataFormats.Text)) Add(new(await data.GetTextAsync()));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _message.Text = "Не удалось получить данные"; }
    }

    private static void Fill(DataPackage data, List<Entry> items)
    {
        var files = items.Select(item => item.File).OfType<IStorageItem>().ToArray();
        if (files.Length > 0) data.SetStorageItems(files, true);
        if (items.FirstOrDefault(item => item.Image != null)?.Image is { } image) data.SetBitmap(image);
        var lines = items.Where(item => item.File == null && item.Image == null).Select(item => item.Label);
        var text = string.Join(Environment.NewLine, lines);
        if (text.Length > 0) data.SetText(text);
        if (items.Count == 1 && Uri.TryCreate(text, UriKind.Absolute, out var link) && link.Scheme is "http" or "https")
            data.SetWebLink(link);
    }
}
