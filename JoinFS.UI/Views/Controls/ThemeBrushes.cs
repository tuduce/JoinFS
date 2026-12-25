using Avalonia.Controls;
using Avalonia.Media;

namespace JoinFS.UI.Views.Controls;

/// <summary>The tokens of Styles/Tokens.axaml for controls that draw themselves.</summary>
internal static class ThemeBrushes
{
    /// <summary>The brush as it is in the control's theme now. Ask at each drawing, and redraw when the theme changes.</summary>
    public static IBrush ThemeBrush(this Control control, string key) =>
        control.TryFindResource(key, control.ActualThemeVariant, out object? value) && value is IBrush brush ? brush : Brushes.Gray;
}
