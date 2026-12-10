using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using AvaloniaFrontend.Controls;
using AvaloniaFrontend.ViewModels;
using Dock.Model.Core;

namespace AvaloniaFrontend.Views;

public sealed partial class MainWindow : Window
{
    private enum RunState { Idle, Running, Paused }

    private readonly List<string> _history = [];
    private static readonly string[] FlowNames = Enumerable.Range(0, 20).Select(i => $"流程{i}").ToArray();
    private static readonly FilePickerFileType ProjectFiles = new("工程文件") { Patterns = ["*.jw"] };
    private readonly MenuItem _viewMenu = Ui.Item("视图");
    private readonly MenuItem _historyMenu = Ui.Item("历史记录");
    private readonly Button[] _flowButtons;
    private readonly DeviceControlViewModel _deviceControl = new();
    private DockWorkspace? _dock;
    private DetectionWorkspace? _detectionWorkspace;
    private IDockable _workbench = null!;
    private IDockable _deviceControlDocument = null!;
    private RunState _flowState;
    private string? _project;

    public MainWindow()
    {
        InitializeComponent();
        MainMenu.ItemsSource = new[]
        {
            Ui.Menu("文件", Ui.Item("新建工程", NewProject), Ui.Item("打开工程", async () => await OpenProject()),
                Ui.Item("保存工程", async () => await SaveProject(false)), Ui.Item("另存为工程", async () => await SaveProject(true)),
                _historyMenu, new Separator(), Ui.Item("退出程序", Close)),
            Ui.Menu("设置", Ui.Item("数据输入查看", () => DataView(true)),
                Ui.Item("数据输出查看", () => DataView(false))),
            _viewMenu,
            Ui.Menu("扩展", Ui.Menu("通讯设置", Ui.Item("串口通讯", () => {}), Ui.Item("网络服务器", () => {}), Ui.Item("网络客户端", () => {}))),
            Ui.Menu("标定", Ui.Item("手动标定", async () => await LegacyDialogs.Show(this, "ManualCalibrationForm")),
                Ui.Item("自动标定", async () => await LegacyDialogs.Show(this, "AutoCircleCalibrationForm")))
        };

        _flowButtons =
        [
            Ui.Icon("运行流程", "start_enable", () => SetRunState(RunState.Running)),
            Ui.Icon("暂停流程", "pause_enable", () => SetRunState(RunState.Paused)),
            Ui.Icon("终止流程", "stop-red", () => SetRunState(RunState.Idle))
        ];
        ToolbarHost.Content = Ui.Bar(Ui.Icon("新建工程", "folder_new", NewProject),
            Ui.Icon("打开工程", "file", async () => await OpenProject()),
            Ui.Icon("保存工程", "save", async () => await SaveProject(false)), Ui.Divider(),
            _flowButtons[0], _flowButtons[1], _flowButtons[2], Ui.Divider(),
            Ui.Button("设备控制", () => _dock?.ShowPane(_deviceControlDocument), tool: true, glyph: "⚙"));

        Closed += (_, _) => _deviceControl.CancelMotion();
        ResetDocuments();
        RefreshHistory();
        RefreshRunButtons();
    }

    private void ResetDocuments()
    {
        _deviceControl.CancelMotion();
        _detectionWorkspace?.CloseFloatingWindows();
        _dock?.CloseFloatingWindows();

        _detectionWorkspace = new DetectionWorkspace();
        var camera = DockWorkspace.Document("camera", "相机", VisionDocument(true));
        var image = DockWorkspace.Document("display", "窗口1", VisionDocument(false));
        _workbench = DockWorkspace.Document("inspection", "检测工作区", _detectionWorkspace);

        var errorList = new TextBox { AcceptsReturn = true, IsReadOnly = true, BorderThickness = new Avalonia.Thickness(0), TextWrapping = TextWrapping.Wrap };
        ScrollViewer.SetVerticalScrollBarVisibility(errorList, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(errorList, "错误列表");
        var errors = DockWorkspace.Document("errors", "错误列表", errorList);

        var documents = DockWorkspace.Documents(_workbench, camera, image, _workbench);
        documents.Proportion = .8;
        var messages = DockWorkspace.Documents(errors, errors);
        messages.Proportion = .2;
        var layout = DockWorkspace.Split(Orientation.Vertical, documents, messages);
        _deviceControlDocument = DockWorkspace.Document("device-control", "设备控制",
            new DeviceControlView { DataContext = _deviceControl });
        _dock = new DockWorkspace("main", layout, errors, camera, image, _workbench, _deviceControlDocument);
        _dock.ObservePaneClosed(_deviceControlDocument, _deviceControl.CancelMotion);
        _dock.SetViewMenu(_viewMenu);
        DockHost.Content = _dock;
    }

    internal void ShowDetectionWorkspace() => _dock?.ShowPane(_workbench);

    private Control VisionDocument(bool camera)
    {
        var viewer = new ImageViewer();
        var showCross = new CheckBox { Content = "显示十" };
        var setCross = new CheckBox { Content = "设置十" };
        showCross.IsCheckedChanged += (_, _) => viewer.ShowCross = showCross.IsChecked == true;
        setCross.IsCheckedChanged += (_, _) => viewer.SetCross = setCross.IsChecked == true;

        if (!camera)
            return Ui.Frame(Ui.Bar(Ui.Icon("打开图片", "file", async () => await viewer.Open()),
                Ui.Icon("保存图片", "save", async () => await viewer.Save(false)),
                Ui.Icon("保存窗口", "save_as", async () => await viewer.Save(true)),
                Ui.Icon("适应窗口", "zoom", viewer.Fit), Ui.Divider(), showCross, setCross), viewer);

        var cameras = Ui.Combo(["相机 1"]);
        cameras.SelectedIndex = -1;
        var exposure = new NumericUpDown { Minimum = 0, Maximum = 1000000, Value = 0, Width = 102 };
        Button stop = null!;
        var start = Ui.Icon("开启采集", "start_enable", () =>
        {
            if (cameras.SelectedIndex < 0)
            {
                _ = Ui.Message(this, "相机", "请先选择相机");
                return;
            }
            stop.IsEnabled = true;
            StatusText.Text = "相机采集状态预览";
        });
        stop = Ui.Icon("停止采集", "pause_enable", () => { stop.IsEnabled = false; RefreshRunButtons(); });
        stop.IsEnabled = false;
        return Ui.Frame(Ui.Bar(Ui.Label("选择相机"), cameras, start, stop,
            Ui.Icon("水平镜像", "horizon_enable", () => viewer.Flip(true)), Ui.Icon("垂直镜像", "vertical_enable", () => viewer.Flip(false)),
            Ui.Label("曝光值"), exposure, showCross, setCross), viewer);
    }

    private void NewProject()
    {
        if (Busy("新建")) return;
        _project = null;
        Title = "AutomationSystem";
        ResetDocuments();
        RefreshRunButtons();
    }

    private bool Busy(string action)
    {
        if (_flowState == RunState.Idle) return false;
        _ = Ui.Message(this, "工程", $"流程正在运行，请先停止后再{action}工程");
        return true;
    }

    private async Task OpenProject()
    {
        if (Busy("打开")) return;
        var file = await Ui.Open(this, "打开工程", ProjectFiles);
        if (file is not null) SelectProject(file.TryGetLocalPath() ?? file.Name);
    }

    private void SelectProject(string name)
    {
        if (Busy("打开")) return;
        _project = name;
        Title = "AutomationSystem---" + name;
        ResetDocuments();
        TrackProject(name);
        StatusText.Text = "已选择工程（界面预览）";
    }

    private async Task SaveProject(bool saveAs)
    {
        if (Busy("保存")) return;
        if (saveAs || _project is null)
        {
            var file = await Ui.Save(this, saveAs ? "另存为工程" : "保存工程", Path.GetFileName(_project) ?? "工程.jw", "jw", ProjectFiles);
            if (file is null) return;
            var target = file.TryGetLocalPath() ?? file.Name;
            _project = target;
            Title = "AutomationSystem---" + target;
            TrackProject(target);
        }
        StatusText.Text = "已确认保存位置（界面预览）";
    }

    private void TrackProject(string name)
    {
        _history.Remove(name);
        _history.Insert(0, name);
        RefreshHistory();
    }

    private void RefreshHistory()
    {
        _historyMenu.ItemsSource = _history.Select(name => Ui.Item(name, () => SelectProject(name))).ToArray();
        _historyMenu.IsEnabled = _history.Count > 0;
    }

    private void SetRunState(RunState state)
    {
        _flowState = state;
        RefreshRunButtons();
    }

    private void RefreshRunButtons()
    {
        _flowButtons[0].IsEnabled = _flowState != RunState.Running;
        _flowButtons[1].IsEnabled = _flowState == RunState.Running;
        _flowButtons[2].IsEnabled = _flowState != RunState.Idle;
        StatusText.Text = _flowState switch
        {
            RunState.Running => "流程运行中",
            RunState.Paused => "流程暂停中",
            _ => "空闲中"
        };
    }

    private void DataView(bool input)
    {
        var title = input ? "数据输入查看" : "数据输出查看";
        var flow = Ui.Combo(FlowNames);
        var tools = new ListBox { MinWidth = 120 };
        var values = new ListBox();
        flow.SelectionChanged += (_, _) => { tools.SelectedIndex = -1; values.Items.Clear(); };
        var tab = new TabControl { ItemsSource = new[] { new TabItem { Header = input ? "所有输入" : "所有输出", Content = Ui.Split(tools, values, "190", "*") } }, SelectedIndex = 0 };
        Ui.Window(title, Ui.Frame(Ui.Bar(Ui.Label("流程号"), flow), tab), 800, 450).Show(this);
    }
}
