using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using AvaloniaFrontend.Controls;
using AvaloniaFrontend.Models;
using System.Collections.ObjectModel;
using Dock.Model.Core;

using Node = AvaloniaFrontend.Models.ProgramNode;

namespace AvaloniaFrontend.Views;

internal sealed class DetectionWorkspace : UserControl
{
    internal const string DockGroup = "inspection-workspace";

    private static readonly (string Category, string[] Names)[] BuiltInAlgorithms =
    [
        ("亮度/面积", ["亮度抽取(%)"]), ("几何判定", ["区域包含关系", "相对偏移值", "相对位姿关系"]),
        ("定位/外观", ["彩色模板匹配(RGB)"]), ("定位/焊球", ["焊球抽取(圆拟合)"]),
        ("容器", ["窗口作成"]), ("颜色/面积", ["颜色抽取(HSV)"])
    ];
    private static readonly string[] DetectionTypes = ["通用", "缺件", "芯片缺失", "焊球缺失", "侧立", "偏移", "缺锡", "虚焊", "焊球脱落"];
    private static readonly string[] Conditions = ["始终执行", "父节点OK", "测量值满足", "引用节点OK", "引用测量满足"];
    private static readonly FilePickerFileType JsonFiles = new("配方 JSON") { Patterns = ["*.json"] };

    private List<Node> _roots = [];
    private readonly TreeView _tree = new() { MinWidth = 120 };
    private readonly ImageViewer _image;
    private readonly Border _properties = new();
    private readonly TextBlock _status = Ui.Label("AI编程就绪");
    private readonly TextBlock _summary = Ui.Label("尚未执行检测");
    private readonly PreviewGrid _params = new(false, "参数名", "参数值");
    private readonly PreviewGrid _thresholds = new(false, "测量值", "下限", "上限");
    private readonly PreviewGrid _results = new(true, "检测类型", "算法", "状态", "测量值", "说明");
    private readonly Button _algorithm;
    private readonly Button _addNode;
    private readonly Button _drawRoi;
    private readonly Button _drawMark;
    private bool _selectingFromCanvas;
    private Node? _selected;
    private string _recipe = "检测配方";
    private readonly bool _editor;
    private bool _previewImageSelected;
    private readonly DockWorkspace? _dock;
    private byte[]? _reference;
    private int _nextRoi = 1;
    private int _nextMark = 1;

    public DetectionWorkspace(bool editor = false)
    {
        _editor = editor;
        _image = new ImageViewer(inspectionRegions: !editor);
        _algorithm = Ui.Button("选择算法  ▾", OpenAlgorithms);
        _algorithm.HorizontalAlignment = HorizontalAlignment.Stretch;
        _addNode = Tool(editor ? "添加子节点" : "添加算法", AddNode);
        _drawRoi = Tool("ROI", () => BeginRegion(InspectionRegionKind.Roi));
        _drawMark = Tool("Mark", () => BeginRegion(InspectionRegionKind.Mark));
        _tree.SelectionChanged += (_, _) =>
        {
            if (!_selectingFromCanvas) Select(_tree.SelectedItem as TreeViewItem);
        };

        var treePanel = Ui.Frame(Ui.Bar(Tool("导入配方", async () => await Import(_tree)), Tool("导出配方", async () => await Export(_tree)),
            _addNode, Tool("克隆", Clone), Tool("删除", Delete)), _tree);

        var propertyPanel = Ui.Frame(Ui.Bar(Ui.Label("算法："), _algorithm), new ScrollViewer { Content = _properties },
            Ui.Bar(Tool("默认参数", Defaults), Tool("旧工具参数", OpenLegacy)));
        var parameterPanel = Ui.Frame(null, _params, Ui.Bar(Tool("添加参数", () => AddRow(false)), Tool("删除参数", _params.RemoveSelected)));
        var thresholdPanel = Ui.Frame(null, _thresholds, Ui.Bar(Tool("添加阈值", () => AddRow(true)), Tool("删除阈值", _thresholds.RemoveSelected)));
        var resultPanel = Ui.Frame(new Border { Padding = new Thickness(9, 4), Child = _summary }, _results);
        if (editor)
        {
            var toolbar = Ui.Bar(Tool("载入示例", LoadSample), Tool("添加子节点", AddNode), Tool("克隆", Clone), Tool("删除", Delete),
                Tool("升级", () => MoveNode(false)), Tool("降级", () => MoveNode(true)), Tool("算法默认参数", Defaults),
                Tool("旧工具参数", OpenLegacy), Tool("导入配方", async () => await Import()), Tool("导出配方", async () => await Export()),
                Tool("预检测(选图)", async () => await ChooseImage()), Tool("主界面工作区", OpenMainWorkspace));
            var tabs = new TabControl { ItemsSource = new[] { Tab("参数", parameterPanel), Tab("阈值", thresholdPanel), Tab("预检测", resultPanel) }, SelectedIndex = 0 };
            var right = Ui.Split(propertyPanel, tabs, "260", "*", true);
            Content = Ui.Frame(toolbar, Ui.Split(treePanel, right, "350", "*"), Ui.Status(_status));
        }
        else
        {
            _summary.Text = "暂无检测结果";
            _drawRoi.IsEnabled = _drawMark.IsEnabled = false;
            _image.ConfirmImageReplacement = ConfirmImageReplacement;
            _image.ImageChanged += OnImageChanged;
            _image.InspectionRegionDrawn += AddRegion;
            _image.FileImageLoaded += bytes => _reference = bytes;
            _image.RegionsPicked += PickRegions;
            _image.RegionsEdited += UpdateRegions;
            _image.DeleteRegionsRequested += DeleteRegions;
            _tree.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Delete || e.KeyModifiers != KeyModifiers.None || _selected?.Region is not { } region) return;
                DeleteRegions([region]);
                e.Handled = true;
            };
            _image.InspectionDrawingEnded += EndRegionDrawing;
            var imagePanel = Ui.Frame(Ui.Bar(Tool("选择图片", async () => await ChooseImage()), Tool("适应窗口", _image.Fit),
                Tool("放大", () => _image.Zoom(1.25)), Tool("缩小", () => _image.Zoom(.8)), Ui.Divider(), _drawRoi, _drawMark), _image);
            var tree = FixedPanel("tree", "检测树", treePanel);
            var image = FixedPanel("image", "图像", imagePanel);
            var properties = FixedPanel("properties", "属性/算法", propertyPanel);
            var parameters = FixedPanel("parameters", "参数", parameterPanel);
            var thresholds = FixedPanel("thresholds", "阈值", thresholdPanel);
            var results = FixedPanel("results", "结果", resultPanel);
            var details = DockWorkspace.Split(Dock.Model.Core.Orientation.Vertical,
                DockWorkspace.Tools(properties, Alignment.Right, .4),
                DockWorkspace.Tools(parameters, Alignment.Right, .3),
                DockWorkspace.Tools(thresholds, Alignment.Right, .3));
            details.Proportion = .24;
            var workArea = DockWorkspace.Split(Dock.Model.Core.Orientation.Horizontal,
                DockWorkspace.Tools(tree, Alignment.Left, .19), DockWorkspace.Tools(image, Alignment.Left, .57), details);
            workArea.Proportion = .8;
            var layout = DockWorkspace.Split(Dock.Model.Core.Orientation.Vertical,
                workArea, DockWorkspace.Tools(results, Alignment.Bottom, .2));
            _dock = new DockWorkspace(DockGroup, layout, fixedPanels: true,
                tree, image, properties, parameters, thresholds, results);
            Content = Ui.Frame(null, _dock, Ui.Status(_status));
        }
        RefreshTree();
    }

    internal void LoadProgram(ChipProgram program, byte[] croppedImage)
    {
        using var stream = new MemoryStream(program.Reference ?? croppedImage, writable: false);
        // Detach the previous draft before ImageChanged clears the active reference.
        _roots = [];
        _image.Load(stream);
        _reference = program.Reference;
        _roots = program.Roots;
        _nextRoi = program.NextRoi;
        _nextMark = program.NextMark;
        RefreshTree();
    }

    internal ChipProgram ReadProgram() => new()
    {
        Reference = _reference,
        CanvasSize = _image.ImageSize,
        Roots = _roots,
        NextRoi = _nextRoi,
        NextMark = _nextMark
    };

    internal void CloseFloatingWindows() => _dock?.CloseFloatingWindows();

    private static IDockable FixedPanel(string id, string title, Control content)
    {
        var tool = DockWorkspace.Tool(id, title, content);
        tool.CanClose = false;
        tool.CanFloat = false;
        tool.CanDrag = false;
        tool.CanDrop = false;
        return tool;
    }

    private static TabItem Tab(string title, Control content) => new() { Header = title, Content = content };
    private static Button Tool(string label, Action action) => Ui.Button(label, action, true);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (control && e.Key == Key.O) _ = Import();
        else if (control && e.Key == Key.S) _ = Export();
        else if (control && e.Key == Key.I) _ = ChooseImage();
        else if (_editor && e.Key == Key.F5) Preview();
        else return;
        e.Handled = true;
    }

    private void RefreshTree(Node? selected = null, bool clearSelection = false)
    {
        _tree.Items.Clear();
        TreeViewItem? selection = null;
        TreeViewItem Create(Node node)
        {
            var item = new TreeViewItem { Header = Heading(node), Tag = node, IsExpanded = true };
            if (node == selected) selection = item;
            foreach (var child in node.Children) item.Items.Add(Create(child));
            return item;
        }
        foreach (var node in _roots) _tree.Items.Add(Create(node));
        _tree.SelectedItem = clearSelection ? null : selection ?? _tree.Items.OfType<TreeViewItem>().FirstOrDefault();
        Select(_tree.SelectedItem as TreeViewItem);
        _status.Text = $"配方：{_recipe}，根节点 {_roots.Count} 个";
    }

    private static string Heading(Node node) => node.Region?.Name ??
        $"{(node.Enabled ? "✓" : "□")} {(node.Name.Length > 0 ? node.Name : node.Type)} [{AlgorithmLabel(node)}]";

    private static string AlgorithmLabel(Node? node) => string.IsNullOrEmpty(node?.Algorithm) ? "选择算法" : node.Algorithm;

    private void Select(TreeViewItem? item, IReadOnlyList<InspectionRegion>? selection = null)
    {
        _selected = item?.Tag as Node;
        var region = _selected?.Region;
        var algorithm = region is null ? _selected : null;
        var currentRegion = _editor ? null : RegionNodeFor(_selected);
        _addNode.IsEnabled = _editor || currentRegion is not null;
        _algorithm.IsEnabled = algorithm is not null;
        _algorithm.Content = AlgorithmLabel(algorithm) + "  ▾";
        _params.Use(algorithm?.Parameters);
        _thresholds.Use(algorithm?.Thresholds);
        _properties.Child = region is not null ? RegionProperties(region) :
            algorithm is not null && item is not null ? PropertyFields(algorithm, item) : null;
        if (!_editor)
        {
            selection ??= currentRegion?.Region is { } r ? [r] : [];
            _image.ShowInspectionRegions(_roots.Select(root => root.Region!).ToArray(), selection);
            _status.Text = selection.Count switch
            {
                0 => "Ctrl 点选或拖框可多选区域。",
                1 => $"{selection[0].Name} · 拖动框内移动，拖动边角缩放，Delete 删除。",
                _ => $"已选 {selection.Count} 个区域，可拖动或按 Delete 删除。"
            };
        }
    }

    private Node? RegionNodeFor(Node? node) => node switch
    {
        null => null,
        { Region: not null } => node,
        _ => _roots.Find(root => root.Children.Contains(node))
    };

    private static Control RegionProperties(InspectionRegion region) =>
        new Border { Padding = new Thickness(8), Child = Ui.Form(
            ("区域", Ui.Label(region.Name)),
            ("类型", Ui.Label(region.Kind == InspectionRegionKind.Mark ? "Mark" : "ROI")),
            ("X (px)", Ui.Label(region.Bounds.X.ToString())),
            ("Y (px)", Ui.Label(region.Bounds.Y.ToString())),
            ("宽度 (px)", Ui.Label(region.Bounds.Width.ToString())),
            ("高度 (px)", Ui.Label(region.Bounds.Height.ToString()))) };

    private Control PropertyFields(Node node, TreeViewItem item)
    {
        var pane = new StackPanel { Margin = new Thickness(6), Spacing = 7 };
        void Group(string heading, params (string Label, Control Field)[] fields) => pane.Children.Add(Ui.Pane(heading, new Border { Padding = new Thickness(5), Child = Ui.Form(fields) }));
        TextBox Text(string value, Action<string> update)
        {
            var field = new TextBox { Text = value, MinWidth = 55 };
            field.TextChanged += (_, _) => update(field.Text ?? "");
            return field;
        }
        ComboBox Combo(string[] choices, string value, Action<string> change)
        {
            var field = Ui.Combo(choices, Array.IndexOf(choices, value));
            field.SelectionChanged += (_, _) => { if (field.SelectedItem is string next) change(next); };
            return field;
        }
        CheckBox Check(bool current, Action<bool> change)
        {
            var field = new CheckBox { IsChecked = current };
            field.IsCheckedChanged += (_, _) => change(field.IsChecked == true);
            return field;
        }
        Group("基本", ("名称", Text(node.Name, v => { node.Name = v; item.Header = Heading(node); })),
            ("检测类型", Combo(DetectionTypes, node.Type, v => { node.Type = v; item.Header = Heading(node); })),
            ("算法", Ui.Button(AlgorithmLabel(node), OpenAlgorithms)), ("启用", Check(node.Enabled, v => { node.Enabled = v; item.Header = Heading(node); })));
        Group("执行条件", ("执行策略", Combo(Conditions, node.Condition, v => node.Condition = v)),
            ("条件测量值", Text(node.Measurement, v => node.Measurement = v)), ("条件下限", Text(node.Lower, v => node.Lower = v)),
            ("条件上限", Text(node.Upper, v => node.Upper = v)), ("输入引用", Text(node.Reference, v => node.Reference = v)));
        Group("窗口", new[] { "X(列)", "Y(行)", "角度(度)", "长度1", "长度2" }.Select((label, i) =>
        {
            var number = new NumericUpDown { Value = node.Window[i], Minimum = -100000, Maximum = 100000 };
            number.ValueChanged += (_, _) => node.Window[i] = number.Value ?? 0;
            return (label, (Control)number);
        }).ToArray());
        Group("结果", ("参与NG判定", Check(node.Ng, v => node.Ng = v)), ("输出检测值", Check(node.Output, v => node.Output = v)));
        return pane;
    }

    private void OpenAlgorithms()
    {
        if (_selected is not { Region: null } selected) return;
        var choices = BuiltInAlgorithms.Concat(LegacyDialogs.Tools.GroupBy(tool => tool.Category)
            .Select(group => (group.Key, group.Select(tool => tool.Name).ToArray())))
            .OrderBy(group => group.Item1, StringComparer.Ordinal)
            .Select(group => Ui.Menu(group.Item1, group.Item2.Order(StringComparer.Ordinal).Select(name =>
                new MenuItem { Header = name, ToggleType = MenuItemToggleType.Radio, IsChecked = selected.Algorithm == name,
                    Command = new SelectAlgorithmCommand(() => ChooseAlgorithm(selected, name)) }).Cast<object>().ToArray())).ToArray();
        var popup = new MenuFlyout { ItemsSource = choices };
        popup.ShowAt(_algorithm);
    }

    private void ChooseAlgorithm(Node node, string name)
    {
        if (node.Algorithm == name || _selected != node) return;
        node.Algorithm = name;
        Seed(node);
        if (_tree.SelectedItem is TreeViewItem item)
        {
            item.Header = Heading(node);
            Select(item);
        }
        _status.Text = $"已切换算法：{name}";
    }

    private sealed class SelectAlgorithmCommand(Action action) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => action();
    }

    private void AddNode()
    {
        if (!_editor)
        {
            if (RegionNodeFor(_selected) is not { } parent) return;
            var algorithm = new Node($"算法 {parent.NextAlgorithm++}", "");
            parent.Children.Add(algorithm);
            RefreshTree(algorithm);
            return;
        }
        var node = new Node("新检测项", "窗口作成") { Window = [0, 0, 0, 60, 40] };
        (_selected?.Children ?? _roots).Add(node);
        RefreshTree(node);
    }

    private void Clone()
    {
        if (_selected is not { } original) return;
        var list = Siblings(original, _roots)!;
        var clone = original.Copy();
        if (original.Region is { } region)
        {
            clone.Region = CreateRegion(region.Kind, region.Bounds);
            clone.Name = clone.Region.Name;
        }
        list.Add(clone);
        RefreshTree(clone);
    }

    private void Delete() => DeleteNode(_selected);

    private void DeleteRegions(IReadOnlyCollection<InspectionRegion> regions)
    {
        var remove = regions.ToHashSet();
        int count = _roots.RemoveAll(root => root.Region is { } region && remove.Contains(region));
        RefreshTree(clearSelection: true);
        _status.Text = $"已删除 {count} 个区域。";
    }

    private async void DeleteNode(Node? selected)
    {
        if (selected is null) return;
        if (selected.Region is null && !await Ui.Confirm(TopLevel.GetTopLevel(_tree) as Window ?? Ui.Owner(this),
            "删除节点", $"删除“{selected.Name}”及其子节点？")) return;
        Siblings(selected, _roots)?.Remove(selected);
        RefreshTree();
    }

    private void MoveNode(bool lower)
    {
        if (_selected is not { } selected || Siblings(selected, _roots) is not { } list) return;
        if (lower)
        {
            var index = list.IndexOf(selected);
            if (index == 0) return;
            list[index - 1].Children.Add(selected);
            list.RemoveAt(index);
        }
        else
        {
            var parent = Descendants(_roots).FirstOrDefault(node => node.Children == list);
            if (parent is null || Siblings(parent, _roots) is not { } parents) return;
            list.Remove(selected);
            parents.Insert(parents.IndexOf(parent) + 1, selected);
        }
        RefreshTree(selected);
    }

    private static IEnumerable<Node> Descendants(IEnumerable<Node> nodes) => nodes.SelectMany(node => new[] { node }.Concat(Descendants(node.Children)));

    private static List<Node>? Siblings(Node node, List<Node> list)
    {
        if (list.Contains(node)) return list;
        return list.Select(child => Siblings(node, child.Children)).FirstOrDefault(found => found is not null);
    }

    private void AddRow(bool threshold)
    {
        if (_selected is not { Region: null } node) return;
        var row = threshold ? new Cells("匹配度", "0", "1") : new Cells("新参数", "");
        (threshold ? node.Thresholds : node.Parameters).Add(row);
        (threshold ? _thresholds : _params).SelectedItem = row;
    }

    private void Defaults()
    {
        if (_selected is { Region: null } node) Seed(node);
    }

    private static void Seed(Node node)
    {
        var values = node.Algorithm switch
        {
            "彩色模板匹配(RGB)" => new[] { new Cells("模板图片", ""), new Cells("模板X", "0"), new Cells("模板Y", "0"), new Cells("模板宽", "0"), new Cells("模板高", "0"), new Cells("最小匹配分数", "0.5"), new Cells("搜索角度", "15"), new Cells("金字塔层数", "4"), new Cells("对比度", "30") },
            "颜色抽取(HSV)" => [new("色调下限", "0"), new("色调上限", "255"), new("饱和度下限", "30"), new("饱和度上限", "255"), new("亮度下限", "30"), new("亮度上限", "255")],
            "亮度抽取(%)" => [new("灰度下限", "0"), new("灰度上限", "120")],
            "相对偏移值" => [new("名义X", "0"), new("名义Y", "0"), new("名义角度", "0")],
            "相对位姿关系" => [new("节点A", ""), new("节点B", "")],
            "区域包含关系" => [new("对象节点", ""), new("区域节点", "")],
            "窗口作成" => [new("偏移X", "0"), new("偏移Y", "0"), new("偏移角度", "0")],
            "焊球抽取(圆拟合)" => [new("焊球直径", "110"), new("直径公差", "20"), new("边缘低阈值", "20"), new("边缘高阈值", "40"),
                new("平滑系数", "1"), new("最小边缘长度", "80"), new("最大圆心偏移", "100"), new("最小圆度", "0.3")],
            _ => Array.Empty<Cells>()
        };
        foreach (var value in values)
            if (!node.Parameters.Any(current => current[0] == value[0])) node.Parameters.Add(value);
    }

    private async void OpenLegacy()
    {
        if (_selected is not { Region: null } node) return;
        var tool = LegacyDialogs.Tools.FirstOrDefault(entry => entry.Name == node.Algorithm);
        var owner = Ui.Owner(_algorithm);
        if (tool is not null) await LegacyDialogs.Show(owner, tool.Form);
        else await Ui.Message(owner, "旧工具参数", "当前算法没有旧工具参数窗口。");
    }

    private void LoadSample()
    {
        static Node Sample(string name, string algorithm, string type, decimal[] window, params Node[] children)
        {
            var node = new Node(name, algorithm, type) { Children = [..children], Window = window };
            Seed(node);
            return node;
        }
        static void Parameter(Node node, string name, string value) => node.Parameters.First(cell => cell[0] == name)[1] = value;
        static void Threshold(Node node, string name, string lower, string upper = "1.7976931348623157E+308") => node.Thresholds.Add(new(name, lower, upper));

        var missing = Sample("缺件", "颜色抽取(HSV)", "缺件", [0, 0, 0, 60, 45]);
        Threshold(missing, "面积占比", "0.25");
        var side = Sample("侧立", "彩色模板匹配(RGB)", "侧立", [0, 0, 0, 60, 45]);
        Parameter(side, "最小匹配分数", "0.60");
        Threshold(side, "匹配度", "0.60");
        var rgb = Sample("通用", "彩色模板匹配(RGB)", "通用", [200, 160, 0, 120, 90], missing, side);
        Parameter(rgb, "最小匹配分数", "0.45");
        Threshold(rgb, "匹配度", "0.45");

        var offset = Sample("偏移", "相对偏移值", "偏移", [0, 0, 0, 10, 10]);
        Parameter(offset, "名义X", "430");
        Parameter(offset, "名义Y", "160");
        Threshold(offset, "偏移距离", "-1.7976931348623157E+308", "1.0");
        var solder = Sample("缺锡", "颜色抽取(HSV)", "缺锡", [0, 0, 0, 45, 30]);
        Threshold(solder, "面积占比", "0.15");
        var cold = Sample("虚焊", "亮度抽取(%)", "虚焊", [0, 0, 0, 45, 30]);
        Threshold(cold, "面积占比", "0.20");
        var window = Sample("通用", "窗口作成", "通用", [0, 0, 0, 70, 50], solder, cold);
        var body = Sample("通用", "彩色模板匹配(RGB)", "通用", [430, 160, 0, 120, 90], offset, window);
        Parameter(body, "最小匹配分数", "0.45");
        Threshold(body, "匹配度", "0.45");
        var root = Sample("电容", "窗口作成", "通用", [0, 0, 0, 0, 0], rgb, body);
        root.Ng = false;
        root.Parameters.Clear();
        _roots.Clear();
        _roots.Add(root);
        _recipe = "电容检测示例";
        RefreshTree(root);
    }

    private async Task Import(Control? owner = null)
    {
        var file = await Ui.Open(owner ?? this, "导入配方", JsonFiles);
        if (file is not null) _status.Text = $"已选择配方：{file.Name}（界面预览）";
    }

    private async Task Export(Control? owner = null)
    {
        var file = await Ui.Save(owner ?? this, "导出配方", _recipe + ".json", "json", JsonFiles);
        if (file is not null) _status.Text = $"已确认导出位置：{file.Name}（界面预览）";
    }

    private async Task ChooseImage()
    {
        if (_editor)
        {
            _previewImageSelected = await Ui.Open(this, "选择检测图片", Ui.Images, FilePickerFileTypes.All) is not null;
            if (_previewImageSelected) Preview();
        }
        else
        {
            await _image.Open(this);
        }
    }

    private Task<bool> ConfirmImageReplacement() => _roots.Count == 0
        ? Task.FromResult(true)
        : Ui.Confirm(Ui.Owner(this), "更换参考图", "更换参考图会清空当前 ROI、Mark 及其算法。继续更换？");

    private void OnImageChanged()
    {
        _reference = null;
        _roots.Clear();
        _nextRoi = _nextMark = 1;
        _drawRoi.IsEnabled = _drawMark.IsEnabled = true;
        RefreshTree();
        _status.Text = "参考图已载入。选择 ROI 或 Mark 后在图上框选。";
    }

    private void BeginRegion(InspectionRegionKind kind)
    {
        if (!_image.HasImage) return;
        _image.DrawInspectionRegion(kind);
        (kind == InspectionRegionKind.Mark ? _drawMark : _drawRoi).Classes.Add("primary");
        _status.Text = kind == InspectionRegionKind.Mark ? "拖动鼠标框选 Mark" : "拖动鼠标框选 ROI";
    }

    private void EndRegionDrawing()
    {
        _drawRoi.Classes.Remove("primary");
        _drawMark.Classes.Remove("primary");
        _status.Text = "选择 ROI 或 Mark 后在图上框选。";
    }

    private InspectionRegion CreateRegion(InspectionRegionKind kind, PixelRect bounds) =>
        new(kind, kind == InspectionRegionKind.Mark ? $"Mark {_nextMark++}" : $"ROI {_nextRoi++}", bounds);

    private void AddRegion(InspectionRegionKind kind, PixelRect bounds)
    {
        var region = CreateRegion(kind, bounds);
        var node = new Node(region.Name, "") { Region = region };
        _roots.Add(node);
        RefreshTree(node);
    }

    private void PickRegions(IReadOnlyList<InspectionRegion> regions)
    {
        var primary = regions.LastOrDefault();
        var item = _tree.Items.OfType<TreeViewItem>().FirstOrDefault(entry =>
            primary is not null && entry.Tag is Node node && node.Region == primary);
        _selectingFromCanvas = true;
        try { _tree.SelectedItem = item; }
        finally { _selectingFromCanvas = false; }
        Select(item, regions);
    }

    private void UpdateRegions(IReadOnlyDictionary<InspectionRegion, PixelRect> changes)
    {
        var moved = new List<InspectionRegion>();
        foreach (var root in _roots)
        {
            if (root.Region is not { } region || !changes.TryGetValue(region, out var bounds)) continue;
            root.Region = region with { Bounds = bounds };
            moved.Add(root.Region);
        }
        Select(_tree.SelectedItem as TreeViewItem, moved);
    }

    private void Preview()
    {
        var selected = _image.HasImage || _previewImageSelected;
        _status.Text = !selected ? "请先选择检测图片" : "已载入检测图片（界面预览）";
        if (selected) _summary.Text = "预检测结果预览";
    }

    private void OpenMainWorkspace()
    {
        for (WindowBase? window = Ui.Owner(this); window is not null; window = (window as Window)?.Owner)
        {
            if (window is not MainWindow main) continue;
            main.ShowAiProgramming();
            break;
        }
    }
}
