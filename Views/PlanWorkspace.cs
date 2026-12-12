using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using AvaloniaFrontend.Controls;
using AvaloniaFrontend.Models;
using AvaloniaFrontend.Services;
using AvaloniaFrontend.ViewModels;

namespace AvaloniaFrontend.Views;

internal sealed class PlanWorkspace : UserControl
{
    internal const string DockGroup = "plan-workspace";
    private readonly DeviceControlViewModel _device;
    private readonly CaptureWorkspace _capture;
    private readonly DetectionWorkspace _program = new();
    private readonly ImageViewer _layout = new(contextMenu: false, inspectionRegions: true);
    private readonly TextBox _name = new() { MinWidth = 146, MaxWidth = 260 };
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _programContext = Ui.Label("");
    private readonly Grid _body = new();
    private readonly Grid _imageHost = new();
    private readonly Grid _savedImage = new();
    private readonly ChipPropertiesView _properties = new();
    private bool Capturing => _imageHost.Children.Contains(_capture);
    private Control? _page;
    private readonly ComboBox _chips = new() { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "选择拼版" };
    private readonly NumericUpDown _x = Number(44, 0), _y = Number(41, 0), _width = Number(112, 1), _height = Number(90, 1);
    private readonly NumericUpDown _rows = Number(4, 1, 1000), _columns = Number(6, 1, 1000);
    private readonly NumericUpDown _gapX = Number(43, 0), _gapY = Number(52, 0);
    private readonly Button _mask, _independent, _apply, _programButton, _earlier, _later, _save, _draw;
    private readonly StackPanel _editing = new() { Spacing = 10, Margin = new Thickness(12) };
    private readonly Control _overview, _chipPage;
    private readonly Border _empty, _replaceBar;
    private (byte[] Data, Bitmap Image)? _pendingImage;
    private bool _importing;
    private readonly Dictionary<InspectionRegion, TrayChip> _overlays = [];
    private readonly HashSet<TrayChip> _selectedChips = [];
    private IReadOnlyList<InspectionRegion> _displayRegions = [];
    private List<PixelRect> _preview = [];
    private InspectionPlan _plan = new();
    private TrayChip? _selected;
    private bool _sync;
    public Guid DraftId => _plan.Id;
    private bool _modified;
    public bool HasChanges => _pendingImage is not null || _modified || _properties.HasEdits || _page == _chipPage || _name.Text?.Trim() != _plan.Name ||
        !_device.Points.Select(p => (p.First, p.Second)).SequenceEqual(_plan.Points);
    public event Action<InspectionPlan>? Saved;

    public PlanWorkspace(PreviewCamera camera, DeviceControlViewModel device)
    {
        _device = device;
        _capture = new(camera, device, AcceptPhoto, () => ShowLayout());
        _properties.Applied += Changed;
        _save = Ui.Button("保存方案", Save);
        _save.Classes.Add("primary");
        _mask = Ui.Button("屏蔽检测", () =>
        {
            if (!_properties.Apply()) return;
            bool mask = _selectedChips.Any(chip => !chip.Masked);
            foreach (var chip in _selectedChips) chip.Masked = mask;
            Changed();
            Hint($"{_selectedChips.Count} 个拼版{(mask ? "已屏蔽" : "已恢复检测")}。");
        });
        _independent = Ui.Button("复制为独立程序", () =>
        {
            if (_selected is not { OwnProgram: null } c || !_properties.Apply()) return;
            c.OwnProgram = _plan.Shared.Copy();
            c.OwnProgram.Name = $"{c.Label} 配方";
            Changed();
            Hint($"{c.Label}已使用独立程序。");
        });
        _programButton = Ui.Button("进入AI编程", OpenChip);
        _programButton.Classes.Add("primary");
        _earlier = Ui.Button("提前", () => Move(-1));
        _later = Ui.Button("延后", () => Move(1));
        _apply = Ui.Button("应用阵列", ApplyArray);
        _draw = Ui.Button("手动画框", () =>
        {
            if (!_properties.Apply()) return;
            ClearPreview();
            _layout.DrawInspectionRegion(InspectionRegionKind.Roi);
            Hint("在整图上拖动鼠标框选一颗芯片。");
        });
        _layout.InspectionRegionDrawn += (_, rect) => { _selected = _plan.Add(rect); Changed(); };
        _layout.RegionsPicked += regions => SelectChips(regions.Select(r => _overlays[r]));
        _layout.RegionOpened += r => { if (_overlays.TryGetValue(r, out var chip)) { SelectChips([chip]); OpenChip(); } };
        _layout.RegionsEdited += changes =>
        {
            foreach (var (region, bounds) in changes) _overlays[region].Bounds = bounds;
            Changed();
        };
        _layout.DeleteRegionsRequested += _ => DeleteSelectedChips();
        _chips.KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Delete || e.KeyModifiers != Avalonia.Input.KeyModifiers.None ||
                _chips.IsDropDownOpen || _selectedChips.Count == 0) return;
            DeleteSelectedChips();
            e.Handled = true;
        };
        _chips.SelectionChanged += (_, _) =>
        {
            if (!_sync && _chips.SelectedIndex >= 0) SelectChips([_plan.Chips[_chips.SelectedIndex]]);
        };
        foreach (var field in new[] { _x, _y, _width, _height, _rows, _columns, _gapX, _gapY })
            field.ValueChanged += (_, _) => { if (!_sync && _preview.Count > 0) ClearPreview(); };
        var pixels = new StackPanel { Spacing = 6, Children = {
            Ui.Form(("起点 X / Y", Pair(_x, _y)), ("宽 / 高 (px)", Pair(_width, _height))),
            Ui.Row(Ui.Button("按像素添加", AddExact), _draw) } };
        var array = new StackPanel { Spacing = 6, Children = {
            Ui.Form(("行 / 列", Pair(_rows, _columns)), ("净间距 X / Y", Pair(_gapX, _gapY))),
            Ui.Row(Ui.Button("预览阵列", PreviewArray), _apply) } };
        Avalonia.Automation.AutomationProperties.SetName(_name, "方案名称");
        Avalonia.Automation.AutomationProperties.SetName(_chips, "按检测顺序选择拼版");
        foreach (var (field, label) in new[] { (_x, "拼版起点 X"), (_y, "拼版起点 Y"), (_width, "拼版宽度"),
            (_height, "拼版高度"), (_rows, "阵列行数"), (_columns, "阵列列数"), (_gapX, "横向净间距"), (_gapY, "纵向净间距") })
            Avalonia.Automation.AutomationProperties.SetName(field, label);
        _editing.Children.Add(Section("拼版尺寸 · px", pixels));
        _editing.Children.Add(Section("规则阵列", array));
        _editing.Children.Add(Section("检测顺序", new StackPanel { Spacing = 6, Children = {
            Ui.Row(Ui.Button("逐行排序", () => Sort(false)), Ui.Button("蛇形排序", () => Sort(true))),
            _chips, Ui.Row(_earlier, _later, _mask) } }));
        _editing.Children.Add(Section("AI编程", Ui.Row(_programButton, _independent)));
        var canvas = Ui.Frame(Ui.Bar(Ui.Button("拍摄整图", BeginCapture), Ui.Button("导入整图…", async () => await ImportImage()),
            Ui.Divider(), Ui.Button("适应窗口", _layout.Fit, true)), _layout);
        _empty = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(20), CornerRadius = new CornerRadius(6), Background = Ui.Brush("SurfaceBrush"),
            Child = new StackPanel { Spacing = 10, Children = {
                new TextBlock { Text = "载入第一张整图", FontSize = 17, FontWeight = FontWeight.SemiBold },
                Ui.Row(Ui.Button("拍摄整图", BeginCapture), Ui.Button("从文件导入", async () => await ImportImage())) } }
        };
        _chipPage = Ui.Frame(Ui.Bar(Ui.Button("返回整图", () => { CommitProgram(); ShowLayout(refresh: false); }), _programContext), _program);
        _savedImage.Children.Add(canvas);
        _savedImage.Children.Add(_empty);
        _imageHost.Children.Add(_savedImage);
        var controls = new DeviceControlView { DataContext = device };
        controls.ShowCapturePoints();
        var cameraSettings = _capture.PlanCameraSettings!;
        cameraSettings.IsVisible = false;
        var edit = DockWorkspace.FixedPanel("plan-edit", "编辑", new ScrollViewer { Content = _editing });
        var properties = DockWorkspace.FixedPanel("plan-properties", "属性", _properties);
        var image = DockWorkspace.FixedPanel("plan-image", "整图", _imageHost);
        var equipment = DockWorkspace.FixedPanel("plan-device", "设备控制", Ui.Frame(cameraSettings, controls));
        var left = DockWorkspace.Split(Dock.Model.Core.Orientation.Vertical,
            DockWorkspace.Tools(edit, Dock.Model.Core.Alignment.Left, .56),
            DockWorkspace.Tools(properties, Dock.Model.Core.Alignment.Left, .44));
        left.Proportion = .25;
        var panes = DockWorkspace.Split(Dock.Model.Core.Orientation.Horizontal, left,
            DockWorkspace.Tools(image, Dock.Model.Core.Alignment.Left, .46),
            DockWorkspace.Tools(equipment, Dock.Model.Core.Alignment.Right, .29));
        _overview = new DockWorkspace(DockGroup, panes, fixedPanels: true, edit, properties, image, equipment);
        _replaceBar = Ui.Bar(Ui.Label("替换整图将清除草稿中的拼版和AI程序。"),
            Ui.Button("确认替换", ApplyReplacement), Ui.Button("保留原图", CancelReplacement));
        _replaceBar.IsVisible = false;
        Content = Ui.Frame(new StackPanel { Children = {
            Ui.Bar(Ui.Label("方案名称"), _name, Ui.Divider(), _save), _replaceBar } }, _body, Ui.Status(_hint));
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.S || e.KeyModifiers != Avalonia.Input.KeyModifiers.Control || !_save.IsEnabled) return;
            Save();
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        LoadPlan(new InspectionPlan());
    }

    private static NumericUpDown Number(int value, int min, int max = 100000) => new()
        { Minimum = min, Maximum = max, Value = value, Increment = 1, FormatString = "0", ParsingNumberStyle = System.Globalization.NumberStyles.Integer, ClipValueToMinMax = true, ShowButtonSpinner = false, Width = 78, HorizontalContentAlignment = HorizontalAlignment.Right };
    private static WrapPanel Pair(Control a, Control b) => Ui.Row(a, b);
    private static Control Section(string title, Control content) =>
        Ui.Pane(title, new Border { Padding = new Thickness(8), Child = content });
    private static int Value(NumericUpDown n) => (int)(n.Value ?? 0);
    private PixelRect EnteredBox() => new(Value(_x), Value(_y), Value(_width), Value(_height));
    private void Hint(string text) => _hint.Text = text;

    public void LoadPlan(InspectionPlan source)
    {
        CancelReplacement();
        _plan = source.Copy();
        _name.Text = _plan.Name;
        _selectedChips.Clear();
        _selected = _plan.Chips.FirstOrDefault();
        _preview.Clear();
        for (int i = 0; i < _device.Points.Count; i++)
            (_device.Points[i].First, _device.Points[i].Second) = _plan.Points[i];
        if (_plan.Image is { } data) LoadImage(data);
        else _layout.ClearImage();
        ShowLayout();
        _modified = false;
    }

    private void LoadImage(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        _layout.Load(stream);
        _plan.Size = _layout.ImageSize;
    }

    private void BeginCapture()
    {
        if (Capturing || !_properties.Apply()) return;
        _savedImage.IsVisible = false;
        _capture.PlanCameraSettings!.IsVisible = true;
        _imageHost.Children.Add(_capture);
        _save.IsEnabled = _editing.IsEnabled = _properties.IsEnabled = false;
        _capture.BeginLive();
        Hint("调整光源和点位后拍摄，确认后应用到当前方案。");
    }

    private async Task ImportImage()
    {
        if (_importing || _pendingImage is not null) return;
        var draft = _plan;
        _importing = true;
        try
        {
            using var file = await Ui.Open(this, "导入整图", Ui.Images, FilePickerFileTypes.All);
            if (file is null || _plan != draft) return;
            await using var stream = await file.OpenReadAsync();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            if (_plan == draft) await AcceptPhoto(buffer.ToArray());
        }
        catch (Exception ex) { Hint($"整图导入失败，已保留当前布局。{ex.Message}"); }
        finally { _importing = false; }
    }

    private Task AcceptPhoto(byte[] data)
    {
        if (_pendingImage is not null) return Task.CompletedTask;
        using var stream = new MemoryStream(data, writable: false);
        var image = new Bitmap(stream);
        _pendingImage = (data, image);
        if (_plan.Chips.Count == 0) ApplyReplacement();
        else
        {
            _replaceBar.IsVisible = true;
            _body.IsEnabled = _save.IsEnabled = false;
        }
        return Task.CompletedTask;
    }

    private void ApplyReplacement()
    {
        if (_pendingImage is not { } pending) return;
        _pendingImage = null;
        _replaceBar.IsVisible = false;
        _body.IsEnabled = true;
        _layout.SetImage(pending.Image);
        _plan.Size = pending.Image.PixelSize;
        // A replacement starts a new layout; keep the initial box inside the new image.
        int width = Math.Min(112, _plan.Size.Width), height = Math.Min(90, _plan.Size.Height);
        _width.Value = width;
        _height.Value = height;
        _x.Value = Math.Min(44, _plan.Size.Width - width);
        _y.Value = Math.Min(41, _plan.Size.Height - height);
        _plan.Image = pending.Data;
        _plan.Chips.Clear();
        _plan.Shared = new();
        _selected = null;
        _modified = true;
        ShowLayout();
    }

    private void CancelReplacement()
    {
        _pendingImage?.Image.Dispose();
        _pendingImage = null;
        _replaceBar.IsVisible = false;
        _body.IsEnabled = true;
        _save.IsEnabled = !Capturing;
    }

    private void SwitchPage(Control next)
    {
        if (_page == next) return;
        if (_page is not null) _page.IsVisible = false;
        if (!_body.Children.Contains(next)) _body.Children.Add(next);
        next.IsVisible = true;
        _page = next;
    }

    private void ShowLayout(bool refresh = true)
    {
        if (Capturing)
        {
            _capture.ClearStill();
            _imageHost.Children.Remove(_capture);
            _savedImage.IsVisible = true;
            _capture.PlanCameraSettings!.IsVisible = false;
        }
        SwitchPage(_overview);
        _save.IsEnabled = _properties.IsEnabled = true;
        if (refresh)
        {
            _preview.Clear();
            Refresh();
        }
        else _properties.ShowSelection(_plan, _selected, _selectedChips.Count);
        Hint(_plan.Image is null ? "先拍摄或导入整图，再定义拼版。" : "双击拼版进入AI编程。Ctrl 点选或拖框可多选，Delete 删除选中项。");
    }

    private void SelectChips(IEnumerable<TrayChip> chips)
    {
        var picked = chips.ToList();
        if (!_properties.Apply())
        {
            _sync = true;
            _chips.SelectedIndex = _selected is null ? -1 : _plan.Chips.IndexOf(_selected);
            _sync = false;
            ShowSelection();
            return;
        }
        bool hadPreview = _preview.Count > 0;
        _preview.Clear();
        _selectedChips.Clear();
        _selectedChips.UnionWith(picked);
        _selected = picked.LastOrDefault();
        Refresh(rebuildList: false, rebuildOverlays: hadPreview);
        Hint(_selectedChips.Count switch
        {
            0 => "Ctrl 点选或拖框可多选拼版。",
            1 => $"{_selected!.Label} · 拖动框内移动，拖动边角缩放，Delete 删除。",
            _ => $"已选 {_selectedChips.Count} 个拼版，可拖动或按 Delete 删除。"
        });
    }

    private void DeleteSelectedChips()
    {
        int count = _plan.Chips.RemoveAll(_selectedChips.Contains);
        _selectedChips.Clear();
        _selected = null;
        Changed();
        Hint($"已删除 {count} 个拼版。");
    }

    private void Changed()
    {
        _modified = true;
        _preview.Clear();
        Refresh();
    }

    private void Refresh(bool rebuildList = true, bool rebuildOverlays = true)
    {
        if (_selected is null) _selectedChips.Clear();
        else if (!_selectedChips.Contains(_selected)) { _selectedChips.Clear(); _selectedChips.Add(_selected); }
        _sync = true;
        if (rebuildList) _chips.ItemsSource = _plan.Chips.Select((c, i) => $"{i + 1:00}  ·  {c.Label}  ·  {(c.Masked ? "已屏蔽" : "待检")}").ToArray();
        int index = _selected is null ? -1 : _plan.Chips.IndexOf(_selected);
        _chips.SelectedIndex = index;
        if (_selected is { } c)
        {
            _x.Value = c.Bounds.X; _y.Value = c.Bounds.Y;
            _width.Value = c.Bounds.Width; _height.Value = c.Bounds.Height;
        }
        _sync = false;
        _properties.ShowSelection(_plan, _selected, _selectedChips.Count);
        _empty.IsVisible = _plan.Image is null;
        _editing.IsEnabled = _draw.IsEnabled = _plan.Image is not null;
        _apply.IsEnabled = _preview.Count > 0;
        bool single = _selectedChips.Count == 1;
        _mask.IsEnabled = index >= 0;
        _programButton.IsEnabled = single;
        _mask.Content = index >= 0 && _selectedChips.All(chip => chip.Masked) ? "恢复检测" : "屏蔽检测";
        _independent.Content = _selected?.OwnProgram is null ? "复制为独立程序" : "已独立";
        _independent.IsEnabled = single && _selected is { OwnProgram: null };
        _earlier.IsEnabled = single && index > 0;
        _later.IsEnabled = single && index >= 0 && index + 1 < _plan.Chips.Count;
        if (rebuildOverlays) DrawOverlays();
        else ShowSelection();
    }

    private void ShowSelection() => _layout.ShowInspectionRegions(_displayRegions,
        _overlays.Where(pair => _selectedChips.Contains(pair.Value)).Select(pair => pair.Key));

    private void DrawOverlays()
    {
        _overlays.Clear();
        var regions = new List<InspectionRegion>();
        foreach (var c in _plan.Chips)
        {
            string order = c.Masked ? "屏蔽" : $"序 {regions.Count + 1}";
            var r = new InspectionRegion(InspectionRegionKind.Roi, c.Label, c.Bounds)
                { Caption = $"{c.Id:00} · {order}", BrushKey = c.Masked ? "MapSkipBrush" : "MapReadyBrush" };
            _overlays.Add(r, c);
            regions.Add(r);
        }
        foreach (var rect in _preview)
            regions.Add(new(InspectionRegionKind.Mark, "预览", rect) { IsSelectable = false, Caption = "预览", BrushKey = "MapOkBrush" });
        _displayRegions = regions;
        ShowSelection();
    }

    private void ClearPreview()
    {
        _preview.Clear();
        _apply.IsEnabled = false;
        DrawOverlays();
    }

    private void AddExact()
    {
        var valid = InspectionPlan.ArrayBounds(EnteredBox(), _plan.Size, 1, 1, 0, 0);
        if (!_properties.Apply()) return;
        if (valid.Count == 0) { Hint("拼版超出整图边界，请调整起点或宽高。"); return; }
        if (_plan.Chips.Any(c => c.Bounds == valid[0])) { Hint("这个位置已经有相同的拼版。"); return; }
        _selected = _plan.Add(valid[0]);
        Changed();
    }

    private void PreviewArray()
    {
        var proposed = InspectionPlan.ArrayBounds(EnteredBox(), _plan.Size, Value(_rows), Value(_columns), Value(_gapX), Value(_gapY));
        if (!_properties.Apply()) return;
        _preview = proposed;
        if (_preview.Count == 0) Hint("阵列须位于图内，总数最多 1000 个。请检查行列数、起点、尺寸和净间距。");
        else
        {
            var existing = _plan.Chips.Select(c => c.Bounds).ToHashSet();
            _preview.RemoveAll(existing.Contains);
            Hint(_preview.Count == 0 ? "所有位置已有拼版。" : $"将新增 {_preview.Count} 个拼版，确认位置后点击「应用阵列」。");
        }
        _apply.IsEnabled = _preview.Count > 0;
        DrawOverlays();
    }

    private void ApplyArray()
    {
        if (!_properties.Apply() || _preview.Count == 0) return;
        var added = _preview.Select(_plan.Add).ToList();
        _selected ??= added[0];
        Changed();
        Hint($"已新增 {added.Count} 个拼版。");
    }

    private void Sort(bool snake)
    {
        if (!_properties.Apply()) return;
        _plan.Sort(snake);
        Changed();
        Hint(snake ? "已按蛇形顺序排列。" : "已按从上到下、从左到右的顺序排列。");
    }
    private void Move(int offset)
    {
        if (_selected is null || !_properties.Apply()) return;
        int from = _plan.Chips.IndexOf(_selected), to = from + offset;
        if (to < 0 || to >= _plan.Chips.Count) return;
        _plan.Chips.RemoveAt(from);
        _plan.Chips.Insert(to, _selected);
        Changed();
        Hint($"{_selected.Label}已移到第 {to + 1} 位。");
    }

    private void OpenChip()
    {
        if (_selected is not { } c || _plan.Image is null || !_properties.Apply()) return;
        var program = c.OwnProgram ?? _plan.Shared;
        _program.LoadProgram(program, program.Reference ?? PreviewCamera.Crop(_plan.Image, c.Bounds, program.CanvasSize));
        _programContext.Text = $"{c.Label}  ›  AI编程 · {program.Name}（{(c.OwnProgram is null ? "共享程序" : "独立程序")}）";
        SwitchPage(_chipPage);
        _modified = true;
        Hint(c.OwnProgram is null ? "编辑共享程序，所有使用该程序的拼版同步生效。" : $"独立程序仅应用到{c.Label}。");
    }

    private void CommitProgram()
    {
        if (_page != _chipPage || _selected is null) return;
        var program = _program.ReadProgram();
        if (_selected.OwnProgram is null) _plan.Shared = program;
        else _selected.OwnProgram = program;
    }

    private void Save()
    {
        if (string.IsNullOrWhiteSpace(_name.Text) || _plan.Image is null || _plan.Chips.Count == 0)
        { Hint("保存前请填写方案名称、载入整图并添加至少一个拼版。"); return; }
        if (_page == _overview && !_properties.Apply()) return;
        if (_device.Points.Any(p => p.InputError is not null || (p.IsCorner && (p.First.Length == 0) != (p.Second.Length == 0))))
        { Hint("请在整图拍摄中补全点位坐标，或将未使用的点位留空。"); return; }
        CommitProgram();
        _plan.Name = _name.Text.Trim();
        _name.Text = _plan.Name;
        _plan.Points = _device.Points.Select(p => (p.First, p.Second)).ToArray();
        Saved?.Invoke(_plan.Copy());
        _modified = false;
        Hint($"「{_plan.Name}」已保存到本次会话，共 {_plan.Chips.Count} 个拼版。");
    }
}
