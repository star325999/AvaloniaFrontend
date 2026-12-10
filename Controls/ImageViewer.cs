using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace AvaloniaFrontend.Controls;

internal sealed class ImageViewer : UserControl
{
    private readonly Viewport _viewport = new();
    private readonly TextBlock _size = Ui.Label("");
    private readonly TextBlock _position = Ui.Label("");
    private readonly TextBlock _channels = Ui.Label("");
    private readonly TextBlock _value = Ui.Label("");
    private static readonly FilePickerFileType Png = new("PNG 图像") { Patterns = ["*.png"] };

    public ImageViewer(bool tools = false, bool status = true, bool contextMenu = true)
    {
        _viewport.PointerMoved += (_, e) =>
        {
            var point = _viewport.ImagePoint(e.GetPosition(_viewport));
            _position.Text = point is {} p ? $"{(int)p.X},{(int)p.Y}" : "";
            _value.Text = point is {} pixel ? _viewport.PixelText(pixel) : "";
        };
        _viewport.PointerExited += (_, _) => { _position.Text = ""; _value.Text = ""; };
        if (contextMenu)
            _viewport.ContextMenu = new ContextMenu { ItemsSource = new[] {
                Ui.Item("适应窗体", Fit), Ui.Item("打开图片", async () => await Open()),
                Ui.Item("保存图片", async () => await Save(false)), Ui.Item("保存窗口", async () => await Save(true)),
                Ui.Item("注册模板", async () => await Save(false, "注册模板")) } };

        var bottom = new StackPanel();
        if (tools)
        {
            var sets = new ComboBox { ItemsSource = new[] { "并集", "交集", "差集" }, PlaceholderText = "集合类型", MinWidth = 92 };
            bottom.Children.Add(Ui.Bar(
                Ui.Button("箭头", () => _viewport.Mode = "", true, "↖"), Ui.Button("放大", () => Zoom(1.25), true, "+"),
                Ui.Button("缩小", () => Zoom(.8), true, "−"), Ui.Button("平移", () => _viewport.Mode = "平移", true, "✥"),
                Ui.Button("矩形", () => _viewport.Mode = "矩形", true, "□"), Ui.Button("旋转矩形", () => _viewport.Mode = "旋转矩形", true, "◇"),
                Ui.Button("圆", () => _viewport.Mode = "圆", true, "○"), Ui.Button("椭圆", () => _viewport.Mode = "椭圆", true, "⬭"),
                Ui.Button("删除选中项", () => _viewport.Remove(false), true, "×"), Ui.Button("删除所有", () => _viewport.Remove(true), true, "⌫"), sets));
        }
        if (status) bottom.Children.Add(Ui.Status(new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 24,
            Children = { _size, _position, _value, _channels }
        }));
        Content = Ui.Frame(null, _viewport, bottom);
    }

    public bool HasImage => _viewport.Bitmap is not null;
    public bool ShowCross { set { _viewport.ShowCross = value; _viewport.InvalidateVisual(); } }
    public bool SetCross { set => _viewport.SetCross = value; }
    public void Flip(bool horizontal)
    {
        if (horizontal) _viewport.FlipX = !_viewport.FlipX;
        else _viewport.FlipY = !_viewport.FlipY;
        _viewport.InvalidateVisual();
    }
    public void Fit() => _viewport.Fit();
    public void Zoom(double amount) => _viewport.Zoom(amount, _viewport.Bounds.Center);

    public async Task<string?> Open(Control? owner = null)
    {
        var file = await Ui.Open(owner ?? this, "打开图片", Ui.Images, FilePickerFileTypes.All);
        if (file is null) return null;
        return await LoadFile(file, owner) ? file.Name : null;
    }

    public async Task<bool> LoadFile(IStorageFile file, Control? owner = null)
    {
        try
        {
            await using var stream = await file.OpenReadAsync();
            Load(stream);
            return true;
        }
        catch (Exception ex)
        {
            await Ui.Message(Ui.Owner(owner ?? this), "打开图片", ex.Message);
            return false;
        }
    }

    public void Load(Stream stream)
    {
        var image = new Bitmap(stream);
        _viewport.Bitmap?.Dispose();
        _viewport.Bitmap = image;
        _viewport.Remove(true);
        _viewport.Fit();
        _size.Text = $"{image.PixelSize.Width} × {image.PixelSize.Height}";
        _channels.Text = "图像";
    }

    public async Task Save(bool capture, string? command = null)
    {
        if (!HasImage) return;
        var file = await Ui.Save(this, command ?? (capture ? "保存窗口" : "保存图片"), capture ? "window.png" : "image.png", "png", Png);
        if (file is null) return;
        try
        {
            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek) stream.SetLength(0);
            if (!capture) _viewport.Bitmap!.Save(stream);
            else
            {
                using var snapshot = new RenderTargetBitmap(PixelSize.FromSize(_viewport.Bounds.Size, 1));
                snapshot.Render(_viewport);
                snapshot.Save(stream);
            }
        }
        catch (Exception ex) { await Ui.Message(Ui.Owner(this), "保存图像", ex.Message); }
    }

    private sealed class Viewport : Control
    {
        private static readonly Pen CrossPen = new(Brushes.LightGreen);
        private static readonly Pen RoiPen = new(Brushes.DeepSkyBlue, 2);
        private static readonly Pen SelectionPen = new(Brushes.Gold, 2);
        private readonly List<(string Kind, Rect Rect)> _regions = [];
        private readonly byte[] _pixel = new byte[4];
        private Vector _offset;
        private double _zoom = 1;
        private Point _last;
        private Point? _cross;
        private bool _panning;
        private int _selected = -1;

        public Viewport() { ClipToBounds = true; }

        public Bitmap? Bitmap { get; set; }
        public bool ShowCross { get; set; }
        public bool SetCross { get; set; }
        public bool FlipX { get; set; }
        public bool FlipY { get; set; }
        public string Mode { get; set; } = "";

        private Rect ImageRect
        {
            get
            {
                if (Bitmap is null || Bounds.Width == 0 || Bounds.Height == 0) return default;
                var size = Bitmap.PixelSize;
                var ratio = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height) * _zoom;
                return new Rect((Bounds.Width - size.Width * ratio) / 2 + _offset.X,
                    (Bounds.Height - size.Height * ratio) / 2 + _offset.Y, size.Width * ratio, size.Height * ratio);
            }
        }

        public Point? ImagePoint(Point position)
        {
            var rect = ImageRect;
            if (Bitmap is null || !rect.Contains(position) || rect.Width == 0) return null;
            var x = (position.X - rect.X) / rect.Width * Bitmap.PixelSize.Width;
            var y = (position.Y - rect.Y) / rect.Height * Bitmap.PixelSize.Height;
            return new Point(FlipX ? Bitmap.PixelSize.Width - 1 - x : x, FlipY ? Bitmap.PixelSize.Height - 1 - y : y);
        }

        public string PixelText(Point pixel)
        {
            if (Bitmap?.Format is not {} format || (format != Avalonia.Platform.PixelFormat.Bgra8888 && format != Avalonia.Platform.PixelFormat.Rgba8888)) return "";
            var x = Math.Clamp((int)pixel.X, 0, Bitmap.PixelSize.Width - 1);
            var y = Math.Clamp((int)pixel.Y, 0, Bitmap.PixelSize.Height - 1);
            var pinned = System.Runtime.InteropServices.GCHandle.Alloc(_pixel, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { Bitmap.CopyPixels(new PixelRect(x, y, 1, 1), pinned.AddrOfPinnedObject(), 4, 4); }
            catch (NotSupportedException) { return ""; }
            finally { pinned.Free(); }
            return format == Avalonia.Platform.PixelFormat.Bgra8888 ? $"{_pixel[2]},{_pixel[1]},{_pixel[0]}" : $"{_pixel[0]},{_pixel[1]},{_pixel[2]}";
        }

        public void Fit() { _zoom = 1; _offset = default; InvalidateVisual(); }

        public void Zoom(double amount, Point center)
        {
            if (Bitmap is null) return;
            var next = Math.Clamp(_zoom * amount, .1, 30);
            var local = center - new Point(Bounds.Width / 2, Bounds.Height / 2);
            _offset = local + (_offset - local) * (next / _zoom);
            _zoom = next;
            InvalidateVisual();
        }

        public void Remove(bool all)
        {
            if (all) _regions.Clear();
            else if (_selected >= 0) _regions.RemoveAt(_selected);
            _selected = -1;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            var bounds = new Rect(Bounds.Size);
            context.FillRectangle(Ui.Brush("ImageBrush"), bounds);
            if (Bitmap is not null)
            {
                var rect = ImageRect;
                using (context.PushTransform(Matrix.CreateTranslation(-rect.Center.X, -rect.Center.Y) *
                    Matrix.CreateScale(FlipX ? -1 : 1, FlipY ? -1 : 1) * Matrix.CreateTranslation(rect.Center.X, rect.Center.Y)))
                    context.DrawImage(Bitmap, rect);

                for (var i = 0; i < _regions.Count; i++)
                {
                    var (kind, region) = _regions[i];
                    var scale = rect.Width / Bitmap.PixelSize.Width;
                    var drawn = new Rect(rect.X + region.X * scale, rect.Y + region.Y * scale, region.Width * scale, region.Height * scale);
                    var pen = i == _selected ? SelectionPen : RoiPen;
                    if (kind is "圆" or "椭圆") context.DrawEllipse(null, pen, drawn);
                    else context.DrawRectangle(null, pen, drawn);
                }
            }
            if (ShowCross)
            {
                var point = _cross is {} cross ? new Point(cross.X * bounds.Width, cross.Y * bounds.Height) : bounds.Center;
                context.DrawLine(CrossPen, new Point(point.X, 0), new Point(point.X, bounds.Height));
                context.DrawLine(CrossPen, new Point(0, point.Y), new Point(bounds.Width, point.Y));
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var point = e.GetCurrentPoint(this);
            var position = point.Position;
            if (point.Properties.IsMiddleButtonPressed || (point.Properties.IsLeftButtonPressed && Mode == "平移"))
            {
                _last = position;
                _panning = true;
                e.Pointer.Capture(this);
            }
            else if (point.Properties.IsLeftButtonPressed)
            {
                if (SetCross) _cross = new Point(position.X / Bounds.Width, position.Y / Bounds.Height);
                else if (ImagePoint(position) is {} imagePoint)
                {
                    if (Mode.Length > 0)
                    {
                        var height = Mode == "椭圆" ? 60 : 100;
                        _regions.Add((Mode, new Rect(imagePoint.X - 50, imagePoint.Y - height / 2, 100, height)));
                        _selected = _regions.Count - 1;
                        Mode = "";
                    }
                    else _selected = _regions.FindLastIndex(region => region.Rect.Contains(imagePoint));
                }
                InvalidateVisual();
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (!_panning) return;
            var position = e.GetPosition(this);
            _offset += position - _last;
            _last = position;
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (!_panning) return;
            _panning = false;
            e.Pointer.Capture(null);
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            Zoom(e.Delta.Y > 0 ? 1.25 : .8, e.GetPosition(this));
        }
    }
}
