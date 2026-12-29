using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Rune.Engine;
using Windows.Foundation;

namespace Rune.Controls;

public sealed partial class PdfViewer
{
    private Pointer? _middlePanPointer;
    private Point _middlePanLastPoint;
    private double _middlePanHorizontalOffset;
    private double _middlePanVerticalOffset;
    private bool _middleMouseDragScroll = true;

    /// <summary>Grab the page with the middle mouse button, in any tool mode.</summary>
    public bool MiddleMouseDragScroll
    {
        get => _middleMouseDragScroll;
        set
        {
            _middleMouseDragScroll = value;
            if (!value)
            {
                EndMiddleMousePan();
            }
        }
    }

    private bool TryBeginMiddleMousePan(PointerRoutedEventArgs e)
    {
        if (_middlePanPointer is not null)
        {
            // Other button presses or contacts cannot claim a drag in flight.
            e.Handled = true;
            return true;
        }

        if (!MiddleMouseDragScroll || _document is null || _gestureOwned || _manipulating ||
            e.Pointer.PointerDeviceType != PointerDeviceType.Mouse)
        {
            return false;
        }

        var point = e.GetCurrentPoint(Scroller);
        if (!point.Properties.IsMiddleButtonPressed || point.Properties.IsLeftButtonPressed ||
            point.Properties.IsRightButtonPressed || !Canvas.CapturePointer(e.Pointer))
        {
            return false;
        }

        _middlePanPointer = e.Pointer;
        _middlePanLastPoint = point.Position;
        _middlePanHorizontalOffset = Scroller.HorizontalOffset;
        _middlePanVerticalOffset = Scroller.VerticalOffset;
        _pointerOverLink = false;
        if (UpdateStampHover(null))
        {
            Canvas.Invalidate();
        }

        // Do not disable the ScrollViewer's scroll modes. Unlike an exclusive
        // annotation contact this gesture intentionally changes its offsets.
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
        e.Handled = true;
        return true;
    }

    private bool TryUpdateMiddleMousePan(PointerRoutedEventArgs e)
    {
        if (_middlePanPointer is not { } pointer)
        {
            return false;
        }

        if (e.Pointer.PointerId == pointer.PointerId)
        {
            var point = e.GetCurrentPoint(Scroller);
            if (!point.Properties.IsMiddleButtonPressed)
            {
                // With a second mouse button held WinUI can report the middle
                // release as a move instead of a separate PointerReleased.
                EndMiddleMousePan();
            }
            else
            {
                // Use viewport coordinates, not canvas coordinates: the
                // canvas itself moves during a drag. Accumulate our own target
                // because ViewChanged and its reported offset can lag input.
                _middlePanHorizontalOffset = MousePan.NextOffset(
                    _middlePanHorizontalOffset, point.Position.X - _middlePanLastPoint.X, Scroller.ScrollableWidth);
                _middlePanVerticalOffset = MousePan.NextOffset(
                    _middlePanVerticalOffset, point.Position.Y - _middlePanLastPoint.Y, Scroller.ScrollableHeight);
                _middlePanLastPoint = point.Position;
                Scroller.ChangeView(_middlePanHorizontalOffset, _middlePanVerticalOffset, null, disableAnimation: true);
            }
        }
        e.Handled = true;
        return true;
    }

    private bool TryEndMiddleMousePan(PointerRoutedEventArgs e, bool cancelled)
    {
        if (_middlePanPointer is not { } pointer)
        {
            return false;
        }

        if (e.Pointer.PointerId == pointer.PointerId &&
            (cancelled || !e.GetCurrentPoint(Scroller).Properties.IsMiddleButtonPressed))
        {
            EndMiddleMousePan();
        }
        e.Handled = true;
        return true;
    }

    private void EndMiddleMousePan()
    {
        if (_middlePanPointer is not { } pointer)
        {
            return;
        }

        // Clear ownership before releasing; that may synchronously raise
        // PointerCaptureLost. Restore the armed tool's normal cursor.
        _middlePanPointer = null;
        _pointerOverLink = false;
        Canvas.ReleasePointerCapture(pointer);
        ProtectedCursor = InputSystemCursor.Create(CursorFor(_activeTool));
    }
}
