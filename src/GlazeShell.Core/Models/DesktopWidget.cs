namespace GlazeShell.Core.Models;

public enum WidgetKind
{
    Clock, Photo, Calendar, Weather, Note, Tasks, Music, SystemStats, Battery, Timer, Launcher, Countdown
}

public enum WidgetFinish { Crystal, Glass, Frameless, Solid }

public sealed record DesktopWidget
{
    public WidgetKind Kind { get; init; }
    public WidgetFinish Finish { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; } = 300;
    public double Height { get; init; } = 190;
    public double Radius { get; init; } = 22;
    public double Opacity { get; init; } = 70;
    public int Tint { get; init; }
    public bool DarkText { get; init; }
    public bool Locked { get; init; }
    public bool Snap { get; init; } = true;
    public string Content { get; init; } = "";
    public string Monitor { get; init; } = "";
    public int Mode { get; init; }
    public int Minutes { get; init; } = 25;
    public DateTime Date { get; init; } = DateTime.Today.AddDays(30);

    public DesktopWidget Fit(double width, double height, bool align = false)
    {
        double Round(double n) => align && Snap ? Math.Round(n / 16) * 16 : n;
        var w = Math.Min(Math.Max(0, width), Math.Clamp(Width, 160, 960));
        var h = Math.Min(Math.Max(0, height), Math.Clamp(Height, 110, 960));
        return this with
        {
            Width = w, Height = h,
            X = Math.Clamp(Round(X), 0, Math.Max(0, width - w)),
            Y = Math.Clamp(Round(Y), 0, Math.Max(0, height - h)),
            Radius = Math.Clamp(Radius, 0, 64), Opacity = Math.Clamp(Opacity, 5, 100),
            Tint = Math.Clamp(Tint, 0, 3), Mode = Math.Clamp(Mode, 0, 2),
            Minutes = Math.Clamp(Minutes, 1, 1440),
            Content = Content ?? "", Monitor = Monitor ?? ""
        };
    }
}
