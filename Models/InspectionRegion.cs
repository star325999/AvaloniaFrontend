using Avalonia;

namespace AvaloniaFrontend.Models;

internal enum InspectionRegionKind { Roi, Mark }

internal sealed record InspectionRegion(InspectionRegionKind Kind, string Name, PixelRect Bounds);

[Flags]
internal enum InspectionEdges { None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8 }

internal readonly record struct InspectionRegionEdit(InspectionRegion Region, InspectionEdges Edges, Point Start)
{
    public PixelRect At(Point end, PixelSize size)
    {
        var bounds = Region.Bounds;
        var delta = end - Start;
        if (Edges == InspectionEdges.None)
        {
            int x = Limit(bounds.X + delta.X, 0, size.Width - bounds.Width);
            int y = Limit(bounds.Y + delta.Y, 0, size.Height - bounds.Height);
            return new PixelRect(x, y, bounds.Width, bounds.Height);
        }

        int left = Edges.HasFlag(InspectionEdges.Left) ? Limit(bounds.X + delta.X, 0, bounds.Right - 1) : bounds.X;
        int right = Edges.HasFlag(InspectionEdges.Right) ? Limit(bounds.Right + delta.X, bounds.X + 1, size.Width) : bounds.Right;
        int top = Edges.HasFlag(InspectionEdges.Top) ? Limit(bounds.Y + delta.Y, 0, bounds.Bottom - 1) : bounds.Y;
        int bottom = Edges.HasFlag(InspectionEdges.Bottom) ? Limit(bounds.Bottom + delta.Y, bounds.Y + 1, size.Height) : bounds.Bottom;
        return new PixelRect(left, top, right - left, bottom - top);
    }

    private static int Limit(double value, int lower, int upper) => (int)Math.Round(Math.Clamp(value, lower, upper));
}
