using Avalonia;

namespace AvaloniaFrontend.Models;

internal enum InspectionRegionKind { Roi, Mark }

internal sealed record InspectionRegion(InspectionRegionKind Kind, string Name, PixelRect Bounds)
{
    public bool IsSelectable { get; init; } = true;
    public string? Caption { get; init; }
    public string? BrushKey { get; init; }
}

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

internal sealed class RegionDrag
{
    private readonly InspectionRegionEdit _anchor;
    private readonly PixelRect _extent;
    private readonly HashSet<InspectionRegion> _regions;
    private PixelVector _offset;
    private PixelRect _singleBounds;

    public RegionDrag(InspectionRegion anchor, InspectionEdges edges, Point start, IEnumerable<InspectionRegion> selection)
    {
        _regions = selection.ToHashSet();
        _regions.Add(anchor);
        _anchor = new(anchor, _regions.Count == 1 ? edges : InspectionEdges.None, start);
        _extent = _regions.Select(r => r.Bounds).Aggregate((a, b) => a.Union(b));
        _singleBounds = anchor.Bounds;
    }

    public InspectionRegion Anchor => _anchor.Region;
    public bool IsGroup => _regions.Count > 1;
    public void Update(Point end, PixelSize size)
    {
        if (!IsGroup)
        {
            _singleBounds = _anchor.At(end, size);
            return;
        }
        var delta = end - _anchor.Start;
        _offset = new((int)Math.Clamp(Math.Round(delta.X), -_extent.X, size.Width - _extent.Right),
            (int)Math.Clamp(Math.Round(delta.Y), -_extent.Y, size.Height - _extent.Bottom));
    }

    public PixelRect BoundsOf(InspectionRegion region)
    {
        if (!_regions.Contains(region)) return region.Bounds;
        return IsGroup ? region.Bounds.Translate(_offset) : _singleBounds;
    }

    public Dictionary<InspectionRegion, PixelRect> Changes() =>
        _regions.Where(r => BoundsOf(r) != r.Bounds).ToDictionary(r => r, BoundsOf);
}
