using System.Windows;
using System.Windows.Media;

namespace KoExplorer.Services;

public static class ThemeService
{
    private static readonly Dictionary<string, string> DarkColors = new()
    {
        ["WindowBackgroundBrush"] = "#181A1D",
        ["PanelBackgroundBrush"] = "#22252A",
        ["MenuBackgroundBrush"] = "#25282D",
        ["ToolBarBackgroundBrush"] = "#25282D",
        ["StatusBarBackgroundBrush"] = "#202328",
        ["BorderBrush"] = "#454A53",
        ["SplitterBrush"] = "#555B66",
        ["ThumbnailBackgroundBrush"] = "#2D3138",
        ["ThumbnailBorderBrush"] = "#505762",
        ["ThumbnailSelectedBrush"] = "#70B8F5",
        ["TextPrimaryBrush"] = "#F1F2F4",
        ["SecondaryTextBrush"] = "#B9C0CA",
        ["InputBackgroundBrush"] = "#30343A",
        ["HeaderBackgroundBrush"] = "#30343A",
        ["IconBrush"] = "#E0E4EA",
        ["AccentIconBrush"] = "#80C3FF",
        ["SelectedControlBrush"] = "#3D5266"
    };

    public static void Apply(bool dark)
    {
        var resources = Application.Current.Resources;
        foreach (var (key, color) in DarkColors)
        {
            if (dark)
                resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            else
                resources.Remove(key);
        }

        var systemColors = new Dictionary<ResourceKey, string>
        {
            [SystemColors.WindowBrushKey] = "#22252A",
            [SystemColors.WindowTextBrushKey] = "#F1F2F4",
            [SystemColors.ControlBrushKey] = "#30343A",
            [SystemColors.ControlTextBrushKey] = "#F1F2F4",
            [SystemColors.MenuBrushKey] = "#30343A",
            [SystemColors.MenuTextBrushKey] = "#F1F2F4"
        };
        foreach (var (key, color) in systemColors)
        {
            if (dark)
                resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            else
                resources.Remove(key);
        }
    }
}
