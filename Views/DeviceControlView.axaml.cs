using Avalonia.Controls;

namespace AvaloniaFrontend.Views;

public sealed partial class DeviceControlView : UserControl
{
    public DeviceControlView() => InitializeComponent();
    internal void ShowCapturePoints() => CapturePoints.IsVisible = true;
}
