namespace GlazeShell.Core.Models;

public sealed record DockFinish(int Radius = 22, int Highlight = 0, int Shadow = 0, int Saturation = 100, bool Blur = true)
{
    public DockFinish Normalize() => new(Math.Clamp(Radius, 0, 40), Math.Clamp(Highlight, 0, 100),
        Math.Clamp(Shadow, 0, 12), Math.Clamp(Saturation, 0, 200), Blur);
}
