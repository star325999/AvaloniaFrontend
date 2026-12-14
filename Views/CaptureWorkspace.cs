using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using AvaloniaFrontend.Controls;
using AvaloniaFrontend.Services;
using AvaloniaFrontend.ViewModels;

namespace AvaloniaFrontend.Views;

internal sealed class CaptureWorkspace : UserControl
{
    private readonly PreviewCamera _camera;
    private readonly ImageViewer _picture = new(contextMenu: false);
    private readonly TextBlock _state = Ui.Label("");
    private readonly ComboBox _mode;
    private readonly Button _live, _shoot, _cross, _use, _retake;
    private readonly Image _liveIcon = new() { Width = 17, Height = 17 };
    private readonly TextBlock _exposureText = Ui.Label(""), _gainText = Ui.Label(""), _fpsText = Ui.Label("");
    private readonly NumericUpDown _exposure = new() { Minimum = 0, Maximum = 1000000, Increment = 500, Width = 116, ShowButtonSpinner = false };
    private readonly Func<byte[], Task>? _accept;
    private Bitmap? _still;
    private bool _sync, _crossOn;
    public Control? PlanCameraSettings { get; }

    public CaptureWorkspace(PreviewCamera camera, DeviceControlViewModel device, Func<byte[], Task>? accept = null, Action? cancel = null)
    {
        _camera = camera;
        _accept = accept;
        _mode = Ui.Combo(["连续采集", "触发采集"]);
        _mode.HorizontalAlignment = HorizontalAlignment.Left;
        _mode.MinWidth = 96;
        _mode.SelectionChanged += (_, _) => Refresh();
        _live = Ui.Button("开始采集", ToggleLive, tool: true);
        _live.Content = _liveIcon;
        _shoot = Ui.Icon("拍照", "camera", Freeze, 34);
        _cross = Ui.Icon("十字线", "cross", ToggleCross, 34);
        _retake = Ui.Button("重拍", BeginLive);
        _use = Ui.Button(accept is null ? "保存照片…" : "使用这张", async () => await UseStill());
        _use.Classes.Add("primary");
        _exposure.ValueChanged += (_, _) => { if (!_sync) camera.Exposure = (int)(_exposure.Value ?? 10000); };
        var statusRow = _picture.StatusRow;
        statusRow.Children.RemoveAt(statusRow.Children.Count - 1);
        statusRow.Children.Insert(1, _exposureText);
        statusRow.Children.Insert(2, _gainText);
        statusRow.Children.Insert(3, _fpsText);
        var bar = Ui.Bar(Ui.Label("模拟相机 1"), _mode, _live, _shoot, _cross, _retake, _use);
        if (cancel is not null) ((WrapPanel)bar.Child!).Children.Add(Ui.Button("取消拍摄", cancel));
        var fit = Ui.Button("适应窗口", _picture.Fit, true);
        if (accept is null)
        {
            Content = Ui.Split(Ui.Frame(bar, _picture),
                Ui.Frame(null, new DeviceControlView { DataContext = device }, Ui.Status(_state)), "3*", "2*");
        }
        else
        {
            PlanCameraSettings = Ui.Bar(Ui.Label("曝光（µs）"), _exposure);
            Content = Ui.Frame(bar, _picture, Ui.Bar(_state, fit));
        }
        AttachedToVisualTree += (_, _) => { camera.Changed += Refresh; Refresh(); };
        DetachedFromVisualTree += (_, _) => { camera.Changed -= Refresh; _picture.ShowCameraFrame(null); };
        Refresh();
    }

    private void ToggleLive()
    {
        if (_camera.Live) _camera.Stop(); else _camera.Start();
    }

    private void ToggleCross()
    {
        _crossOn = !_crossOn;
        _picture.ShowCross = _crossOn;
    }

    public void BeginLive()
    {
        ClearStill();
        _camera.Start();
        Refresh();
    }

    public void ClearStill() { _picture.ShowCameraFrame(null); _still?.Dispose(); _still = null; }

    private void Freeze()
    {
        if (!_camera.Live || _camera.Frame is null) return;
        using var stream = new MemoryStream(PreviewCamera.Encode(_camera.Frame));
        _still = new Bitmap(stream);
        Refresh();
    }

    private async Task UseStill()
    {
        if (_still is null) return;
        var bytes = PreviewCamera.Encode(_still);
        if (_accept is not null) { await _accept(bytes); return; }
        var file = await Ui.Save(this, "保存照片", "相机照片.png", "png", new FilePickerFileType("PNG 图片") { Patterns = ["*.png"] });
        if (file is null) return;
        try
        {
            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek) stream.SetLength(0);
            await stream.WriteAsync(bytes);
        }
        catch (Exception ex) { await Ui.Message(Ui.Owner(this), "保存照片", ex.Message); }
    }

    private void Refresh()
    {
        _sync = true;
        if (_exposure.Value != _camera.Exposure) _exposure.Value = _camera.Exposure;
        _sync = false;
        _picture.ShowCameraFrame(_still ?? _camera.Frame);
        bool trigger = _mode.SelectedIndex == 1;
        bool stop = !trigger && _camera.Live;
        _liveIcon.Source = Ui.IconBitmap(stop ? "stop-red" : "start_enable");
        Ui.Tip(_live, trigger ? "触发采集" : stop ? "停止采集" : "开始采集");
        _live.IsVisible = _shoot.IsVisible = _cross.IsVisible = _still is null;
        _shoot.IsEnabled = _camera.Live;
        _retake.IsVisible = _use.IsVisible = _still is not null;
        _exposureText.Text = $"曝光 {_camera.Exposure} µs";
        _gainText.Text = $"增益 {_camera.Gain} dB";
        _fpsText.Text = $"帧率 {_camera.Fps:0.#} fps";
        _state.Text = _still is not null ? "已定格 · 等待确认" : _camera.Live ? "实时采集 · 模拟画面" : "相机待机";
    }
}