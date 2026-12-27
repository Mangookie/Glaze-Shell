using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using IconPath = Microsoft.UI.Xaml.Shapes.Path;

namespace GlazeShell.App.Presentation;

public sealed class AuroraIcon : DependencyObject
{
    private AuroraIcon() { }

    public static readonly DependencyProperty OutlineProperty =
        DependencyProperty.RegisterAttached("Outline", typeof(string), typeof(AuroraIcon),
            new PropertyMetadata(null, OnOutlineChanged));

    public static string GetOutline(DependencyObject target) => (string)target.GetValue(OutlineProperty);

    public static void SetOutline(DependencyObject target, string value) => target.SetValue(OutlineProperty, value);

    private static void OnOutlineChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is IconPath path)
            path.Data = args.NewValue is string outline
                ? (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), outline)
                : null;
    }
}
