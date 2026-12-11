using Avalonia;
using Avalonia.Controls;
using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AvaloniaFrontend.Controls;
using AvaloniaFrontend.Models;
using AvaloniaFrontend.Services;
using AvaloniaFrontend.ViewModels;

namespace AvaloniaFrontend.Views;

internal sealed class InspectionHome : UserControl
{
    private readonly InspectionRun _run;
    private readonly ImageViewer _map = new(contextMenu: false, inspectionRegions: true) { CanEditRegions = false };
    private readonly TextBlock _title = new() { FontSize = 19, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _summary = Ui.Label("");
    private readonly TextBlock _details = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8) };
    private readonly ProgressBar _bar = new() { Minimum = 0, Height = 5 };
    private readonly Image _photo = new() { Height = 110, Stretch = Stretch.Uniform };
    private readonly ListBox _list = new();
    private readonly ObservableCollection<string> _rows = [];
    private readonly Button _edit, _new;
    private readonly Dictionary<InspectionRegion, TrayChip> _regions = [];
    private TrayChip? _selected;
    private InspectionPlan? _shown;
    private Bitmap? _crop;
    private bool _sync;

    public InspectionHome(InspectionRun run, Action edit, Action create)
    {
        _run = run;
        _edit = Ui.Button("编辑方案", edit);
        _new = Ui.Button("新建方案", create);
        var header = new DockPanel { Margin = new Thickness(14, 8) };
        var actions = Ui.Row(_edit, _new);
        DockPanel.SetDock(actions, Avalonia.Controls.Dock.Right);
        header.Children.Add(actions);
        header.Children.Add(new StackPanel { Spacing = 3, Children = { _title, _summary } });
        var detail = new StackPanel { Children = { _photo, _details } };
        _list.ItemsSource = _rows;
        Avalonia.Automation.AutomationProperties.SetName(_list, "检测顺序、拼版编号和状态");
        var side = Ui.Pane("拼版明细", Ui.Frame(Ui.Bar(Ui.Label("顺序      拼版编号      状态")), _list, detail));
        Content = Ui.Frame(new StackPanel { Background = Ui.Brush("SurfaceBrush"), Children = { header, _bar } },
            Ui.Split(_map, side, "*", "236"));
        _map.RegionsPicked += selection => Pick(selection.LastOrDefault() is { } r && _regions.TryGetValue(r, out var c) ? c : null);
        _list.SelectionChanged += (_, _) =>
        {
            if (!_sync && _shown is not null && _list.SelectedIndex >= 0) Pick(_shown.Chips[_list.SelectedIndex]);
        };
    }

    private void Pick(TrayChip? chip)
    {
        if (_selected == chip) return;
        _selected = chip;
        _photo.Source = null;
        _photo.IsVisible = false;
        _crop?.Dispose();
        _crop = null;
        if (chip is not null && _shown?.Image is { } bytes)
        {
            using var stream = new MemoryStream(PreviewCamera.Crop(bytes, chip.Bounds));
            _photo.Source = _crop = new Bitmap(stream);
            _photo.IsVisible = true;
        }
        Refresh();
    }

    public void Refresh()
    {
        if (_run.Plan is not { } plan) return;
        if (_shown != plan)
        {
            _shown = plan;
            _selected = null;
            _photo.Source = null;
            _crop?.Dispose();
            _crop = null;
            if (plan.Image is { } bytes)
            {
                using var stream = new MemoryStream(bytes);
                _map.Load(stream);
            }
        }
        _edit.IsEnabled = _new.IsEnabled = !_run.Occupied;
        _title.Text = plan.Name;
        _summary.Text = $"{plan.Chips.Count} 个拼版   ·   屏蔽 {plan.Chips.Count - _run.Total}   ·   完成 {_run.Done}   ·   异常 {_run.Errors}";
        _bar.Maximum = Math.Max(1, _run.Total);
        _bar.Value = _run.Done;
        _regions.Clear();
        _sync = true;
        int index = 0;
        InspectionRegion? selection = null;
        foreach (var c in plan.Chips)
        {
            var (label, brush) = _run.Status(c);
            var region = new InspectionRegion(InspectionRegionKind.Roi, c.Label, c.Bounds)
                { Caption = $"{c.Id:00} · {label}", BrushKey = brush };
            _regions.Add(region, c);
            if (_selected == c) selection = region;
            var text = $"{index + 1:00}    {c.Label}     {label}";
            if (index == _rows.Count) _rows.Add(text);
            else if (_rows[index] != text) _rows[index] = text;
            index++;
        }
        _map.ShowInspectionRegions(_regions.Keys.ToArray(), selection is null ? [] : [selection]);
        while (_rows.Count > index) _rows.RemoveAt(_rows.Count - 1);
        _list.SelectedIndex = _selected is null ? -1 : plan.Chips.IndexOf(_selected);
        _sync = false;
        _details.Text = _selected is null ? "选择拼版查看图像和检测状态。" :
            $"{_selected.Label}   ·   {_run.Status(_selected).Label}\n整图裁片   {_selected.Bounds.Width} × {_selected.Bounds.Height} px";
    }
}
