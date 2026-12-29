namespace Rune.Engine;

/// <summary>Offset for direct grab-to-pan motion in viewport DIPs.</summary>
public static class MousePan
{
    public static double NextOffset(double offset, double pointerDelta, double scrollableExtent)
        => Math.Clamp(offset - pointerDelta, 0, Math.Max(0, scrollableExtent));
}
