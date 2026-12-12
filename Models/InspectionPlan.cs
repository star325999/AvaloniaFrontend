using Avalonia;
using System.Collections.ObjectModel;

namespace AvaloniaFrontend.Models;

internal sealed class Cells(params string[] values)
{
    public string this[int index] { get => values[index]; set => values[index] = value; }
    public Cells Copy() => new((string[])values.Clone());
}

internal sealed class ProgramNode(string name, string algorithm, string type = "通用")
{
    public string Name = name;
    public string Algorithm = algorithm;
    public string Type = type;
    public bool Enabled = true;
    public bool Ng = true;
    public bool Output = true;
    public string Condition = "父节点OK";
    public string Measurement = "";
    public string Lower = "";
    public string Upper = "";
    public string Reference = "";
    public decimal[] Window = new decimal[5];
    public InspectionRegion? Region;
    public List<ProgramNode> Children = [];
    public int NextAlgorithm = 1;
    public ObservableCollection<Cells> Parameters = [];
    public ObservableCollection<Cells> Thresholds = [];

    public ProgramNode Copy()
    {
        var clone = (ProgramNode)MemberwiseClone();
        clone.Window = (decimal[])Window.Clone();
        clone.Children = new(Children.Select(child => child.Copy()));
        clone.Parameters = new(Parameters.Select(cell => cell.Copy()));
        clone.Thresholds = new(Thresholds.Select(cell => cell.Copy()));
        return clone;
    }
}

internal sealed class ChipProgram
{
    public string Name = "默认配方";
    public PixelSize CanvasSize;
    public byte[]? Reference;
    public List<ProgramNode> Roots = [];
    public int NextRoi = 1;
    public int NextMark = 1;

    public ChipProgram Copy() => new()
    {
        Name = Name, Reference = Reference, CanvasSize = CanvasSize, Roots = Roots.Select(node => node.Copy()).ToList(),
        NextRoi = NextRoi, NextMark = NextMark
    };
}

internal sealed class TrayChip(int id, PixelRect bounds)
{
    public int Id { get; } = id;
    public string Label { get; set; } = $"拼版 {id:00}";
    public PixelRect Bounds = bounds;
    public bool Masked;
    public ChipProgram? OwnProgram;
    public TrayChip Copy() => new(Id, Bounds) { Label = Label, Masked = Masked, OwnProgram = OwnProgram?.Copy() };
}

internal sealed class InspectionPlan
{
    public Guid Id { get; private init; } = Guid.NewGuid();
    public string Name = "新检测方案";
    public byte[]? Image;
    public PixelSize Size;
    public List<TrayChip> Chips = [];
    public ChipProgram Shared = new();
    public (string First, string Second)[] Points = Enumerable.Repeat(("", ""), 4).ToArray();
    private int _nextId = 1;

    public override string ToString() => Name;
    public InspectionPlan Copy() => new()
    {
        Id = Id, Name = Name, Image = Image, Size = Size, _nextId = _nextId,
        Chips = Chips.Select(c => c.Copy()).ToList(), Shared = Shared.Copy(),
        Points = Points.ToArray()
    };

    public TrayChip Add(PixelRect bounds)
    {
        var chip = new TrayChip(_nextId++, bounds);
        Chips.Add(chip);
        return chip;
    }

    public void Sort(bool snake)
    {
        var pending = Chips.OrderBy(c => c.Bounds.Center.Y).ThenBy(c => c.Bounds.X).ToList();
        Chips.Clear();
        bool reverse = false;
        while (pending.Count > 0)
        {
            int center = (int)pending[0].Bounds.Center.Y;
            var row = pending.Where(c => c.Bounds.Y <= center).OrderBy(c => c.Bounds.X).ThenBy(c => c.Id).ToList();
            Chips.AddRange(reverse ? row.AsEnumerable().Reverse() : row);
            var used = row.ToHashSet();
            pending.RemoveAll(used.Contains);
            if (snake) reverse = !reverse;
        }
    }

    public static List<PixelRect> ArrayBounds(PixelRect first, PixelSize image, int rows, int columns, int gapX, int gapY)
    {
        List<PixelRect> result = [];
        if (rows < 1 || columns < 1 || (long)rows * columns > 1000 || gapX < 0 || gapY < 0 ||
            first.Width < 1 || first.Height < 1 || first.X < 0 || first.Y < 0 ||
            first.X + (long)columns * first.Width + (columns - 1L) * gapX > image.Width ||
            first.Y + (long)rows * first.Height + (rows - 1L) * gapY > image.Height) return result;
        for (int row = 0; row < rows; row++)
            for (int col = 0; col < columns; col++)
                result.Add(new(first.X + col * (first.Width + gapX), first.Y + row * (first.Height + gapY), first.Width, first.Height));
        return result;
    }
}
