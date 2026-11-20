using Microsoft.UI.Xaml;

namespace Screenshots.App.Converters;

/// <summary>x:Bind helpers for the breadcrumb's template.</summary>
public static class PathCrumbView
{
    /// <summary>Visible for a part that is not selectable (the template shows it in the secondary colour).</summary>
    public static Visibility NotSelectable(bool isSelectable) => isSelectable ? Visibility.Collapsed : Visibility.Visible;
}
