namespace DesktopHardwareMonitor;

internal enum ScreenEdge
{
    Left, Top, Right, Bottom
}

internal static class ScreenDock
{
    internal static ScreenEdge? NearbyEdge(Rectangle window, Rectangle area, Point pointer, int distance)
    {
        (ScreenEdge Edge, int Gap, int PointerGap)[] edges =
        [
            (ScreenEdge.Left, Math.Abs(window.Left - area.Left), Math.Abs(pointer.X - area.Left)),
            (ScreenEdge.Top, Math.Abs(window.Top - area.Top), Math.Abs(pointer.Y - area.Top)),
            (ScreenEdge.Right, Math.Abs(window.Right - area.Right), Math.Abs(pointer.X - area.Right + 1)),
            (ScreenEdge.Bottom, Math.Abs(window.Bottom - area.Bottom), Math.Abs(pointer.Y - area.Bottom + 1))
        ];
        foreach (var edge in edges.OrderBy(item => Math.Min(item.Gap, item.PointerGap)).ThenBy(item => item.PointerGap))
            if (Math.Min(edge.Gap, edge.PointerGap) <= distance) return edge.Edge;
        return null;
    }

    internal static Rectangle Place(Rectangle area, Size size, Point proposed, ScreenEdge? edge, int margin)
    {
        int xPad = Math.Min(margin, Math.Max(0, (area.Width - size.Width) / 2));
        int yPad = Math.Min(margin, Math.Max(0, (area.Height - size.Height) / 2));
        int left = Math.Clamp(proposed.X, area.Left + xPad, area.Right - size.Width - xPad);
        int top = Math.Clamp(proposed.Y, area.Top + yPad, area.Bottom - size.Height - yPad);
        return edge switch
        {
            ScreenEdge.Left => new(area.Left, top, size.Width, size.Height),
            ScreenEdge.Top => new(left, area.Top, size.Width, size.Height),
            ScreenEdge.Right => new(area.Right - size.Width, top, size.Width, size.Height),
            ScreenEdge.Bottom => new(left, area.Bottom - size.Height, size.Width, size.Height),
            _ => new(left, top, size.Width, size.Height)
        };
    }

    internal static Rectangle Tab(Rectangle window, ScreenEdge edge, int thickness, int length)
    {
        if (edge is ScreenEdge.Left or ScreenEdge.Right)
        {
            length = Math.Min(length, window.Height);
            return new(edge == ScreenEdge.Left ? window.Left : window.Right - thickness,
                window.Top + (window.Height - length) / 2, thickness, length);
        }
        length = Math.Min(length, window.Width);
        return new(window.Left + (window.Width - length) / 2,
            edge == ScreenEdge.Top ? window.Top : window.Bottom - thickness, length, thickness);
    }
}
