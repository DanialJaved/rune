using System.Numerics;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rune.Engine;
using Windows.Foundation;
using Windows.UI;

namespace Rune.Controls;

public sealed partial class PdfViewer
{
    // WinUI's VirtualSurfaceImageSource may report a visible region clamped
    // to the original window bounds (microsoft/Win2D#983). Rune already uses
    // the live ScrollViewer size for its tile list, so compensating there
    // cannot make the platform draw the missing region. If we observe a
    // materially clipped region, paint just those bands onto a bounded,
    // viewport-sized shared-device CanvasControl instead.
    private DipRect? _reportedVirtualViewport;
    private CanvasControl? _viewportFallback;

    private void ObserveVirtualViewport(Rect visibleRegion)
    {
        _reportedVirtualViewport = new DipRect(visibleRegion.X, visibleRegion.Y,
            visibleRegion.Width, visibleRegion.Height);
        RefreshViewportFallback(allowCreate: true);
    }

    private IReadOnlyList<DipRect> MissingViewportBands()
    {
        if (_layout is null || _document is null || _reportedVirtualViewport is not { } reported)
            return [];

        double factor = Scroller.ZoomFactor;
        var viewport = ViewportCoverage.ContentViewport(
            Scroller.HorizontalOffset, Scroller.VerticalOffset,
            Scroller.ViewportWidth, Scroller.ViewportHeight,
            factor, _layout.TotalWidth, _layout.TotalHeight);
        return ViewportCoverage.MissingBands(viewport, reported, tolerance: 2 / factor);
    }

    private void RefreshViewportFallback(bool allowCreate = false)
    {
        if (_viewportFallback is null && (!allowCreate || Math.Abs(Scroller.ZoomFactor - 1f) > 0.001f))
            return;

        if (MissingViewportBands().Count == 0)
        {
            if (_viewportFallback is not null)
            {
                // On an authoritative native observation release the surface
                // immediately. A scroll/resize can briefly precede that event.
                if (allowCreate)
                    ReleaseViewportFallback(clearObservation: false);
                else
                    _viewportFallback.Visibility = Visibility.Collapsed;
            }
            return;
        }

        if (_viewportFallback is null && allowCreate && Scroller.Parent is Grid root)
        {
            _viewportFallback = new CanvasControl
            {
                CustomDevice = Canvas.Device,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false,
                ClearColor = Color.FromArgb(0, 0, 0, 0),
            };
            _viewportFallback.Draw += DrawViewportFallback;
            // Directly above the scroll viewport, beneath editors, cursors,
            // and other adorners; never intercept scrolling or input.
            root.Children.Insert(root.Children.IndexOf(Scroller) + 1, _viewportFallback);
            DebugLog("VIEWPORT FALLBACK: native visible region is clipped");
        }

        if (_viewportFallback is { } fallback)
        {
            double width = Scroller.ViewportWidth;
            double height = Scroller.ViewportHeight;
            if (width <= 0 || height <= 0)
            {
                fallback.Visibility = Visibility.Collapsed;
                return;
            }
            if (fallback.Width != width)
                fallback.Width = width;
            if (fallback.Height != height)
                fallback.Height = height;
            fallback.Visibility = Visibility.Visible;
            fallback.Invalidate();
        }
    }

    private void DrawViewportFallback(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_layout is null || _document is null)
            return;

        var session = args.DrawingSession;
        float factor = Scroller.ZoomFactor;
        session.Transform = Matrix3x2.CreateScale(factor)
            * Matrix3x2.CreateTranslation(-(float)Scroller.HorizontalOffset, -(float)Scroller.VerticalOffset);
        foreach (var missing in MissingViewportBands())
        {
            var region = new Rect(missing.X, missing.Y, missing.Width, missing.Height);
            using var clip = session.CreateLayer(1f, region);
            DrawRegion(session, region, clearSurround: false);
        }
    }

    private void ReleaseViewportFallback(bool clearObservation = true)
    {
        if (_viewportFallback is { } fallback)
        {
            fallback.Draw -= DrawViewportFallback;
            fallback.RemoveFromVisualTree();
            _viewportFallback = null;
        }
        if (clearObservation)
            _reportedVirtualViewport = null;
    }
}
