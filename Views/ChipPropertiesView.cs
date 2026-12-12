using Avalonia;
using Avalonia.Controls;
using AvaloniaFrontend.Controls;
using AvaloniaFrontend.Models;

namespace AvaloniaFrontend.Views;

internal sealed class ChipPropertiesView : UserControl
{
    private readonly TextBlock _summary = Ui.Label("");
    private readonly TextBox _name = new(), _recipe = new();
    private readonly NumericUpDown _width = Integer(), _height = Integer(), _order = Integer();
    private readonly Control _form;
    private TrayChip? _chip;
    private InspectionPlan? _plan;
    public event Action? Applied;

    public ChipPropertiesView()
    {
        var dimensions = new Grid { ColumnDefinitions = new("*,Auto,*"), ColumnSpacing = 4 };
        var times = Ui.Label("×");
        Grid.SetColumn(times, 1);
        Grid.SetColumn(_height, 2);
        dimensions.Children.Add(_width);
        dimensions.Children.Add(times);
        dimensions.Children.Add(_height);
        Avalonia.Automation.AutomationProperties.SetName(_width, "选中拼版宽度（像素）");
        Avalonia.Automation.AutomationProperties.SetName(_height, "选中拼版高度（像素）");
        _form = Ui.Form(("名称", _name), ("宽高 (px)", dimensions),
            ("检测顺序", _order), ("配方名称", _recipe),
            ("", Ui.Button("应用属性", () => Apply())));
        Content = new ScrollViewer { Content = new StackPanel { Margin = new Thickness(10), Spacing = 8,
            Children = { _summary, _form } } };
    }

    private static NumericUpDown Integer() => new()
    {
        Minimum = 1, FormatString = "0", Increment = 1, ShowButtonSpinner = false,
        ParsingNumberStyle = System.Globalization.NumberStyles.Integer
    };

    public void ShowSelection(InspectionPlan plan, TrayChip? chip, int count)
    {
        _plan = plan;
        _chip = count == 1 ? chip : null;
        _form.IsVisible = _chip is not null;
        if (_chip is null)
        {
            _summary.Text = count == 0 ? "选择拼版查看属性。" : $"已选 {count} 个拼版，单选可编辑属性。";
            return;
        }
        var bounds = _chip.Bounds;
        string scope = _chip.OwnProgram is null ? "共享配方" : "独立配方";
        _summary.Text = $"{scope}   ·   编号 {_chip.Id:00}   ·   X {bounds.X}   Y {bounds.Y}";
        ToolTip.SetTip(_recipe, _chip.OwnProgram is null ? "修改名称将同步到使用该共享配方的拼版。" : "此配方仅用于当前拼版。");
        _name.Text = _chip.Label;
        _width.Maximum = plan.Size.Width - bounds.X;
        _height.Maximum = plan.Size.Height - bounds.Y;
        _order.Maximum = plan.Chips.Count;
        _width.Value = bounds.Width;
        _height.Value = bounds.Height;
        _order.Value = plan.Chips.IndexOf(_chip) + 1;
        _recipe.Text = (_chip.OwnProgram ?? plan.Shared).Name;
    }

    public bool HasEdits => _chip is { } chip && _plan is { } plan &&
        (_name.Text != chip.Label || _recipe.Text != (chip.OwnProgram ?? plan.Shared).Name ||
         _width.Value != chip.Bounds.Width || _height.Value != chip.Bounds.Height ||
         _order.Value != plan.Chips.IndexOf(chip) + 1);

    public bool Apply()
    {
        if (!HasEdits || _chip is not { } chip || _plan is not { } plan) return true;
        if (string.IsNullOrWhiteSpace(_name.Text) || string.IsNullOrWhiteSpace(_recipe.Text) ||
            !Valid(_width) || !Valid(_height) || !Valid(_order))
        {
            _summary.Text = "请填写名称及配方，并检查尺寸和顺序。";
            return false;
        }
        chip.Label = _name.Text.Trim();
        (chip.OwnProgram ?? plan.Shared).Name = _recipe.Text.Trim();
        chip.Bounds = new PixelRect(chip.Bounds.X, chip.Bounds.Y, (int)_width.Value!.Value, (int)_height.Value!.Value);
        int index = (int)_order.Value!.Value - 1;
        if (plan.Chips.IndexOf(chip) != index)
        {
            plan.Chips.Remove(chip);
            plan.Chips.Insert(index, chip);
        }
        Applied?.Invoke();
        return true;
    }

    private static bool Valid(NumericUpDown input) => input.Value is { } value &&
        value >= input.Minimum && value <= input.Maximum && value == decimal.Truncate(value);
}
