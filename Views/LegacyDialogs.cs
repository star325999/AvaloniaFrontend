using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using AvaloniaFrontend.Controls;
using System.Globalization;
using System.Text.Json;

namespace AvaloniaFrontend.Views;

internal static class LegacyDialogs
{
    private sealed class LayoutFile
    {
        public Dictionary<string, LayoutPart> Forms { get; init; } = [];
        public Tool[] Tools { get; init; } = [];
    }

    internal sealed record Tool(string Name, string Category, string Form);
    private sealed record PropertyField(string Name, string Type, string Category, string Description, bool ReadOnly);

    private sealed class LayoutPart
    {
        public string Kind { get; init; } = "";
        public string Text { get; init; } = "";
        public string ToolTipText { get; init; } = "";
        public string HeaderText { get; init; } = "";
        public string Dock { get; init; } = "";
        public string Anchor { get; init; } = "";
        public bool ReadOnly { get; init; }
        public bool Multiline { get; init; }
        public bool Enabled { get; init; } = true;
        public bool Visible { get; init; } = true;
        public bool Checked { get; init; }
        public bool ShowToolbar { get; init; } = true;
        public int X { get; init; }
        public int Y { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public int TabIndex { get; init; }
        public int DecimalPlaces { get; init; }
        public decimal? Minimum { get; init; }
        public decimal? Maximum { get; init; }
        public decimal Value { get; init; }
        public string[] Controls { get; init; } = [];
        public string[] Items { get; init; } = [];
        public string[] DropDownItems { get; init; } = [];
        public string[] Columns { get; init; } = [];
        public string[] Choices { get; init; } = [];
        public Dictionary<string, LayoutPart> Parts { get; init; } = [];
        public PropertyField[] Fields { get; init; } = [];
    }

    private static readonly Lazy<LayoutFile> Source = new(() =>
    {
        using var stream = AssetLoader.Open(new Uri("avares://AvaloniaFrontend/Preview/LegacyForms.json"));
        return JsonSerializer.Deserialize<LayoutFile>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    });

    public static IReadOnlyList<Tool> Tools => Source.Value.Tools;

    public static async Task Show(Window owner, string name)
    {
        if (name == "DetectionTreeForm")
        {
            var editor = Ui.Window("检测树配方编辑器", null, 1120, 720);
            editor.Content = Ui.Frame(null, new DetectionWorkspace(editor: true), Ui.Status(Ui.Row(
                Ui.Button("确定", editor.Close), Ui.Button("取消", editor.Close))));
            await editor.ShowDialog(owner);
            return;
        }
        if (!Source.Value.Forms.TryGetValue(name, out var layout))
        {
            await Ui.Message(owner, "旧工具参数", "当前算法没有独立的参数窗体。");
            return;
        }
        var form = Ui.Window(layout.Text, new Border(), layout.Width, layout.Height);
        var builder = new LayoutBuilder(form, layout);
        form.Content = builder.Build();
        form.MinWidth = Math.Min(300, layout.Width);
        form.MinHeight = Math.Min(220, layout.Height);
        await form.ShowDialog(owner);
    }

    private sealed class LayoutBuilder(Window window, LayoutPart layout)
    {
        private readonly List<ImageViewer> _viewers = [];
        private readonly List<TextBlock> _messages = [];
        private readonly Dictionary<string, Control> _controls = [];
        private PreviewGrid? _points;
        private ImageViewer? _original;
        private ListBox? _loadedImages;
        private IReadOnlyList<IStorageFile> _imageFiles = [];

        public Control Build()
        {
            var body = Children(layout);
            foreach (var (sliderName, labelName) in new[] { ("trackBarMin", "lbThresholdMin"), ("trackBarMax", "lbThresholdMax"), ("trackBarAreaMin", "lbAreaMin"), ("trackBarAreaMax", "lbAreaMax") })
                if (_controls.GetValueOrDefault(sliderName) is Slider slider && _controls.GetValueOrDefault(labelName) is TextBlock label)
                    slider.ValueChanged += (_, _) => label.Text = slider.Value.ToString("0", CultureInfo.CurrentCulture);
            return new ScrollViewer
            {
                Content = body,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
            };
        }

        private Control Children(LayoutPart parent)
        {
            var canvas = new LayoutCanvas(parent);
            foreach (var name in parent.Controls.Where(layout.Parts.ContainsKey).Reverse())
            {
                var definition = layout.Parts[name];
                var control = ControlFor(name, definition);
                _controls[name] = control;
                control.IsEnabled = definition.Enabled;
                control.IsVisible = definition.Visible;
                if (definition.ToolTipText.Length > 0) ToolTip.SetTip(control, definition.ToolTipText);
                if (control is InputElement input) input.TabIndex = definition.TabIndex;
                canvas.Add(control, definition);
            }
            return canvas;
        }

        private Control ControlFor(string name, LayoutPart part)
        {
            switch (part.Kind)
            {
                case "Label": return new TextBlock { Text = part.Text, VerticalAlignment = VerticalAlignment.Center };
                case "Button":
                    var button = Ui.Button(part.Text, async () => await Handle(part.Text));
                    button.IsDefault = part.Text is "确定" or "确认";
                    button.IsCancel = part.Text == "取消";
                    button.HorizontalContentAlignment = HorizontalAlignment.Center;
                    button.Padding = new Thickness(3, 0);
                    return button;
                case "CheckBox": return new CheckBox { Content = part.Text, IsChecked = part.Checked, Padding = new Thickness(2, 0) };
                case "TextBox": return new TextBox { Text = part.Text, IsReadOnly = part.ReadOnly, AcceptsReturn = part.Multiline, Padding = new Thickness(4, 0) };
                case "NumericUpDown": return new NumericUpDown { Value = part.Value, Minimum = part.Minimum ?? 0,
                    Maximum = part.Maximum ?? 100, FormatString = part.DecimalPlaces > 0 ? $"F{part.DecimalPlaces}" : "0", Padding = new Thickness(2, 0) };
                case "TrackBar":
                    var slider = new Slider { Minimum = (double)(part.Minimum ?? 0), Maximum = (double)(part.Maximum ?? 10), Value = (double)part.Value };
                    ToolTip.SetTip(slider, part.Value.ToString(CultureInfo.CurrentCulture));
                    slider.ValueChanged += (_, _) => ToolTip.SetTip(slider, slider.Value.ToString("0", CultureInfo.CurrentCulture));
                    return slider;
                case "ComboBox":
                    var options = part.Choices.Length > 0 ? part.Choices : name.Contains("CalibIndex", StringComparison.OrdinalIgnoreCase)
                        ? Enumerable.Range(0, 20).Select(i => i.ToString()).ToArray() : Array.Empty<string>();
                    var combo = Ui.Combo(options, options.Length > 0 ? 0 : -1);
                    combo.MinWidth = 0;
                    combo.Padding = new Thickness(4, 0);
                    return combo;
                case "TabControl":
                    return new TabControl { SelectedIndex = 0, ItemsSource = part.Controls.Where(layout.Parts.ContainsKey)
                        .Select(key => layout.Parts[key]).Select(tab => new TabItem { Header = tab.Text, Content = Children(tab) }).ToArray() };
                case "ToolStrip":
                    return new Menu { ItemsSource = part.Items.Where(layout.Parts.ContainsKey).Select(MenuPart).ToArray(), Background = Ui.Brush("CommandBrush") };
                case "StatusStrip":
                    var status = Ui.Label("");
                    _messages.Add(status);
                    return Ui.Status(status);
                case "GroupBox":
                    return Group(part.Text, Children(part));
                case "CompareViewer":
                    var source = AddViewer(true);
                    var result = AddViewer(false);
                    _original = source;
                    return Ui.Split(Ui.Pane("原图", source), Ui.Pane("处理后", result), "*", "*");
                case "HObjectViewer": return AddViewer(part.ShowToolbar);
                case "PropertiesViewer": return Properties();
                case "PropertyGrid": return Properties();
                case "ListView":
                    if (window.Title != "从文件读取图像") return new ListBox();
                    var list = new ListBox();
                    _loadedImages = list;
                    list.SelectionChanged += async (_, _) =>
                    {
                        if (list.SelectedIndex >= 0 && _viewers.FirstOrDefault() is { } viewer)
                            await viewer.LoadFile(_imageFiles[list.SelectedIndex]);
                    };
                    return Ui.Pane("加载列表", list);
                case "DataGridView":
                    var headers = part.Columns.Where(layout.Parts.ContainsKey).Select(key => layout.Parts[key].HeaderText).ToArray();
                    _points = new PreviewGrid(false, headers);
                    return _points;
                default: return Children(part);
            }
        }

        private static Control Group(string name, Control content)
        {
            // The source coordinates already reserve the group-box caption space.
            var group = new Grid { Children = { new Border { Classes = { "pane" }, Margin = new Thickness(0, 6, 0, 0) }, content } };
            group.Children.Add(new Border { Background = Ui.Brush("SurfaceBrush"), HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(3, 0), Child = Ui.Label(name) });
            return group;
        }

        private Control Properties()
        {
            var description = new TextBlock { TextWrapping = TextWrapping.Wrap, Height = 48 };
            var stack = new StackPanel { Margin = new Thickness(4), Spacing = 5 };
            foreach (var group in layout.Fields.GroupBy(field => field.Category))
            {
                var rows = group.Select(field =>
                {
                    Control control = field.Type switch
                    {
                        "bool" => new CheckBox(),
                        "int" or "double" or "float" or "decimal" when !field.ReadOnly => new NumericUpDown { Minimum = -100000, Maximum = 100000, Value = 0 },
                        _ => new TextBox { IsReadOnly = field.ReadOnly, MinWidth = 56 }
                    };
                    control.GotFocus += (_, _) => description.Text = field.Description;
                    return (field.Name, control);
                }).ToArray();
                stack.Children.Add(Ui.Pane(group.Key, Ui.Form(rows)));
            }
            return Ui.Frame(null, new ScrollViewer { Content = stack }, Ui.Status(description));
        }

        private ImageViewer AddViewer(bool toolbar)
        {
            var viewer = new ImageViewer(tools: toolbar);
            _viewers.Add(viewer);
            return viewer;
        }

        private MenuItem MenuPart(string key)
        {
            var part = layout.Parts[key];
            var item = new MenuItem { Header = part.Text, IsEnabled = part.Enabled, IsVisible = part.Visible };
            if (part.DropDownItems.Length > 0) item.ItemsSource = part.DropDownItems.Where(layout.Parts.ContainsKey).Select(MenuPart).ToArray();
            else item.Click += async (_, _) => await Handle(part.Text);
            return item;
        }

        private async Task Handle(string action)
        {
            if (action is "确定" or "确认" or "取消") { window.Close(); return; }
            if (action is "打开文件" or "打开图像" or "选择图片")
            {
                if (_loadedImages is { } images)
                {
                    var files = await window.StorageProvider.OpenFilePickerAsync(new() { Title = "选择图片", AllowMultiple = true, FileTypeFilter = [Ui.Images, FilePickerFileTypes.All] });
                    if (files.Count == 0) return;
                    _imageFiles = files;
                    images.ItemsSource = files.Select(file => file.TryGetLocalPath() ?? file.Name).ToArray();
                    images.SelectedIndex = 0;
                    return;
                }
                var viewer = _original ?? _viewers.FirstOrDefault();
                if (viewer is not null && await viewer.Open() is { } name) Report(name);
                return;
            }
            if (action == "加载标定信息")
            {
                var file = await Ui.Open(window, action, FilePickerFileTypes.All);
                if (file is not null) Report(file.Name);
                return;
            }
            if (action == "记录圆点")
            {
                if (_viewers.All(viewer => !viewer.HasImage)) { Report("请先打开图像"); return; }
                await Show(window, "SetCoordinate");
                _points?.Add((_points.Rows.Count + 1).ToString(), "0", "0", "0", "0");
                return;
            }
            if (action == "重新标定") _points?.Rows.Clear();
            if (action == "返回原图") { foreach (var viewer in _viewers) viewer.Fit(); return; }
            Report(action + "（界面预览）");
        }

        private void Report(string text)
        {
            if (_messages.Count == 0) { _ = Ui.Message(window, window.Title ?? "参数", text); return; }
            foreach (var message in _messages) message.Text = text;
        }
    }

    private sealed class LayoutCanvas(LayoutPart parent) : Panel
    {
        private readonly Dictionary<Control, LayoutPart> _parts = [];

        public void Add(Control child, LayoutPart part) { _parts.Add(child, part); Children.Add(child); }

        protected override Size MeasureOverride(Size availableSize)
        {
            var size = new Size(Measure(availableSize.Width, parent.Width), Measure(availableSize.Height, parent.Height));
            Layout(size, arrange: false);
            return size;
        }

        private static double Measure(double available, int original) => double.IsInfinity(available) ? original : available;

        protected override Size ArrangeOverride(Size finalSize) { Layout(finalSize, arrange: true); return finalSize; }

        private void Layout(Size size, bool arrange)
        {
            var changeX = size.Width - parent.Width;
            var changeY = size.Height - parent.Height;
            foreach (var child in Children)
            {
                var part = _parts[child];
                var stretchX = part.Dock is "Top" or "Bottom" or "Fill" || (part.Anchor.Contains("Left") && part.Anchor.Contains("Right"));
                var stretchY = part.Dock is "Left" or "Right" or "Fill" || (part.Anchor.Contains("Top") && part.Anchor.Contains("Bottom"));
                var moveX = !stretchX && (part.Dock == "Right" || part.Anchor.Contains("Right"));
                var moveY = !stretchY && (part.Dock == "Bottom" || part.Anchor.Contains("Bottom"));
                var rect = new Rect(part.X + (moveX ? changeX : 0), part.Y + (moveY ? changeY : 0),
                    Math.Max(0, part.Width + (stretchX ? changeX : 0)), Math.Max(0, part.Height + (stretchY ? changeY : 0)));
                if (arrange) child.Arrange(rect);
                else child.Measure(rect.Size);
            }
        }
    }
}
