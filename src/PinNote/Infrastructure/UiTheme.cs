using System.Windows;
using System.Windows.Media;

namespace PinNote.Infrastructure;

internal static class UiTheme
{
    private static readonly (string Resource, ResourceKey Brush)[] HighContrastBrushes =
    [
        ("TextPrimaryBrush", SystemColors.WindowTextBrushKey),
        ("TextSecondaryBrush", SystemColors.WindowTextBrushKey),
        ("CanvasBrush", SystemColors.WindowBrushKey),
        ("SurfaceBrush", SystemColors.WindowBrushKey),
        ("CardBrush", SystemColors.WindowBrushKey),
        ("SurfaceRaisedBrush", SystemColors.WindowBrushKey),
        ("NotePaperBrush", SystemColors.WindowBrushKey),
        ("MutedSurfaceBrush", SystemColors.ControlBrushKey),
        ("DividerBrush", SystemColors.WindowTextBrushKey),
        ("BorderBrush", SystemColors.WindowTextBrushKey),
        ("PrimaryBrush", SystemColors.HighlightBrushKey),
        ("PrimaryHoverBrush", SystemColors.HighlightBrushKey),
        ("PrimaryPressBrush", SystemColors.HighlightBrushKey),
        ("OnPrimaryBrush", SystemColors.HighlightTextBrushKey),
        ("HoverBrush", SystemColors.ControlBrushKey),
        ("SelectedBrush", SystemColors.HighlightBrushKey),
        ("SelectedTextBrush", SystemColors.HighlightTextBrushKey),
        ("FocusBrush", SystemColors.HotTrackBrushKey),
        ("DisabledBrush", SystemColors.ControlBrushKey),
        ("DisabledTextBrush", SystemColors.GrayTextBrushKey),
        ("WarningBrush", SystemColors.WindowTextBrushKey),
        ("WarningSurfaceBrush", SystemColors.WindowBrushKey),
        ("DangerBrush", SystemColors.WindowTextBrushKey),
        ("DangerSurfaceBrush", SystemColors.WindowBrushKey)
    ];

    internal static void ApplyContrast(ResourceDictionary resources)
    {
        foreach (var (resource, systemBrush) in HighContrastBrushes)
        {
            if (SystemParameters.HighContrast &&
                System.Windows.Application.Current.TryFindResource(systemBrush) is Brush brush)
                resources[resource] = brush;
            else
                resources.Remove(resource);
        }
    }
}
