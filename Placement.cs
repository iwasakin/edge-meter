namespace EdgeMeter;

internal static class Placement
{
    public static Rectangle ResizeFromBottom(Rectangle before, Size requested, Rectangle area)
    {
        int bottom = Math.Clamp(before.Bottom, area.Top + 1, area.Bottom);
        int height = Math.Clamp(requested.Height, 1, bottom - area.Top);
        int width = Math.Clamp(requested.Width, 1, area.Width);
        int x = before.Right == area.Right ? area.Right - width : before.Left;
        x = Math.Clamp(x, area.Left, area.Right - width);
        return new Rectangle(x, bottom - height, width, height);
    }

    public static Point Clamp(Rectangle window, Rectangle area) => new(
        Math.Clamp(window.X, area.Left, Math.Max(area.Left, area.Right - window.Width)),
        Math.Clamp(window.Y, area.Top, Math.Max(area.Top, area.Bottom - window.Height)));

    public static Point Snap(Rectangle window, Rectangle area, int distance)
    {
        int x = window.X, y = window.Y;
        if (Math.Abs((long)window.Left - area.Left) <= distance) x = area.Left;
        else if (Math.Abs((long)window.Right - area.Right) <= distance) x = area.Right - window.Width;
        if (Math.Abs((long)window.Top - area.Top) <= distance) y = area.Top;
        else if (Math.Abs((long)window.Bottom - area.Bottom) <= distance) y = area.Bottom - window.Height;
        return Clamp(new Rectangle(x, y, window.Width, window.Height), area);
    }
}
