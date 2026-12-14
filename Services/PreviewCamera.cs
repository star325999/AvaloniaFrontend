using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AvaloniaFrontend.ViewModels;

namespace AvaloniaFrontend.Services;

internal sealed class PreviewCamera : IDisposable
{
    public static readonly PixelSize FrameSize = new(960, 600);
    private readonly DeviceControlViewModel _device;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private int _sequence;
    public bool Live => _timer.IsEnabled;
    public int Exposure { get; set; } = 10000;
    public bool MirrorX { get; set; }
    public bool MirrorY { get; set; }
    public int Gain { get; set; }
    private int _frameCount;
    private DateTime _fpsStamp = DateTime.UtcNow;
    private double _fps;
    public double Fps => _fps;
    public Bitmap? Frame { get; private set; }
    public event Action? Changed;
    public event Action? LiveChanged;

    public PreviewCamera(DeviceControlViewModel device)
    {
        _device = device;
        _timer.Tick += (_, _) => Refresh();
    }

    public void Start()
    {
        if (!Live) { _timer.Start(); LiveChanged?.Invoke(); }
        Refresh();
    }

    public void Stop()
    {
        _fps = 0;
        _frameCount = 0;
        _fpsStamp = DateTime.UtcNow;
        if (Live) { _timer.Stop(); LiveChanged?.Invoke(); }
        Changed?.Invoke();
    }

    public void Refresh()
    {
        _frameCount++;
        var now = DateTime.UtcNow;
        double elapsed = (now - _fpsStamp).TotalSeconds;
        if (elapsed >= 1) { _fps = _frameCount / elapsed; _frameCount = 0; _fpsStamp = now; }
        var old = Frame;
        Frame = DrawTray();
        Changed?.Invoke();
        old?.Dispose();
    }

    private RenderTargetBitmap DrawTray()
    {
        var image = new RenderTargetBitmap(FrameSize, new Vector(96, 96));
        using var dc = image.CreateDrawingContext();
        dc.FillRectangle(Brushes.Black, new Rect(0, 0, 960, 600));
        double x = (double.Parse(_device.XPosition, CultureInfo.CurrentCulture) % 30) * 2;
        double y = (double.Parse(_device.YPosition, CultureInfo.CurrentCulture) % 30) * 2;
        using var mirror = dc.PushTransform(Matrix.CreateScale(MirrorX ? -1 : 1, MirrorY ? -1 : 1) *
            Matrix.CreateTranslation(MirrorX ? 960 : 0, MirrorY ? 600 : 0));
        using var offset = dc.PushTransform(Matrix.CreateTranslation(x, y));
        int light = _device.LightSources.Sum(source => source.Channels.Sum(channel => channel.Output)) / 24;
        int shade = Math.Clamp(34 + light + Exposure / 1200 + _sequence++ % 3, 25, 165);
        var tray = new SolidColorBrush(Color.FromRgb((byte)shade, (byte)(shade + 8), (byte)(shade + 12)));
        dc.FillRectangle(tray, new Rect(-60, -60, 1080, 720));
        var casing = new SolidColorBrush(Color.Parse("#22303A"));
        var silicon = new SolidColorBrush(Color.FromRgb((byte)(shade + 14), (byte)(shade + 29), (byte)(shade + 33)));
        var contact = new SolidColorBrush(Color.Parse("#B9AD86"));
        var outline = new Pen(Brushes.SlateGray, 2);
        for (int row = 0; row < 4; row++)
        for (int col = 0; col < 6; col++)
        {
            var chip = DemoBounds(row, col);
            var body = new Rect(chip.X, chip.Y, chip.Width, chip.Height);
            dc.DrawRectangle(casing, outline, body.Inflate(5), 5, 5);
            dc.FillRectangle(silicon, body.Deflate(7));
            for (int pin = 0; pin < 8; pin++)
            {
                dc.FillRectangle(contact, new Rect(chip.X + 11 + pin * 13, chip.Y + 1, 5, 6));
                dc.FillRectangle(contact, new Rect(chip.X + 11 + pin * 13, chip.Bottom - 7, 5, 6));
            }
            dc.DrawEllipse(contact, null, new Point(chip.X + 15, chip.Y + 16), 3, 3);
            dc.DrawText(new FormattedText($"IC  {row * 6 + col + 1:00}", CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, Typeface.Default, 14, Brushes.Gainsboro), body.Center - new Vector(20, 9));
        }
        return image;
    }

    public static PixelRect DemoBounds(int row, int col) => new(44 + col * 155, 41 + row * 142, 112, 90);

    public static byte[] Encode(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return stream.ToArray();
    }

    public static byte[] Crop(byte[] image, PixelRect bounds, PixelSize canvasSize = default)
    {
        if (canvasSize.Width < 1 || canvasSize.Height < 1) canvasSize = bounds.Size;
        using var stream = new MemoryStream(image, writable: false);
        using var source = new Bitmap(stream);
        using var crop = new RenderTargetBitmap(canvasSize, new Vector(96, 96));
        using (var dc = crop.CreateDrawingContext())
            dc.DrawImage(source, new Rect(bounds.X * source.Size.Width / source.PixelSize.Width,
                bounds.Y * source.Size.Height / source.PixelSize.Height,
                bounds.Width * source.Size.Width / source.PixelSize.Width,
                bounds.Height * source.Size.Height / source.PixelSize.Height), new Rect(0, 0, canvasSize.Width, canvasSize.Height));
        return Encode(crop);
    }

    public void Dispose() { _timer.Stop(); Frame?.Dispose(); Frame = null; }
}
