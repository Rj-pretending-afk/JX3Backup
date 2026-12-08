using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace JX3ConfigSwitcher.Controls;

internal static class DependencyObjectTraversal
{
    public static DependencyObject? ParentOf(DependencyObject element)
    {
        if (element is Visual or Visual3D)
        {
            return VisualTreeHelper.GetParent(element);
        }

        if (element is ContentElement content)
        {
            return ContentOperations.GetParent(content)
                ?? (content as FrameworkContentElement)?.Parent
                ?? LogicalTreeHelper.GetParent(content);
        }

        return LogicalTreeHelper.GetParent(element);
    }
}
