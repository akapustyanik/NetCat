using System.Windows;
using System.Windows.Media;
using NetCat.Core;
namespace NetCat.UI;
public static class Theme
{
    public static void Apply(string baseHex, string accentHex) =>
        Apply(new AppSettings { BaseColor = baseHex, AccentColor = accentHex });

    public static void Apply(AppSettings settings)
    {
        if (Application.Current == null) return;
        var scale = double.IsFinite(settings.InterfaceScale) ? Math.Clamp(settings.InterfaceScale, .7, 1.3) : 1;
        if (Application.Current.Resources["InterfaceScaleTransform"] is not ScaleTransform current ||
            current.ScaleX != scale || current.ScaleY != scale)
        {
            Application.Current.Resources["InterfaceScaleTransform"] = new ScaleTransform(scale, scale);
            WindowFrame.UpdateScale(scale);
        }
        ApplyPalette(settings, settings.PanelBrightness);
    }

    internal static void ApplyPalette(AppSettings settings, double panelBrightness)
    {
        if (Application.Current is not { } app) return;
        var palette = ThemePalette.Create(settings, panelBrightness);
        void SetBrush(object key, Color color)
        {
            if (app.Resources[key] is SolidColorBrush existing && existing.Color == color) return;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            app.Resources[key] = brush;
        }
        void Set(string key, ThemeColor color) => SetBrush(key, Color.FromRgb(color.R, color.G, color.B));
        Set("BaseBrush", palette.Base); Set("PanelBrush", palette.Panel);
        Set("RaisedBrush", palette.Raised); Set("TextBrush", palette.Text);
        Set("MutedBrush", palette.Muted); Set("LineBrush", palette.Line);
        Set("AccentBrush", palette.Accent); Set("AccentForegroundBrush", palette.AccentForeground);
        Set("AccentSoftBrush", palette.AccentSoft); Set("AccentTextBrush", palette.AccentText);
        Set("DangerBrush", palette.Danger);
        Set("HairlineBrush", settings.HighContrastText ? palette.Line : palette.Panel.Mix(palette.Text, .115));
        SetBrush("ChromeHoverBrush", Color.FromArgb(25, palette.Text.R, palette.Text.G, palette.Text.B));
        Set("PendingBrush", palette.Text.R == 0 ? new ThemeColor(148, 79, 0) : new ThemeColor(255, 188, 86));
        SetBrush("UpdateFillBrush", Color.FromArgb(61, palette.Accent.R, palette.Accent.G, palette.Accent.B));
        SetBrush(SystemColors.HighlightBrushKey, Color.FromRgb(palette.Accent.R, palette.Accent.G, palette.Accent.B));
        SetBrush(SystemColors.HighlightTextBrushKey, Color.FromRgb(palette.AccentText.R, palette.AccentText.G, palette.AccentText.B));
        SetBrush(SystemColors.WindowBrushKey, Color.FromRgb(palette.Panel.R, palette.Panel.G, palette.Panel.B));
        SetBrush(SystemColors.WindowTextBrushKey, Color.FromRgb(palette.Text.R, palette.Text.G, palette.Text.B));
    }
}
