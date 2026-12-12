using Avalonia;
using Avalonia.Controls;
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
    private readonly Button _live, _shoot, _use, _retake;
    private readonly NumericUpDown _exposure = new() { Minimum = 0, Maximum = 1000000, Increment = 500, Width = 116, ShowButtonSpinner = false };
    private readonly Func<byte[], Task>? _accept;
    private Bitmap? _still;
    private bool _sync;
    public Control? PlanCameraSettings { get; }

    public CaptureWorkspace(PreviewCamera camera, DeviceControlViewModel device, Func<byte[], Task>? accept = null, Action? cancel = null)
    {
        _camera = camera;
        _accept = accept;
        _live = Ui.Button("", () => { if (_camera.Live) _camera.Stop(); else _camera.Start(); });
        _shoot = Ui.Button("拍摄", Freeze);
        _shoot.Classes.Add("primary");
        _retake = Ui.Button("重拍", BeginLive);
        _use = Ui.Button(accept is null ? "保存照片…" : "使用这张", async () => await UseStill());
        _use.Classes.Add("primary");
        _exposure.ValueChanged += (_, _) => { if (!_sync) camera.Exposure = (int)(_exposure.Value ?? 10000); };
        var cross = new CheckBox { Content = "十字线" };
        cross.IsCheckedChanged += (_, _) => _picture.ShowCross = cross.IsChecked == true;
        var place = new CheckBox { Content = "定位十字线" };
        place.IsCheckedChanged += (_, _) =>
        {
            _picture.SetCross = place.IsChecked == true;
            if (place.IsChecked == true) cross.IsChecked = true;
        };
        var bar = Ui.Bar(Ui.Label("模拟相机 1"), _live, _shoot, _retake, _use);
        if (cancel is not null) ((WrapPanel)bar.Child!).Children.Add(Ui.Button("取消拍摄", cancel));
        var fit = Ui.Button("适应窗口", _picture.Fit, true);
        var horizontal = Ui.Button("水平镜像", () => { camera.MirrorX = !camera.MirrorX; camera.Refresh(); }, true);
        var vertical = Ui.Button("垂直镜像", () => { camera.MirrorY = !camera.MirrorY; camera.Refresh(); }, true);
        if (accept is null)
        {
            var settings = Ui.Bar(fit, Ui.Label("曝光（µs）"), _exposure, horizontal, vertical, cross, place);
            Content = Ui.Split(Ui.Frame(bar, _picture, settings),
                Ui.Frame(null, new DeviceControlView { DataContext = device }, Ui.Status(_state)), "3*", "2*");
        }
        else
        {
            PlanCameraSettings = Ui.Bar(Ui.Label("曝光（µs）"), _exposure, horizontal, vertical);
            Content = Ui.Frame(bar, _picture, Ui.Bar(_state, fit, cross, place));
        }
        AttachedToVisualTree += (_, _) => { camera.Changed += Refresh; Refresh(); };
        DetachedFromVisualTree += (_, _) => { camera.Changed -= Refresh; _picture.ShowCameraFrame(null); };
        Refresh();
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
        _live.Content = _camera.Live ? "停止采集" : "开始采集";
        _live.IsVisible = _shoot.IsVisible = _still is null;
        _shoot.IsEnabled = _camera.Live;
        _retake.IsVisible = _use.IsVisible = _still is not null;
        _state.Text = _still is not null ? "已定格 · 等待确认" : _camera.Live ? "实时采集 · 模拟画面" : "相机待机";
    }
}
