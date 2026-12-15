using System.Windows;
using System.Windows.Media;

namespace KoExplorer.Services;

public static class ThemeService
{
    private static readonly Dictionary<string, string> DarkColors = new()
    {
        ["WindowBackgroundBrush"] = "#151920",
        ["PanelBackgroundBrush"] = "#1C212A",
        ["MenuBackgroundBrush"] = "#181D25",
        ["ToolBarBackgroundBrush"] = "#1B2029",
        ["StatusBarBackgroundBrush"] = "#181D25",
        ["BorderBrush"] = "#343D4A",
        ["SplitterBrush"] = "#343D4A",
        ["ThumbnailBackgroundBrush"] = "#262D38",
        ["ThumbnailBorderBrush"] = "#3C4655",
        ["ThumbnailSelectedBrush"] = "#70B8F5",
        ["TextPrimaryBrush"] = "#E8EDF5",
        ["SecondaryTextBrush"] = "#A2AEBE",
        ["InputBackgroundBrush"] = "#252D38",
        ["HeaderBackgroundBrush"] = "#222933",
        ["IconBrush"] = "#C0CAD7",
        ["AccentIconBrush"] = "#80C3FF",
        ["SelectedControlBrush"] = "#344B64",
        ["HoverBrush"] = "#2A3441",
        ["ScrollThumbBrush"] = "#687789",
        ["CheckBoxBorderBrush"] = "#748397",
        ["CheckBoxFillBrush"] = "#252D38",
        ["FolderIconBrush"] = "#D5A45F",
        ["CheckMarkBrush"] = "#15212E"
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
            [SystemColors.WindowBrushKey] = "#1C212A",
            [SystemColors.WindowTextBrushKey] = "#E8EDF5",
            [SystemColors.ControlBrushKey] = "#252D38",
            [SystemColors.ControlTextBrushKey] = "#E8EDF5",
            [SystemColors.MenuBrushKey] = "#252D38",
            [SystemColors.MenuTextBrushKey] = "#E8EDF5",
            [SystemColors.HighlightBrushKey] = "#344B64",
            [SystemColors.HighlightTextBrushKey] = "#F4F8FF",
            [SystemColors.InactiveSelectionHighlightBrushKey] = "#303D4D",
            [SystemColors.InactiveSelectionHighlightTextBrushKey] = "#E8EDF5"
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
