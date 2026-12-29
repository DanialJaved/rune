using Microsoft.UI.Windowing;
using Rune.Services;
using Windows.Graphics;

namespace Rune;

public sealed partial class MainWindow
{
    // Detached reader windows share AppState, but each retains its own live
    // normal bounds. Write only the closing window's latest placement to the
    // shared state, so the final closed reader determines the next startup.
    private WindowPlacementState? _windowPlacement;
    private bool _placementReady;
    internal void RestoreWindowPlacement()
    {
        try
        {
            RestoreWindowPlacementCore();
        }
        finally
        {
            _placementReady = true;
            CaptureWindowPlacement();
            UpdateTabEdgeHitArea();
        }
    }

    private void RestoreWindowPlacementCore()
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter ||
            _state.WindowPlacement is not { IsValid: true } saved)
        {
            CaptureWindowPlacement();
            return;
        }

        // Pick the display whose current work area is nearest to the saved
        // normal bounds, including monitors with negative desktop coordinates.
        var centre = new PointInt32(
            (int)Math.Clamp((long)saved.X + saved.Width / 2L, int.MinValue, int.MaxValue),
            (int)Math.Clamp((long)saved.Y + saved.Height / 2L, int.MinValue, int.MaxValue));
        var display = DisplayArea.GetFromPoint(centre, DisplayAreaFallback.Nearest);
        if (display is null)
        {
            return;
        }

        var area = GetScreenWorkArea(display);
        var placement = saved.FitToWorkArea(area.X, area.Y, area.Width, area.Height);
        // Moving across monitors may change the window DPI and cause Windows
        // to scale its size. Move first, then apply the saved physical size
        // on the target display, before restoring maximized state.
        AppWindow.Move(new PointInt32(placement.X, placement.Y));
        AppWindow.Resize(new SizeInt32(placement.Width, placement.Height));
        _windowPlacement = placement;
        if (placement.Maximized)
        {
            presenter.Maximize();
        }
    }

    internal static RectInt32 GetScreenWorkArea(DisplayArea display)
    {
        var area = display.WorkArea;
        var bounds = display.OuterBounds;
        var origin = WindowPlacementState.ScreenWorkAreaOrigin(
            bounds.X, bounds.Y, bounds.Width, bounds.Height,
            area.X, area.Y, area.Width, area.Height);
        return new RectInt32(origin.X, origin.Y, area.Width, area.Height);
    }

    private void CaptureWindowPlacement()
    {
        if (!_placementReady || AppWindow.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        // Keep the last non-minimized state, including maximized. Capturing a
        // maximized or minimized rectangle would lose the user's normal size.
        switch (presenter.State)
        {
            case OverlappedPresenterState.Restored:
                var position = AppWindow.Position;
                var size = AppWindow.Size;
                if (size.Width > 0 && size.Height > 0)
                {
                    _windowPlacement = new WindowPlacementState(
                        position.X, position.Y, size.Width, size.Height, false);
                }
                break;
            case OverlappedPresenterState.Maximized when _windowPlacement is { } normal:
                _windowPlacement = normal with { Maximized = true };
                break;
        }
    }
}