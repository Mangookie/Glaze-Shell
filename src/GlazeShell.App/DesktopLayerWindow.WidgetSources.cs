using System.Text.Json;
using GlazeShell.Windows.SystemStatus;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage;
using Windows.System.Diagnostics;

namespace GlazeShell.App;

public sealed partial class DesktopLayerWindow
{
    private static readonly HttpClient WeatherClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 512000
    };

    private static async void UpdateWeather(Tile tile, TextBlock detail)
    {
        if (tile.Busy) return;
        tile.Busy = true;
        try
        {
            var name = Uri.EscapeDataString(tile.Settings.Content.Trim());
            using var location = JsonDocument.Parse(await WeatherClient.GetStringAsync(
                new Uri($"https://geocoding-api.open-meteo.com/v1/search?name={name}&count=1&language=ru")));
            if (tile.Removed) return;
            if (!location.RootElement.TryGetProperty("results", out var matches) || matches.GetArrayLength() == 0)
            {
                detail.Text = "Город не найден";
                return;
            }
            var lat = matches[0].GetProperty("latitude").GetDouble();
            var lon = matches[0].GetProperty("longitude").GetDouble();
            var url = FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m&daily=temperature_2m_max,temperature_2m_min&forecast_days=2&timezone=auto");
            using var forecast = JsonDocument.Parse(await WeatherClient.GetStringAsync(new Uri(url)));
            if (tile.Removed) return;
            var current = forecast.RootElement.GetProperty("current").GetProperty("temperature_2m").GetDouble();
            var daily = forecast.RootElement.GetProperty("daily");
            var min = daily.GetProperty("temperature_2m_min")[1].GetDouble();
            var max = daily.GetProperty("temperature_2m_max")[1].GetDouble();
            detail.Text = $"{current:F0} °C\nЗавтра {min:F0}…{max:F0} °C\nOpen-Meteo";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!tile.Removed) detail.Text = "Прогноз недоступен · Open-Meteo";
        }
        finally { tile.Busy = false; }
    }

    private static async void UpdateStats(Tile tile, TextBlock headline, TextBlock detail)
    {
        if (tile.Busy) return;
        tile.Busy = true;
        try
        {
            var cpu = SystemStatusProvider.GetCpuUsage();
            var info = await Task.Run(() =>
            {
                var report = SystemDiagnosticInfo.GetForCurrentSystem().MemoryUsage.GetReport();
                var memory = 100 - 100d * report.AvailableSizeInBytes / report.TotalPhysicalSizeInBytes;
                var drive = new DriveInfo(Environment.SystemDirectory[..3]);
                var disk = 100 - 100d * drive.AvailableFreeSpace / drive.TotalSize;
                var online = SystemStatusProvider.IsNetworkAvailable();
                return (memory, disk, online);
            });
            if (tile.Removed) return;
            headline.Text = $"CPU {cpu:F0} % · RAM {info.memory:F0} %";
            detail.Text = $"Диск {info.disk:F0} % · " + (info.online ? "В сети" : "Нет сети");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!tile.Removed) detail.Text = "Статистика недоступна";
        }
        finally { tile.Busy = false; }
    }

    private readonly Dictionary<(string Path, int Width, DateTime Changed), WeakReference<BitmapImage>> _widgetPhotos = [];

    private async void LoadPhoto(Tile tile, Image image, string path, TextBlock title, TextBlock detail)
    {
        if (tile.Busy) return;
        tile.Busy = true;
        try
        {
            if (!System.IO.Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
                throw new IOException();
            var width = tile.Preview ? 420 : (int)(tile.Settings.Width * (Secondary(tile.Settings)?.ScaleFactor ?? Root.XamlRoot?.RasterizationScale ?? 1));
            var changed = await Task.Run(() => File.GetLastWriteTimeUtc(path));
            if (tile.Removed) return;
            var key = (path, width, changed);
            if (!_widgetPhotos.TryGetValue(key, out var weak) || !weak.TryGetTarget(out var bitmap))
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                using var stream = await file.OpenReadAsync();
                if (tile.Removed) return;
                bitmap = new BitmapImage { DecodePixelWidth = width };
                await bitmap.SetSourceAsync(stream);
                if (tile.Removed) return;
                if (_widgetPhotos.Count >= 64) _widgetPhotos.Clear();
                _widgetPhotos[key] = new(bitmap);
            }
            title.Visibility = detail.Visibility = Visibility.Collapsed;
            image.Source = bitmap;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!tile.Removed && image.Source is null) detail.Text = "Снимок недоступен";
        }
        finally { tile.Busy = false; }
    }

    private static void MusicView(Tile tile, StackPanel stack, TextBlock title, TextBlock artist)
    {
        var cover = new Image { Width = 70, Height = 70, Visibility = Visibility.Collapsed };
        stack.Children.Insert(0, cover);
        var buttons = Row();
        GlobalSystemMediaTransportControlsSessionManager? manager = null;
        string? track = null;
        async void Command(int action)
        {
            try
            {
                if (manager?.GetCurrentSession() is not { } session) return;
                if (action < 0) await session.TrySkipPreviousAsync();
                else if (action > 0) await session.TrySkipNextAsync();
                else await session.TryTogglePlayPauseAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!tile.Removed) artist.Text = "Команда недоступна";
            }
        }
        buttons.Children.Add(ControlButton(tile.Settings, "⏮", () => Command(-1)));
        buttons.Children.Add(ControlButton(tile.Settings, "▶ / Ⅱ", () => Command(0)));
        buttons.Children.Add(ControlButton(tile.Settings, "⏭", () => Command(1)));
        stack.Children.Add(buttons);
        tile.Interval = 5;
        tile.Refresh = async () =>
        {
            if (tile.Busy) return;
            tile.Busy = true;
            try
            {
                manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                if (tile.Removed) return;
                if (manager.GetCurrentSession() is not { } session)
                {
                    title.Text = "Нет воспроизведения";
                    artist.Text = "";
                    track = null;
                    cover.Visibility = Visibility.Collapsed;
                    return;
                }
                var data = await session.TryGetMediaPropertiesAsync();
                if (tile.Removed || track == data.Title + "|" + data.Artist) return;
                track = data.Title + "|" + data.Artist;
                title.Text = data.Title;
                artist.Text = data.Artist;
                cover.Visibility = Visibility.Collapsed;
                if (data.Thumbnail is null) return;
                using var stream = await data.Thumbnail.OpenReadAsync();
                var bitmap = new BitmapImage { DecodePixelWidth = 160 };
                await bitmap.SetSourceAsync(stream);
                if (tile.Removed) return;
                cover.Source = bitmap;
                cover.Visibility = Visibility.Visible;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!tile.Removed) artist.Text = "Медиаданные недоступны";
            }
            finally { tile.Busy = false; }
        };
    }
}
