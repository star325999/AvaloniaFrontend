using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using AvaloniaFrontend.Controls;
using AvaloniaFrontend.ViewModels;
using Dock.Model.Core;
using AvaloniaFrontend.Models;
using AvaloniaFrontend.Services;

namespace AvaloniaFrontend.Views;

public sealed partial class MainWindow : Window
{
    private readonly List<string> _history = [];
    private static readonly string[] FlowNames = Enumerable.Range(0, 20).Select(i => $"流程{i}").ToArray();
    private static readonly FilePickerFileType ProjectFiles = new("工程文件") { Patterns = ["*.jw"] };
    private readonly MenuItem _viewMenu = Ui.Item("视图");
    private readonly MenuItem _historyMenu = Ui.Item("历史记录");
    private readonly Button[] _flowButtons;
    private readonly DeviceControlViewModel _deviceControl = new();
    private DockWorkspace? _dock;
    private readonly InspectionRun _run = new();
    private readonly List<InspectionPlan> _plans = [];
    private readonly ComboBox _selector = new() { MinWidth = 150, MaxWidth = 240 };
    private readonly TextBlock _progress = Ui.Label("");
    private readonly PreviewCamera _camera;
    private PlanWorkspace _editor = null!;
    private InspectionHome _home = null!;
    private CaptureWorkspace _equipment = null!;
    private IDockable _mapping = null!;
    private readonly DetectionWorkspace _aiWorkspace = new();
    private IDockable _aiDocument = null!;
    private bool _refreshingSelector;
    private IDockable _workbench = null!;
    private IDockable _deviceControlDocument = null!;

    private string? _project;

    public MainWindow()
    {
        InitializeComponent();
        _camera = new(_deviceControl);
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
            Ui.Button("开始检测", StartInspection),
            Ui.Button("暂停", _run.Pause),
            Ui.Button("停止检测", _run.Stop)
        ];
        _flowButtons[0].Classes.Add("primary");
        AutomationProperties.SetName(_selector, "当前检测方案");
        _selector.SelectionChanged += (_, _) =>
        {
            if (_refreshingSelector || _selector.SelectedItem is not InspectionPlan plan) return;
            _run.Select(plan);
            if (!_editor.HasChanges && _editor.DraftId != plan.Id) _editor.LoadPlan(plan);
        };
        var equipmentShortcut = Ui.Button("设备控制", () => _dock?.ShowPane(_deviceControlDocument), tool: true);
        equipmentShortcut.Content = Ui.Row(Ui.Label("⚙"), Ui.Label("设备控制"));
        AutomationProperties.SetName(equipmentShortcut, "设备控制");
        var progressBadge = new Border { Background = Ui.Brush("HeadingBrush"), CornerRadius = new Avalonia.CornerRadius(4),
            Padding = new Avalonia.Thickness(8, 3), Margin = new Avalonia.Thickness(4, 0), Child = _progress };
        ToolbarHost.Content = Ui.Bar(Ui.Icon("新建工程", "folder_new", NewProject),
            Ui.Icon("打开工程", "file", async () => await OpenProject()),
            Ui.Icon("保存工程", "save", async () => await SaveProject(false)), Ui.Divider(),
            Ui.Label("检测方案"), _selector, _flowButtons[0], _flowButtons[1], _flowButtons[2],
            Ui.Button("Mapping", () => _dock?.ShowPane(_mapping)), progressBadge, Ui.Divider(),
            Ui.Button("方案编辑", ShowDetectionWorkspace), Ui.Button("AI编程", ShowAiProgramming),
            equipmentShortcut);

        _camera.LiveChanged += RefreshDeviceLights;
        _deviceControl.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(DeviceControlViewModel.IsMoving) or nameof(DeviceControlViewModel.MasterLightEnabled))
                RefreshDeviceLights();
        };
        foreach (var source in _deviceControl.LightSources)
            source.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LightSourceViewModel.OutputStatus)) RefreshDeviceLights(); };
        _run.Changed += RefreshRunButtons;
        Closed += (_, _) => { _run.Stop(); _deviceControl.CancelMotion(); _camera.Dispose(); };
        ResetDocuments();
        RefreshHistory();
        RefreshRunButtons();
    }

    private void ResetDocuments()
    {
        _deviceControl.CancelMotion();
        _camera.Stop();
        _dock?.CloseFloatingWindows();

        _editor = new PlanWorkspace(_camera, _deviceControl);
        _editor.Saved += StorePlan;
        _home = new InspectionHome(_run, () => _ = EditPlan(_run.Plan), () => _ = EditPlan(null));
        _equipment = new CaptureWorkspace(_camera, _deviceControl);
        _mapping = DockWorkspace.Document("mapping", "检测 Mapping", _home);
        var image = DockWorkspace.Document("display", "窗口1", VisionDocument());
        _aiDocument = DockWorkspace.Document("ai-programming", "AI编程", _aiWorkspace);
        _workbench = DockWorkspace.Document("inspection", "方案编辑", _editor);

        var errorList = new TextBox { AcceptsReturn = true, IsReadOnly = true, BorderThickness = new Avalonia.Thickness(0), TextWrapping = TextWrapping.Wrap };
        ScrollViewer.SetVerticalScrollBarVisibility(errorList, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(errorList, "错误列表");
        var errors = DockWorkspace.Document("errors", "错误列表", errorList);

        var documents = DockWorkspace.Documents(_mapping, _mapping, _workbench, image);
        documents.Proportion = .88;
        var messages = DockWorkspace.Documents(errors, errors);
        messages.Proportion = .12;
        var layout = DockWorkspace.Split(Orientation.Vertical, documents, messages);
        _deviceControlDocument = DockWorkspace.Document("device-control", "设备控制",
            _equipment);
        _dock = new DockWorkspace("main", layout, errors, _mapping, _workbench, _aiDocument, image, _deviceControlDocument);
        _dock.ObservePaneClosed(_deviceControlDocument, _deviceControl.CancelMotion);
        _dock.SetViewMenu(_viewMenu);
        DockHost.Content = _dock;
        if (_run.Plan is { } selectedPlan)
        {
            _editor.LoadPlan(selectedPlan);
            _run.Select(selectedPlan);
            return;
        }
        _camera.Refresh();
        var demo = new InspectionPlan { Name = "示例 · 24 拼版", Image = PreviewCamera.Encode(_camera.Frame!), Size = PreviewCamera.FrameSize };
        for (int row = 0; row < 4; row++)
        for (int col = 0; col < 6; col++)
            demo.Add(PreviewCamera.DemoBounds(row, col));
        _editor.LoadPlan(demo);
        StorePlan(demo);
    }

    internal void ShowAiProgramming() => _dock?.ShowPane(_aiDocument);

    internal void ShowDetectionWorkspace() => _dock?.ShowPane(_workbench);

    private async Task EditPlan(InspectionPlan? plan)
    {
        if (_run.Occupied) return;
        if (plan?.Id != _editor.DraftId)
        {
            if (_editor.HasChanges && !await Ui.Confirm(this, "切换方案", "放弃当前草稿中的修改并切换方案？")) return;
            _editor.LoadPlan(plan ?? new InspectionPlan { Name = $"新检测方案 {_plans.Count}" });
        }
        ShowDetectionWorkspace();
    }

    private void StorePlan(InspectionPlan plan)
    {
        int index = _plans.FindIndex(p => p.Id == plan.Id);
        if (index < 0) _plans.Add(plan);
        else _plans[index] = plan;
        _refreshingSelector = true;
        _selector.ItemsSource = _plans.ToArray();
        _selector.SelectedItem = plan;
        _refreshingSelector = false;
        _run.Select(plan);
    }

    private void StartInspection()
    {
        if (_deviceControl.IsMoving)
        {
            StatusText.Text = "正在移动，请在到位后开始检测。";
            return;
        }
        _camera.Stop();
        _run.Start();
    }

    private Control VisionDocument()
    {
        var viewer = new ImageViewer();
        var showCross = new CheckBox { Content = "显示十字线" };
        var setCross = new CheckBox { Content = "设置十字线" };
        showCross.IsCheckedChanged += (_, _) => viewer.ShowCross = showCross.IsChecked == true;
        setCross.IsCheckedChanged += (_, _) => viewer.SetCross = setCross.IsChecked == true;
        return Ui.Frame(Ui.Bar(Ui.Icon("打开图片", "file", async () => await viewer.Open()),
            Ui.Icon("保存图片", "save", async () => await viewer.Save(false)),
            Ui.Icon("保存窗口", "save_as", async () => await viewer.Save(true)),
            Ui.Icon("适应窗口", "zoom", viewer.Fit), Ui.Divider(), showCross, setCross), viewer);
    }

    private Task<bool> CanLeaveDraft() => !_editor.HasChanges ? Task.FromResult(true) :
        Ui.Confirm(this, "切换工程", "切换工程将放弃当前未保存的方案修改。继续？");

    private async void NewProject()
    {
        if (Busy("新建") || !await CanLeaveDraft()) return;
        _project = null;
        Title = "AutomationSystem";
        ResetDocuments();
        RefreshRunButtons();
    }

    private bool Busy(string action)
    {
        if (!_run.Occupied) return false;
        _ = Ui.Message(this, "工程", $"检测占用设备，请先停止后再{action}工程");
        return true;
    }

    private async Task OpenProject()
    {
        if (Busy("打开")) return;
        var file = await Ui.Open(this, "打开工程", ProjectFiles);
        if (file is not null) SelectProject(file.TryGetLocalPath() ?? file.Name);
    }

    private async void SelectProject(string name)
    {
        if (Busy("打开") || !await CanLeaveDraft()) return;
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

    private void RefreshRunButtons()
    {
        _flowButtons[0].IsEnabled = _run.Total > 0 && _run.Phase != RunPhase.Running;
        _flowButtons[0].Content = _run.Phase == RunPhase.Paused ? "继续检测" : "开始检测";
        _flowButtons[1].IsEnabled = _run.Phase == RunPhase.Running;
        _flowButtons[2].IsEnabled = _run.Occupied;
        _selector.IsEnabled = _editor.IsEnabled = _equipment.IsEnabled = !_run.Occupied;
        _progress.Text = _run.Progress;
        StatusText.Text = _run.Occupied ? "检测占用设备 · 手动采集、光源和运动已锁定" : "模拟模式 · 设备可用";
        RefreshDeviceLights();
        _home.Refresh();
    }

    private void RefreshDeviceLights()
    {
        bool lit = _deviceControl.LightSources.Any(source => source.Channels.Any(channel => channel.Output > 0));
        var occupied = _run.Phase == RunPhase.Paused ? "暂停占用" : "检测占用";
        CameraState.Text = "相机 · " + (_run.Occupied ? occupied : _camera.Live ? "采集中" : "待机");
        CameraLamp.Fill = Ui.Brush(_run.Occupied ? "MapActiveBrush" : _camera.Live ? "MapOkBrush" : "MutedBrush");
        LightState.Text = "光源 · " + (lit ? "输出中" : _deviceControl.MasterLightEnabled ? "待输出" : "关闭");
        LightLamp.Fill = Ui.Brush(lit ? "MapOkBrush" : _deviceControl.MasterLightEnabled ? "AccentBrush" : "MutedBrush");
        MotionState.Text = "运动卡 · " + (_run.Occupied ? occupied : _deviceControl.IsMoving ? "运动中" : "就绪");
        MotionLamp.Fill = Ui.Brush(_run.Occupied || _deviceControl.IsMoving ? "MapActiveBrush" : "MapOkBrush");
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
