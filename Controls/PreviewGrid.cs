using Avalonia.Controls;
using Avalonia.Data;
using System.Collections.ObjectModel;

namespace AvaloniaFrontend.Controls;

internal sealed class PreviewGrid : DataGrid
{
    public PreviewGrid(bool readOnly, params string[] headers)
    {
        AutoGenerateColumns = false;
        IsReadOnly = readOnly;
        SelectionMode = DataGridSelectionMode.Single;
        ItemsSource = Rows;
        ColumnHeaderHeight = 27;
        MinColumnWidth = 48;
        for (var i = 0; i < headers.Length; i++)
            Columns.Add(new DataGridTextColumn { Header = headers[i], Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                Binding = new Binding($"[{i}]") { Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay } });
    }

    public ObservableCollection<Cells> Rows { get; } = [];
    protected override Type StyleKeyOverride => typeof(DataGrid);

    public void Use(ObservableCollection<Cells>? rows) => ItemsSource = rows ?? Rows;

    public void Add(params string[] values)
    {
        var row = new Cells(values);
        Rows.Add(row);
        SelectedItem = row;
    }

    public void RemoveSelected()
    {
        if (SelectedItem is Cells row && ItemsSource is ObservableCollection<Cells> rows) rows.Remove(row);
    }
}

internal sealed class Cells(params string[] values)
{
    public string this[int index] { get => values[index]; set => values[index] = value; }
    public Cells Copy() => new((string[])values.Clone());
}
