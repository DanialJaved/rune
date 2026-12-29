using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Rune;

public sealed partial class MainWindow
{
    private bool _tabsReachTopEdge;

    private void UpdateTabEdgeHitArea()
    {
        bool maximized = AppWindow.Presenter is OverlappedPresenter
        {
            State: OverlappedPresenterState.Maximized,
        };
        if (maximized == _tabsReachTopEdge)
        {
            return;
        }

        _tabsReachTopEdge = maximized;

        // WinUI's stock TabViewHeaderPadding is 0,8,0,0 DIP. The top strip is
        // normally empty (room to resize a restored window), but in a maximized
        // window it must be part of the interactive tab. Remove the padding
        // there and use the existing touch-target height for the tab itself so
        // the titlebar doesn't shrink. The footer remains the drag region.
        if (maximized)
        {
            Tabs.Padding = new Thickness(0);
        }
        else
        {
            Tabs.ClearValue(Control.PaddingProperty);
        }

        foreach (var item in Tabs.TabItems.OfType<TabViewItem>())
        {
            UpdateTabHeightForEdgeHitArea(item);
        }
    }

    private void UpdateTabHeightForEdgeHitArea(TabViewItem tab)
    {
        if (_tabsReachTopEdge)
        {
            tab.MinHeight = (double)Application.Current.Resources["TouchTargetMin"];
        }
        else
        {
            tab.ClearValue(FrameworkElement.MinHeightProperty);
        }
    }
}