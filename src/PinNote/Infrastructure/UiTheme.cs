using System.Windows;
using System.Windows.Media;
using PinNote.Core.Models;

namespace PinNote.Infrastructure;

internal static class UiTheme
{
    internal sealed record ThemeChoice(AppColorTheme? Value, string Name, Brush Accent);

    internal static IReadOnlyList<ThemeChoice> Choices { get; } =
    [
        new(AppColorTheme.Plum, "原版紫", Solid("#312442")),
        new(AppColorTheme.Blue, "海雾蓝", Solid("#183856")),
        new(AppColorTheme.Pine, "松林绿", Solid("#1F4037")),
        new(AppColorTheme.Clay, "陶土橙", Solid("#633724")),
        new(AppColorTheme.MistBlue, "雾白蓝", Solid("#455C6E")),
        new(AppColorTheme.Mint, "薄荷绿", Solid("#466354")),
        new(AppColorTheme.SilverMist, "银雾", Solid("#4B515B")),
        new(AppColorTheme.Glacier, "冰川青", Solid("#306476")),
        new(AppColorTheme.Olive, "灰橄榄", Solid("#566343")),
        new(AppColorTheme.PurpleInk, "紫墨", Solid("#5F4D72")),
        new(AppColorTheme.Rainbow, "虹光", Solid("#7954A0"))
    ];

    private static readonly IReadOnlyDictionary<AppColorTheme, ResourceDictionary> Palettes =
        new Dictionary<AppColorTheme, ResourceDictionary>
        {
            [AppColorTheme.Plum] = new() { Source = new Uri("/PinNote;component/Themes/Palette.xaml", UriKind.Relative) },
            [AppColorTheme.Blue] = CreatePalette("#ECF2F6", "#FAFCFE", "#DFE9F2", "#E4EBF1", "#D4E0E9",
                "#1A3044", "#4E6274", "#758B9C", "#183856", "#245782", "#1B456C", "#E7F0F8", "#D5E6F5",
                "#437CA9", "#3A5B75", "#28516F", "#B9DCFA", "#E4F1FF"),
            [AppColorTheme.Pine] = CreatePalette("#EDF2ED", "#FBFDF9", "#E9EAD7", "#E3EAE1", "#D2DED4",
                "#20352E", "#4B6258", "#778E81", "#1F4037", "#2C624D", "#255342", "#E7F0EA", "#D4E7DB",
                "#4C846B", "#3B5E50", "#2C594A", "#BEE6D1", "#E5F3E9"),
            [AppColorTheme.Clay] = CreatePalette("#F5EEE8", "#FFFCF7", "#F5E4D7", "#EFE5DE", "#E8DBD1",
                "#38291F", "#6B5347", "#987D6D", "#633724", "#814531", "#713A26", "#F7EAE3", "#F2DCD0",
                "#A75C42", "#784B36", "#794C36", "#F5CEB4", "#FFF0E5"),
            [AppColorTheme.MistBlue] = CreatePalette("#E4E6E8", "#ECEDEE", "#DEE4E8", "#DEE2E5", "#D3D8DC",
                "#29343D", "#46535D", "#74818A", "#455C6E", "#506778", "#384C5C", "#E2E7EB", "#D6DFE6",
                "#4A6479", "#E3E8ED", "#DDE4EA", "#516D83", "#30485B", lightTimer: true),
            [AppColorTheme.Mint] = CreatePalette("#E5E8E1", "#ECEEE8", "#DDE6D9", "#DDE3DA", "#D2DBD0",
                "#29362E", "#48584E", "#748277", "#466354", "#4E6B5B", "#3B5447", "#E2E9E0", "#D6E3D7",
                "#4B6958", "#E4ECE2", "#DDE8DD", "#527563", "#30493B", lightTimer: true),
            [AppColorTheme.SilverMist] = CreatePalette("#E6E7E8", "#EFF0F1", "#E0E2E5", "#DDDFE2", "#D1D3D7",
                "#282C31", "#4A4F56", "#777C84", "#4B515B", "#575D65", "#3C424B", "#E1E4E8", "#D7DBE1",
                "#535E6F", "#E7E9EC", "#E0E4E8", "#5E6876", "#343A43", lightTimer: true),
            [AppColorTheme.Glacier] = CreatePalette("#E2EAEC", "#EDF2F3", "#D5E4E9", "#D9E4E7", "#CBD9DE",
                "#24343B", "#425760", "#6A818A", "#306476", "#377488", "#275664", "#DCECEF", "#CFE3E8",
                "#437287", "#DFEDF0", "#D3E6EB", "#427487", "#254C5D", lightTimer: true),
            [AppColorTheme.Olive] = CreatePalette("#E6E8DD", "#EEF0E8", "#E2E6D6", "#DDE1D4", "#D0D7C5",
                "#2C3327", "#4B5742", "#77816A", "#566343", "#637251", "#485538", "#E3E9DB", "#D8E1CA",
                "#627451", "#E7ECDD", "#DDE6D2", "#667744", "#384729", lightTimer: true),
            [AppColorTheme.PurpleInk] = CreatePurpleInk(),
            [AppColorTheme.Rainbow] = CreateRainbow()
        };

    internal static IReadOnlyList<ThemeChoice> CardChoices { get; } =
    [
        new(null, "跟随背景", Brushes.Transparent),
        .. Choices.Select(choice => choice with
        {
            Accent = (Brush)Palettes[choice.Value!.Value]["TimerCardBrush"]
        })
    ];

    private static ResourceDictionary? _appliedPalette;
    private static readonly (string Resource, string Source)[] NoteCardBrushes =
    [
        ("NoteCardBrush", "NotePaperBrush"),
        ("NoteCardInkBrush", "TextPrimaryBrush"),
        ("NoteCardMutedInkBrush", "TextSecondaryBrush"),
        ("NoteCardBorderBrush", "BorderBrush")
    ];

    private static readonly string[] TimerBrushes =
    [
        "TimerCardBrush", "TimerInkBrush", "TimerMutedInkBrush", "TimerRingBrush", "TimerTrackBrush",
        "TimerInnerTrackBrush", "TimerButtonBrush", "TimerButtonHoverBrush", "TimerGroupButtonBrush",
        "TimerGroupButtonHoverBrush", "TimerAccentBrush", "TimerAccentHoverBrush", "TimerAccentInkBrush"
    ];

    private static readonly (string Resource, ResourceKey Brush)[] HighContrastBrushes =
    [
        ("TextPrimaryBrush", SystemColors.WindowTextBrushKey),
        ("TextSecondaryBrush", SystemColors.WindowTextBrushKey),
        ("CanvasBrush", SystemColors.WindowBrushKey),
        ("SurfaceBrush", SystemColors.WindowBrushKey),
        ("CardBrush", SystemColors.WindowBrushKey),
        ("SurfaceRaisedBrush", SystemColors.WindowBrushKey),
        ("NotePaperBrush", SystemColors.WindowBrushKey),
        ("NoteEditorBrush", SystemColors.WindowBrushKey),
        ("NoteEditorInkBrush", SystemColors.WindowTextBrushKey),
        ("NoteCardBrush", SystemColors.WindowBrushKey),
        ("NoteCardInkBrush", SystemColors.WindowTextBrushKey),
        ("NoteCardMutedInkBrush", SystemColors.WindowTextBrushKey),
        ("NoteCardBorderBrush", SystemColors.WindowTextBrushKey),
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
        ("DangerSurfaceBrush", SystemColors.WindowBrushKey),
        ("TodoIconSurfaceBrush", SystemColors.ControlBrushKey),
        ("TimerCardBrush", SystemColors.WindowBrushKey),
        ("TimerInkBrush", SystemColors.WindowTextBrushKey),
        ("TimerMutedInkBrush", SystemColors.WindowTextBrushKey),
        ("TimerRingBrush", SystemColors.HighlightBrushKey),
        ("TimerTrackBrush", SystemColors.ControlBrushKey),
        ("TimerInnerTrackBrush", SystemColors.ControlBrushKey),
        ("TimerButtonBrush", SystemColors.ControlBrushKey),
        ("TimerButtonHoverBrush", SystemColors.ControlBrushKey),
        ("TimerGroupButtonBrush", SystemColors.ControlBrushKey),
        ("TimerGroupButtonHoverBrush", SystemColors.ControlBrushKey),
        ("TimerAccentBrush", SystemColors.HighlightBrushKey),
        ("TimerAccentHoverBrush", SystemColors.HighlightBrushKey),
        ("TimerAccentInkBrush", SystemColors.HighlightTextBrushKey)
    ];

    internal static void Apply(ResourceDictionary resources, AppColorTheme theme, AppColorTheme? cardTheme)
    {
        var highContrast = SystemParameters.HighContrast;
        var defaultPalette = Palettes[AppColorTheme.Plum];
        var background = highContrast ? defaultPalette : Palettes.GetValueOrDefault(theme, defaultPalette);
        var cards = !highContrast && cardTheme is { } selected ? Palettes.GetValueOrDefault(selected, background) : background;
        var palette = new ResourceDictionary();
        palette.MergedDictionaries.Add(background);
        foreach (var key in TimerBrushes)
            palette[key] = cards[key];
        foreach (var (key, source) in NoteCardBrushes)
            palette[key] = cards[source];

        var merged = resources.MergedDictionaries;
        var index = _appliedPalette is null ? -1 : merged.IndexOf(_appliedPalette);
        if (index < 0)
            merged.Add(palette);
        else
            merged[index] = palette;
        _appliedPalette = palette;

        foreach (var (resource, systemBrush) in HighContrastBrushes)
        {
            if (highContrast &&
                System.Windows.Application.Current.TryFindResource(systemBrush) is Brush brush)
                resources[resource] = brush;
            else
                resources.Remove(resource);
        }
    }

    private static ResourceDictionary CreatePalette(string canvas, string card, string paper, string muted, string divider,
        string text, string secondary, string border, string accent, string accentHover, string accentPressed,
        string hover, string selected, string focus, string glow, string midtone, string ring, string timerInk,
        bool lightTimer = false)
    {
        var palette = new ResourceDictionary
        {
            ["SurfaceColor"] = ReadColor(canvas),
            ["CanvasBrush"] = Solid(canvas),
            ["SurfaceBrush"] = Solid(canvas),
            ["CardBrush"] = Solid(card),
            ["SurfaceRaisedBrush"] = Solid(card),
            ["NoteEditorBrush"] = Solid(card),
            ["NoteEditorInkBrush"] = Solid(text),
            ["NotePaperBrush"] = Solid(paper),
            ["MutedSurfaceBrush"] = Solid(muted),
            ["DividerBrush"] = Solid(divider),
            ["TextPrimaryBrush"] = Solid(text),
            ["TextSecondaryBrush"] = Solid(secondary),
            ["BorderBrush"] = Solid(border),
            ["PrimaryBrush"] = Solid(accent),
            ["PrimaryHoverBrush"] = Solid(accentHover),
            ["PrimaryPressBrush"] = Solid(accentPressed),
            ["HoverBrush"] = Solid(hover),
            ["SelectedBrush"] = Solid(selected),
            ["SelectedTextBrush"] = Solid(accent),
            ["FocusBrush"] = Solid(focus),
            ["DisabledBrush"] = Solid(muted),
            ["DisabledTextBrush"] = Solid(secondary),
            ["TodoIconSurfaceBrush"] = Solid(hover),
            ["TimerInkBrush"] = Solid(timerInk),
            ["TimerMutedInkBrush"] = Solid(timerInk, 0xEE),
            ["TimerRingBrush"] = Solid(ring),
            ["TimerTrackBrush"] = Solid(ring, 0x48),
            ["TimerInnerTrackBrush"] = Solid(ring, 0x32),
            ["TimerButtonBrush"] = Solid(lightTimer ? card : timerInk, lightTimer ? (byte)0xB3 : (byte)0x12),
            ["TimerButtonHoverBrush"] = Solid(lightTimer ? card : timerInk, lightTimer ? (byte)0xF2 : (byte)0x20),
            ["TimerGroupButtonBrush"] = Solid(lightTimer ? card : timerInk, lightTimer ? (byte)0xB3 : (byte)0x12),
            ["TimerGroupButtonHoverBrush"] = Solid(lightTimer ? card : timerInk, lightTimer ? (byte)0xF2 : (byte)0x20),
            ["TimerAccentBrush"] = Solid(lightTimer ? accent : ring),
            ["TimerAccentHoverBrush"] = Solid(lightTimer ? accentHover : timerInk),
            ["TimerAccentInkBrush"] = Solid(lightTimer ? "#FFFFFF" : accent)
        };
        var gradient = new RadialGradientBrush
        {
            Center = new Point(.75, .12),
            GradientOrigin = new Point(.83, .04),
            RadiusX = .92,
            RadiusY = 1.1,
            GradientStops = new GradientStopCollection
            {
                new(ReadColor(glow), 0),
                new(ReadColor(midtone), .55),
                new(ReadColor(lightTimer ? selected : accent), 1)
            }
        };
        gradient.Freeze();
        palette["TimerCardBrush"] = gradient;
        return palette;
    }

    private static ResourceDictionary CreatePurpleInk()
    {
        var palette = CreatePalette("#2B2832", "#363140", "#453D52", "#3F384A", "#50465C",
            "#E8E1EA", "#C2B4C9", "#82758E", "#5F4D72", "#6C5983", "#554467", "#483D55", "#4E415F",
            "#C5AECF", "#534562", "#443A55", "#CAADD9", "#EFE3F4");
        palette["SelectedTextBrush"] = Solid("#E0D0E6");
        palette["TimerAccentInkBrush"] = Solid("#302638");
        palette["WarningBrush"] = Solid("#DCB273");
        palette["WarningSurfaceBrush"] = Solid("#453827");
        palette["DangerBrush"] = Solid("#ECA29C");
        palette["DangerSurfaceBrush"] = Solid("#4A2E31");
        // The writing area keeps a paper tone so stored dark ink remains readable.
        palette["NoteEditorBrush"] = Solid("#C9C1CE");
        palette["NoteEditorInkBrush"] = Solid("#302638");
        palette.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/PinNote;component/Themes/DarkScrollBars.xaml", UriKind.Relative)
        });
        return palette;
    }

    private static ResourceDictionary CreateRainbow()
    {
        var palette = CreatePalette("#E8E8EA", "#F0F0F0", "#E6E0E9", "#E1E1E5", "#D6D4DB",
            "#2D2A38", "#514D5D", "#7D7788", "#524A67", "#625778", "#443B58", "#EAE6EF", "#E3DCEF",
            "#715D88", "#ECE2EF", "#E4DEEB", "#76638B", "#393143", lightTimer: true);
        var tint = RainbowGradient(["#EEDCE1", "#F2E4D3", "#E9ECD2", "#D6E9E3", "#D8E4F1", "#E7DCF1"]);
        palette["TimerCardBrush"] = tint;
        palette["NotePaperBrush"] = tint;
        palette["TimerRingBrush"] = RainbowGradient(["#AD5E71", "#A66B48", "#818242", "#477E66", "#4F739F", "#7954A0"]);
        return palette;
    }

    private static LinearGradientBrush RainbowGradient(string[] stops)
    {
        var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (var index = 0; index < stops.Length; index++)
            gradient.GradientStops.Add(new GradientStop(ReadColor(stops[index]), (double)index / (stops.Length - 1)));
        gradient.Freeze();
        return gradient;
    }

    private static Color ReadColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static SolidColorBrush Solid(string hex, byte opacity = 255)
    {
        var color = ReadColor(hex);
        color.A = opacity;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
