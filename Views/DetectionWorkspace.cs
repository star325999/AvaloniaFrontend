using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using AvaloniaFrontend.Controls;
using System.Collections.ObjectModel;
using Dock.Model.Core;

namespace AvaloniaFrontend.Views;

internal sealed class DetectionWorkspace : UserControl
{
    private sealed class Node(string name, string algorithm, string type = "通用")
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
        public List<Node> Children = [];
        public ObservableCollection<Cells> Parameters = [];
        public ObservableCollection<Cells> Thresholds = [];

        public Node Copy()
        {
            var clone = (Node)MemberwiseClone();
            clone.Window = (decimal[])Window.Clone();
            clone.Children = new(Children.Select(child => child.Copy()));
            clone.Parameters = new(Parameters.Select(cell => cell.Copy()));
            clone.Thresholds = new(Thresholds.Select(cell => cell.Copy()));
            return clone;
        }
    }

    private static readonly (string Category, string[] Names)[] BuiltInAlgorithms =
    [
        ("亮度/面积", ["亮度抽取(%)"]), ("几何判定", ["区域包含关系", "相对偏移值", "相对位姿关系"]),
        ("定位/外观", ["彩色模板匹配(RGB)"]), ("定位/焊球", ["焊球抽取(圆拟合)"]),
        ("容器", ["窗口作成"]), ("颜色/面积", ["颜色抽取(HSV)"])
    ];
    private static readonly string[] DetectionTypes = ["通用", "缺件", "芯片缺失", "焊球缺失", "侧立", "偏移", "缺锡", "虚焊", "焊球脱落"];
    private static readonly string[] Conditions = ["始终执行", "父节点OK", "测量值满足", "引用节点OK", "引用测量满足"];
    private static readonly FilePickerFileType JsonFiles = new("配方 JSON") { Patterns = ["*.json"] };

    private readonly List<Node> _roots = [];
    private readonly TreeView _tree = new() { MinWidth = 120 };
    private readonly ImageViewer _image = new();
    private readonly Border _properties = new();
    private readonly TextBlock _status = Ui.Label("检测工作区就绪");
    private readonly TextBlock _summary = Ui.Label("尚未执行检测");
    private readonly PreviewGrid _params = new(false, "参数名", "参数值");
    private readonly PreviewGrid _thresholds = new(false, "测量值", "下限", "上限");
    private readonly PreviewGrid _results = new(true, "检测类型", "算法", "状态", "测量值", "说明");
    private readonly Button _algorithm;
    private Node? _selected;
    private string _recipe = "检测配方";
    private readonly bool _editor;
    private bool _previewImageSelected;
    private readonly DockWorkspace? _dock;
    private readonly IDockable? _imagePane;

    public DetectionWorkspace(bool editor = false)
    {
        _editor = editor;
        _algorithm = Ui.Button("选择算法  ▾", OpenAlgorithms);
        _algorithm.HorizontalAlignment = HorizontalAlignment.Stretch;
        _tree.SelectionChanged += (_, _) => Select(_tree.SelectedItem as TreeViewItem);

        var panelMenu = Ui.Item("面板");
        var toolbar = editor
            ? Ui.Bar(Tool("载入示例", LoadSample), Tool("添加子节点", AddNode), Tool("克隆", Clone), Tool("删除", Delete),
                Tool("升级", () => MoveNode(false)), Tool("降级", () => MoveNode(true)), Tool("算法默认参数", Defaults),
                Tool("旧工具参数", OpenLegacy), Tool("导入配方", async () => await Import()), Tool("导出配方", async () => await Export()),
                Tool("预检测(选图)", async () => await ChooseImage()), Tool("主界面工作区", OpenMainWorkspace))
            : Ui.Bar(Tool("载入示例", LoadSample), Tool("添加子节点", AddNode), Tool("克隆", Clone), Tool("删除", Delete),
                Ui.Divider(), Tool("导入配方", async () => await Import()), Tool("导出配方", async () => await Export()),
                Ui.Divider(), Tool("预检测", async () => await ChooseImage()), new Menu { ItemsSource = new[] { panelMenu } });
        var treePanel = Ui.Frame(Ui.Bar(Tool("导入配方", async () => await Import(_tree)), Tool("导出配方", async () => await Export(_tree)),
            Tool("添加子节点", AddNode), Tool("克隆", Clone), Tool("删除", Delete)), _tree);

        var propertyPanel = Ui.Frame(Ui.Bar(Ui.Label("算法："), _algorithm), new ScrollViewer { Content = _properties },
            Ui.Bar(Tool("默认参数", Defaults), Tool("旧工具参数", OpenLegacy)));
        var parameterPanel = Ui.Frame(null, _params, Ui.Bar(Tool("添加参数", () => AddRow(false)), Tool("删除参数", _params.RemoveSelected)));
        var thresholdPanel = Ui.Frame(null, _thresholds, Ui.Bar(Tool("添加阈值", () => AddRow(true)), Tool("删除阈值", _thresholds.RemoveSelected)));
        var resultPanel = Ui.Frame(new Border { Padding = new Thickness(9, 4), Child = _summary }, _results);
        if (editor)
        {
            var tabs = new TabControl { ItemsSource = new[] { Tab("参数", parameterPanel), Tab("阈值", thresholdPanel), Tab("预检测", resultPanel) }, SelectedIndex = 0 };
            var right = Ui.Split(propertyPanel, tabs, "260", "*", true);
            Content = Ui.Frame(toolbar, Ui.Split(treePanel, right, "350", "*"), Ui.Status(_status));
        }
        else
        {
            var imagePanel = Ui.Frame(Ui.Bar(Tool("选择图片", async () => await ChooseImage()), Tool("适应窗口", _image.Fit),
                Tool("放大", () => _image.Zoom(1.25)), Tool("缩小", () => _image.Zoom(.8))), _image);
            var tree = DockWorkspace.Tool("tree", "检测树", treePanel);
            var image = DockWorkspace.Tool("image", "图像", imagePanel);
            _imagePane = image;
            var properties = DockWorkspace.Tool("properties", "属性/算法", propertyPanel);
            var parameters = DockWorkspace.Tool("parameters", "参数", parameterPanel);
            var thresholds = DockWorkspace.Tool("thresholds", "阈值", thresholdPanel);
            var results = DockWorkspace.Tool("results", "结果", resultPanel);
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
            _dock = new DockWorkspace("inspection-workspace", layout, tree, image, properties, parameters, thresholds, results);
            _dock.SetViewMenu(panelMenu);
            Content = Ui.Frame(toolbar, _dock, Ui.Status(_status));
        }
        RefreshTree();
    }

    internal void CloseFloatingWindows() => _dock?.CloseFloatingWindows();

    private static TabItem Tab(string title, Control content) => new() { Header = title, Content = content };
    private static Button Tool(string label, Action action) => Ui.Button(label, action, true);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (control && e.Key == Key.O) _ = Import();
        else if (control && e.Key == Key.S) _ = Export();
        else if (control && e.Key == Key.I) _ = ChooseImage();
        else if (e.Key == Key.F5) Preview();
        else return;
        e.Handled = true;
    }

    private void RefreshTree(Node? selected = null)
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
        _tree.SelectedItem = selection ?? _tree.Items.OfType<TreeViewItem>().FirstOrDefault();
        Select(_tree.SelectedItem as TreeViewItem);
        _status.Text = $"配方：{_recipe}，根节点 {_roots.Count} 个";
    }

    private static string Heading(Node node) => $"{(node.Enabled ? "✓" : "□")} {(node.Name.Length > 0 ? node.Name : node.Type)} [{node.Algorithm}]";

    private void Select(TreeViewItem? item)
    {
        _selected = item?.Tag as Node;
        _algorithm.Content = (_selected?.Algorithm ?? "选择算法") + "  ▾";
        _params.Use(_selected?.Parameters);
        _thresholds.Use(_selected?.Thresholds);
        _properties.Child = _selected is { } node && item is not null ? PropertyFields(node, item) : null;
    }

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
            ("算法", Ui.Button(node.Algorithm, OpenAlgorithms)), ("启用", Check(node.Enabled, v => { node.Enabled = v; item.Header = Heading(node); })));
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
        if (_selected is not { } selected) return;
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
        if (node.Algorithm == name) return;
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
        var node = new Node("新检测项", "窗口作成") { Window = [0, 0, 0, 60, 40] };
        (_selected?.Children ?? _roots).Add(node);
        RefreshTree(node);
    }

    private void Clone()
    {
        if (_selected is not { } original) return;
        var list = Siblings(original, _roots)!;
        var clone = original.Copy();
        list.Add(clone);
        RefreshTree(clone);
    }

    private async void Delete()
    {
        if (_selected is not { } selected || !await Ui.Confirm(TopLevel.GetTopLevel(_tree) as Window ?? Ui.Owner(this),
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
        if (_selected is not { } node) return;
        var row = threshold ? new Cells("匹配度", "0", "1") : new Cells("新参数", "");
        (threshold ? node.Thresholds : node.Parameters).Add(row);
        (threshold ? _thresholds : _params).SelectedItem = row;
    }

    private void Defaults()
    {
        if (_selected is { } node) Seed(node);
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
        if (_selected is not { } node) return;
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
            _previewImageSelected = await Ui.Open(this, "选择检测图片", Ui.Images, FilePickerFileTypes.All) is not null;
        else
        {
            var attached = TopLevel.GetTopLevel(_image) is Window;
            var opened = await _image.Open(attached ? _image : this) is not null;
            _previewImageSelected = opened || _image.HasImage;
            if (opened && !attached && _imagePane is { } pane) _dock?.ShowPane(pane);
        }
        if (_previewImageSelected) Preview();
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
            main.ShowDetectionWorkspace();
            break;
        }
    }
}
