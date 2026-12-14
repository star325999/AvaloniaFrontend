using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using AvaloniaFrontend.Models;

namespace AvaloniaFrontend.Controls;

internal sealed class ImageViewer : UserControl
{
    private readonly Viewport _viewport;
    private bool _ownsImage;
    private readonly TextBlock _size = Ui.Label("");
    private readonly TextBlock _position = Ui.Label("");
    private readonly TextBlock _channels = Ui.Label("");
    private readonly TextBlock _value = Ui.Label("");
    private readonly StackPanel _statusRow;
    private static readonly FilePickerFileType Png = new("PNG 图像") { Patterns = ["*.png"] };

    public StackPanel StatusRow => _statusRow;

    public ImageViewer(bool tools = false, bool status = true, bool contextMenu = true, bool inspectionRegions = false)
    {
        _viewport = new Viewport(inspectionRegions);
        _statusRow = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 24,
            Children = { _size, _position, _value, _channels }
        };
        _viewport.InspectionRegionDrawn += (kind, bounds) => InspectionRegionDrawn?.Invoke(kind, bounds);
        _viewport.RegionsPicked += region => RegionsPicked?.Invoke(region);
        _viewport.RegionsEdited += changes => RegionsEdited?.Invoke(changes);
        _viewport.InspectionDrawingEnded += () => InspectionDrawingEnded?.Invoke();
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
        if (status) bottom.Children.Add(Ui.Status(_statusRow));
        Content = Ui.Frame(null, _viewport, bottom);
    }

    public Func<Task<bool>>? ConfirmImageReplacement { get; set; }
    public event Action? ImageChanged;
    public event Action<byte[]>? FileImageLoaded;
    public event Action<InspectionRegionKind, PixelRect>? InspectionRegionDrawn;
    public event Action<IReadOnlyList<InspectionRegion>>? RegionsPicked;
    public event Action<IReadOnlyDictionary<InspectionRegion, PixelRect>>? RegionsEdited;
    public event Action? InspectionDrawingEnded;

    public void DrawInspectionRegion(InspectionRegionKind kind) => _viewport.DrawInspectionRegion(kind);

    public void ShowInspectionRegions(IReadOnlyList<InspectionRegion> regions, IEnumerable<InspectionRegion> selected) =>
        _viewport.ShowInspectionRegions(regions, selected);

    public event Action<IReadOnlyCollection<InspectionRegion>>? DeleteRegionsRequested
    {
        add => _viewport.DeleteRegionsRequested += value;
        remove => _viewport.DeleteRegionsRequested -= value;
    }

    public bool CanEditRegions { set => _viewport.CanEditRegions = value; }
    public event Action<InspectionRegion>? RegionOpened
    {
        add => _viewport.RegionOpened += value;
        remove => _viewport.RegionOpened -= value;
    }
    public PixelSize ImageSize => _viewport.Bitmap?.PixelSize ?? default;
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
            if (ConfirmImageReplacement is { } confirm && !await confirm()) return false;
            await using var stream = await file.OpenReadAsync();
            if (FileImageLoaded is null) Load(stream);
            else
            {
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer);
                buffer.Position = 0;
                Load(buffer);
                FileImageLoaded(buffer.ToArray());
            }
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
        SetImage(new Bitmap(stream));
    }

    public void ClearImage()
    {
        _viewport.CancelInspectionDrawing();
        if (_ownsImage) _viewport.Bitmap?.Dispose();
        _ownsImage = false;
        _viewport.Bitmap = null;
        _viewport.Remove(true);
        _viewport.Fit();
        _size.Text = _channels.Text = _value.Text = _position.Text = "";
    }

    public void SetImage(Bitmap image, bool fit = true)
    {
        _viewport.CancelInspectionDrawing();
        _viewport.Bitmap?.Dispose();
        _ownsImage = true;
        _viewport.Bitmap = image;
        _viewport.Remove(true);
        if (fit) _viewport.Fit();
        _size.Text = $"{image.PixelSize.Width} × {image.PixelSize.Height}";
        _channels.Text = "图像";
        ImageChanged?.Invoke();
    }

    public void ShowCameraFrame(Bitmap? image)
    {
        if (ReferenceEquals(_viewport.Bitmap, image)) return;
        if (_ownsImage) _viewport.Bitmap?.Dispose();
        _ownsImage = false;
        _viewport.Bitmap = image;
        _size.Text = image is null ? "" : $"{image.PixelSize.Width} × {image.PixelSize.Height}";
        _viewport.InvalidateVisual();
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
        private static readonly Pen MarkPen = new(Brushes.LightGreen, 2);
        private static readonly Pen SelectionPen = new(Brushes.Gold, 2);
        private static readonly Cursor InspectionCursor = new(StandardCursorType.Cross);
        private static readonly Cursor MoveCursor = new(StandardCursorType.SizeAll);
        private static readonly Cursor PanCursor = new(StandardCursorType.Hand);
        private static readonly Cursor HorizontalResizeCursor = new(StandardCursorType.SizeWestEast);
        private static readonly Cursor VerticalResizeCursor = new(StandardCursorType.SizeNorthSouth);
        private static readonly Cursor DownRightResizeCursor = new(StandardCursorType.TopLeftCorner);
        private static readonly Cursor UpRightResizeCursor = new(StandardCursorType.TopRightCorner);
        private const double ResizeMargin = 6;
        private readonly bool _inspectionRegions;
        private readonly List<(string Kind, Rect Rect)> _regions = [];
        private IReadOnlyList<InspectionRegion> _inspectionOverlays = Array.Empty<InspectionRegion>();
        private HashSet<InspectionRegion> _selection = [];
        private Point? _marqueeStart;
        private Point _marqueeEnd;
        private readonly Dictionary<string, FormattedText> _labels = [];
        private static readonly Pen MarqueePen = new(Brushes.Gold, 1, DashStyle.Dash);
        private static readonly IBrush MarqueeFill = new SolidColorBrush(Color.FromArgb(32, 255, 215, 0));
        private InspectionRegionKind? _drawKind;
        private IPointer? _regionPointer;
        private Point _drawStart;
        private PixelRect? _draft;
        private RegionDrag? _edit;
        private Point _pressPosition;
        private bool _dragMoved;
        private bool _openOnClick;
        private readonly byte[] _pixel = new byte[4];
        private Vector _offset;
        private double _zoom = 1;
        private Point _panStart;
        private Vector _panOffset;
        private IPointer? _panPointer;
        private MouseButton _panButton;
        private bool _panMoved;
        private Point? _cross;
        private int _selected = -1;

        public Viewport(bool inspectionRegions)
        {
            ClipToBounds = true;
            _inspectionRegions = inspectionRegions;
            Focusable = inspectionRegions;
        }

        public event Action<InspectionRegionKind, PixelRect>? InspectionRegionDrawn;
        public event Action<IReadOnlyList<InspectionRegion>>? RegionsPicked;
        public event Action<IReadOnlyDictionary<InspectionRegion, PixelRect>>? RegionsEdited;
        public event Action? InspectionDrawingEnded;

        public event Action<IReadOnlyCollection<InspectionRegion>>? DeleteRegionsRequested;

        public bool CanEditRegions { get; set; } = true;
        public event Action<InspectionRegion>? RegionOpened;
        public Bitmap? Bitmap { get; set; }
        public bool ShowCross { get; set; }
        public bool SetCross { get; set; }
        public bool FlipX { get; set; }
        public bool FlipY { get; set; }
        public string Mode { get; set; } = "";

        public void DrawInspectionRegion(InspectionRegionKind kind)
        {
            if (!_inspectionRegions || Bitmap is null) return;
            CancelInspectionDrawing();
            _drawKind = kind;
            Cursor = InspectionCursor;
            Focus();
        }

        public void CancelInspectionDrawing()
        {
            if (_drawKind is null && _edit is null && _marqueeStart is null) return;
            bool drawing = _drawKind is not null;
            var pointer = _regionPointer;
            _regionPointer = null;
            _drawKind = null;
            _edit = null;
            _marqueeStart = null;
            _draft = null;
            ClearValue(CursorProperty);
            pointer?.Capture(null);
            InvalidateVisual();
            if (drawing) InspectionDrawingEnded?.Invoke();
        }

        public void ShowInspectionRegions(IReadOnlyList<InspectionRegion> regions, IEnumerable<InspectionRegion> selected)
        {
            if (!ReferenceEquals(_inspectionOverlays, regions)) _labels.Clear();
            _inspectionOverlays = regions;
            _selection = selected.ToHashSet();
            InvalidateVisual();
        }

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

                foreach (var overlay in _inspectionOverlays)
                {
                    var frame = OverlayRect(rect, _edit?.BoundsOf(overlay) ?? overlay.Bounds);
                    if (!frame.Intersects(bounds)) continue;
                    var pen = OverlayPen(overlay);
                    context.DrawRectangle(null, _selection.Contains(overlay) ? SelectionPen : pen, frame);
                    if (overlay.Caption is not { } caption) continue;
                    if (!_labels.TryGetValue(caption, out var label))
                        _labels[caption] = label = new FormattedText(caption, System.Globalization.CultureInfo.CurrentCulture,
                            FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);
                    context.FillRectangle(pen.Brush!, new Rect(frame.X, frame.Y, label.Width + 8, label.Height + 2));
                    context.DrawText(label, frame.TopLeft + new Vector(4, 1));
                }
                if (_marqueeStart is { } start)
                    context.DrawRectangle(MarqueeFill, MarqueePen, new Rect(start, _marqueeEnd).Normalize());
                if (_draft is { } draft && _drawKind is { } drawKind)
                    DrawInspectionOverlay(context, rect, draft, RegionPen(drawKind));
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
            if (_regionPointer is not null || _panPointer is not null)
            {
                e.Handled = true;
                return;
            }
            var button = point.Properties.PointerUpdateKind;
            if (_inspectionRegions && button == PointerUpdateKind.LeftButtonPressed)
            {
                if (Bitmap is not null && CanEditRegions && e.KeyModifiers.HasFlag(KeyModifiers.Control))
                {
                    CancelInspectionDrawing();
                    _marqueeStart = _marqueeEnd = position;
                    _regionPointer = e.Pointer;
                    Focus();
                    e.Pointer.Capture(this);
                }
                else if (Bitmap is not null && _drawKind is not null)
                {
                    if (ImageRect.Contains(position))
                    {
                        _drawStart = InspectionPixel(position, clamp: true);
                        _regionPointer = e.Pointer;
                        e.Pointer.Capture(this);
                    }
                }
                else if (Bitmap is not null && HitRegion(position) is { } hit)
                {
                    if (!_selection.Contains(hit.Region) || _selection.Count == 1)
                        RegionsPicked?.Invoke([hit.Region]);
                    _openOnClick = e.ClickCount == 2 && _selection.Count == 1 && RegionOpened is not null;
                    if (!CanEditRegions) { e.Handled = true; return; }
                    _pressPosition = position;
                    _dragMoved = false;
                    _edit = new RegionDrag(hit.Region, hit.Edges, InspectionPixel(position), _selection);
                    _regionPointer = e.Pointer;
                    Cursor = _edit.IsGroup ? MoveCursor : EditCursor(hit.Edges);
                    Focus();
                    e.Pointer.Capture(this);
                }
                else if (Bitmap is not null)
                {
                    StartPan(e.Pointer, MouseButton.Left, position);
                }
                e.Handled = true;
                return;
            }
            if (button == PointerUpdateKind.MiddleButtonPressed ||
                (button == PointerUpdateKind.LeftButtonPressed && Mode == "平移"))
            {
                if (!_inspectionRegions || Bitmap is not null)
                    StartPan(e.Pointer, button == PointerUpdateKind.MiddleButtonPressed ? MouseButton.Middle : MouseButton.Left, position);
                if (_inspectionRegions) e.Handled = true;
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
            var position = e.GetPosition(this);
            if (e.Pointer == _regionPointer)
            {
                if (_marqueeStart.HasValue) _marqueeEnd = position;
                else if (_edit is { } edit)
                {
                    _dragMoved |= ((Vector)(position - _pressPosition)).Length > 3;
                    edit.Update(InspectionPixel(position), Bitmap!.PixelSize);
                }
                else _draft = InspectionBounds(position);
                InvalidateVisual();
                e.Handled = true;
                return;
            }
            if (e.Pointer == _panPointer)
            {
                var delta = position - _panStart;
                _panMoved |= position != _panStart;
                _offset = _panOffset + delta;
                InvalidateVisual();
                if (_inspectionRegions) e.Handled = true;
                return;
            }
            UpdateInspectionCursor(position);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            var position = e.GetPosition(this);
            if (e.Pointer == _regionPointer && e.InitialPressMouseButton == MouseButton.Left)
            {
                if (_marqueeStart is { } start)
                {
                    CancelInspectionDrawing();
                    var next = _selection.ToList();
                    if (((Vector)(position - start)).Length < 4)
                    {
                        if (HitRegion(position) is { } hit && !next.Remove(hit.Region)) next.Add(hit.Region);
                    }
                    else
                    {
                        var area = new Rect(start, position).Normalize();
                        next.AddRange(_inspectionOverlays.Where(r => r.IsSelectable && !_selection.Contains(r) &&
                            area.Intersects(OverlayRect(ImageRect, r.Bounds))));
                    }
                    RegionsPicked?.Invoke(next);
                }
                else if (_edit is { } edit)
                {
                    edit.Update(InspectionPixel(position), Bitmap!.PixelSize);
                    var changes = edit.Changes();
                    CancelInspectionDrawing();
                    if (changes.Count > 0) RegionsEdited?.Invoke(changes);
                    else if (_openOnClick && !_dragMoved) RegionOpened?.Invoke(edit.Anchor);
                    else if (edit.IsGroup && !_dragMoved) RegionsPicked?.Invoke([edit.Anchor]);
                }
                else if (_drawKind is { } kind)
                {
                    var bounds = InspectionBounds(position);
                    CancelInspectionDrawing();
                    if (bounds.Width > 0 && bounds.Height > 0) InspectionRegionDrawn?.Invoke(kind, bounds);
                }
                UpdateInspectionCursor(position);
                e.Handled = true;
                return;
            }
            if (e.Pointer != _panPointer || e.InitialPressMouseButton != _panButton) return;
            var finalDelta = position - _panStart;
            bool clearSelection = _inspectionRegions && _panButton == MouseButton.Left && !_panMoved && position == _panStart;
            _offset = _panOffset + finalDelta;
            _panPointer = null;
            e.Pointer.Capture(null);
            if (clearSelection) RegionsPicked?.Invoke([]);
            UpdateInspectionCursor(position);
            InvalidateVisual();
            if (_inspectionRegions) e.Handled = true;
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            if (_regionPointer is null && _panPointer is null) Zoom(e.Delta.Y > 0 ? 1.25 : .8, e.GetPosition(this));
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            if (e.Pointer == _regionPointer)
            {
                _regionPointer = null;
                CancelInspectionDrawing();
            }
            if (e.Pointer == _panPointer)
            {
                _panPointer = null;
                UpdateInspectionCursor(default);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (CanEditRegions && e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None &&
                _selection.Count > 0 && _drawKind is null && _regionPointer is null && DeleteRegionsRequested is not null)
            {
                e.Handled = true;
                DeleteRegionsRequested(_selection);
                return;
            }
            if (e.Key != Key.Escape || (_drawKind is null && _edit is null && _marqueeStart is null)) return;
            CancelInspectionDrawing();
            e.Handled = true;
        }

        private void StartPan(IPointer pointer, MouseButton button, Point position)
        {
            _panPointer = pointer;
            _panButton = button;
            _panStart = position;
            _panOffset = _offset;
            _panMoved = false;
            if (_inspectionRegions) Cursor = PanCursor;
            pointer.Capture(this);
        }

        private void UpdateInspectionCursor(Point position)
        {
            if (!_inspectionRegions || Bitmap is null) return;
            Cursor = _drawKind is not null ? InspectionCursor :
                HitRegion(position) is { } hit ? (CanEditRegions ? (_selection.Count > 1 && _selection.Contains(hit.Region) ? MoveCursor : EditCursor(hit.Edges)) : PanCursor) : PanCursor;
        }

        private (InspectionRegion Region, InspectionEdges Edges)? HitRegion(Point position)
        {
            var image = ImageRect;
            if (image.Width <= 0) return null;
            InspectionRegion? best = null;
            InspectionEdges bestEdges = InspectionEdges.None;
            bool bestContains = false;
            long bestArea = long.MaxValue;
            for (int index = _inspectionOverlays.Count - 1; index >= 0; index--)
            {
                var region = _inspectionOverlays[index];
                if (!region.IsSelectable) continue;
                var displayed = OverlayRect(image, region.Bounds);
                if (!displayed.Inflate(ResizeMargin).Contains(position)) continue;

                bool contains = displayed.Contains(position);
                long area = (long)region.Bounds.Width * region.Bounds.Height;
                if ((bestContains && !contains) || (contains == bestContains && area >= bestArea)) continue;

                var horizontal = NearestEdge(position.X, displayed.X, displayed.Right, InspectionEdges.Left, InspectionEdges.Right);
                var vertical = NearestEdge(position.Y, displayed.Y, displayed.Bottom, InspectionEdges.Top, InspectionEdges.Bottom);
                var edges = horizontal | vertical;
                if (!contains && edges == InspectionEdges.None) continue;

                best = region;
                bestEdges = edges;
                bestContains = contains;
                bestArea = area;
            }
            return best is not null ? (best, bestEdges) : null;
        }

        private static InspectionEdges NearestEdge(double value, double minimum, double maximum,
            InspectionEdges start, InspectionEdges end)
        {
            double toStart = Math.Abs(value - minimum);
            double toEnd = Math.Abs(value - maximum);
            double margin = value >= minimum && value <= maximum ? Math.Min(ResizeMargin, (maximum - minimum) / 3) : ResizeMargin;
            if (Math.Min(toStart, toEnd) > margin) return InspectionEdges.None;
            return toStart <= toEnd ? start : end;
        }

        private static Cursor EditCursor(InspectionEdges edges) => edges switch
        {
            InspectionEdges.Left or InspectionEdges.Right => HorizontalResizeCursor,
            InspectionEdges.Top or InspectionEdges.Bottom => VerticalResizeCursor,
            (InspectionEdges.Left | InspectionEdges.Top) or (InspectionEdges.Right | InspectionEdges.Bottom) => DownRightResizeCursor,
            (InspectionEdges.Right | InspectionEdges.Top) or (InspectionEdges.Left | InspectionEdges.Bottom) => UpRightResizeCursor,
            _ => MoveCursor
        };

        private Point InspectionPixel(Point point, bool clamp = false)
        {
            var rect = ImageRect;
            if (rect.Width == 0 || rect.Height == 0) return default;
            var size = Bitmap!.PixelSize;
            double x = (point.X - rect.X) / rect.Width * size.Width;
            double y = (point.Y - rect.Y) / rect.Height * size.Height;
            if (clamp)
            {
                x = Math.Clamp(x, 0, size.Width);
                y = Math.Clamp(y, 0, size.Height);
            }
            return new Point(FlipX ? size.Width - x : x, FlipY ? size.Height - y : y);
        }

        private PixelRect InspectionBounds(Point end)
        {
            if (ImageRect.Width <= 0 || ImageRect.Height <= 0) return default;
            var pixel = InspectionPixel(end, clamp: true);
            int left = (int)Math.Round(Math.Min(_drawStart.X, pixel.X));
            int top = (int)Math.Round(Math.Min(_drawStart.Y, pixel.Y));
            int right = (int)Math.Round(Math.Max(_drawStart.X, pixel.X));
            int bottom = (int)Math.Round(Math.Max(_drawStart.Y, pixel.Y));
            return new PixelRect(left, top, right - left, bottom - top);
        }

        private static readonly Dictionary<string, Pen> MapPens = new();
        private static Pen OverlayPen(InspectionRegion region)
        {
            if (region.BrushKey is not { } key) return RegionPen(region.Kind);
            if (!MapPens.TryGetValue(key, out var pen)) MapPens[key] = pen = new Pen(Ui.Brush(key), 2);
            return pen;
        }

        private static Pen RegionPen(InspectionRegionKind kind) => kind == InspectionRegionKind.Mark ? MarkPen : RoiPen;

        private Rect OverlayRect(Rect displayedImage, PixelRect region)
        {
            var size = Bitmap!.PixelSize;
            double x = FlipX ? size.Width - region.Right : region.X;
            double y = FlipY ? size.Height - region.Bottom : region.Y;
            double scale = displayedImage.Width / size.Width;
            return new Rect(displayedImage.X + x * scale, displayedImage.Y + y * scale, region.Width * scale, region.Height * scale);
        }

        private void DrawInspectionOverlay(DrawingContext context, Rect displayedImage, PixelRect region, Pen pen) =>
            context.DrawRectangle(null, pen, OverlayRect(displayedImage, region));
    }
}
