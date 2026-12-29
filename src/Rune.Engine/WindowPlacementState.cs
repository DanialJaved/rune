namespace Rune.Services;

/// <summary>
/// Normal (restored) window bounds in virtual-desktop physical pixels. Maximized
/// bounds are never stored as normal bounds, and minimized state is not restored.
/// </summary>
public sealed record WindowPlacementState(int X, int Y, int Width, int Height, bool Maximized)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => Width > 0 && Height > 0;

    /// <summary>
    /// WorkArea documentation describes display-relative coordinates, while
    /// WinAppSDK 2.2 has been observed returning screen coordinates. If the
    /// work rectangle already lies within the physical display, preserve it;
    /// otherwise translate its origin from display-relative coordinates.
    /// </summary>
    public static (int X, int Y) ScreenWorkAreaOrigin(
        int displayX, int displayY, int displayWidth, int displayHeight,
        int workX, int workY, int workWidth, int workHeight)
    {
        bool alreadyAbsolute = workX >= displayX && workY >= displayY &&
            (long)workX + workWidth <= (long)displayX + displayWidth &&
            (long)workY + workHeight <= (long)displayY + displayHeight;
        return alreadyAbsolute ? (workX, workY) :
            ((int)Math.Clamp((long)displayX + workX, int.MinValue, int.MaxValue),
             (int)Math.Clamp((long)displayY + workY, int.MinValue, int.MaxValue));
    }

    /// <summary>
    /// Fit into the current monitor work area. In the unchanged layout the
    /// previous placement is retained; if a display disappears or is resized,
    /// the window remains reachable.
    /// </summary>
    public WindowPlacementState FitToWorkArea(int x, int y, int width, int height)
    {
        if (!IsValid || width <= 0 || height <= 0)
        {
            return this;
        }

        int fittedWidth = Math.Min(Width, width);
        int fittedHeight = Math.Min(Height, height);
        return this with
        {
            X = (int)Math.Clamp((long)X, x, (long)x + width - fittedWidth),
            Y = (int)Math.Clamp((long)Y, y, (long)y + height - fittedHeight),
            Width = fittedWidth,
            Height = fittedHeight,
        };
    }
}