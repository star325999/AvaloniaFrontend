using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using AvaloniaFrontend.Services;

namespace AvaloniaFrontend.ViewModels;

internal enum JogDirection { UpLeft, Up, UpRight, Left, Right, DownLeft, Down, DownRight, HPlus, HMinus, TPlus, TMinus }
internal enum DevicePointKind { TopLeft, BottomRight, H, T }

internal sealed class DeviceControlViewModel : DeviceObservable
{
    private const decimal MinimumStep = 0.001m;
    private const decimal MaximumStep = 1000m;
    private readonly DeviceControlSimulator _simulator = new();
    private readonly DeviceCommand _jogCommand;
    private CancellationTokenSource? _movement;
    private string _stepText = FormatCoordinate(1m);
    private string _motionStatus = "就绪";
    private bool _masterLightEnabled;

    public DeviceControlViewModel()
    {
        _jogCommand = new DeviceCommand(async parameter =>
        {
            if (parameter is JogDirection direction)
                await JogAsync(direction);
        }, () => !IsMoving && TryReadCoordinate(StepText, MinimumStep, MaximumStep, out _));

        Points =
        [
            new(this, DevicePointKind.TopLeft, "左上角"),
            new(this, DevicePointKind.BottomRight, "右下角"),
            new(this, DevicePointKind.H, "H 轴"),
            new(this, DevicePointKind.T, "T 轴")
        ];
        LightSources =
        [
            new("光源 1", _simulator, () => MasterLightEnabled),
            new("光源 2", _simulator, () => MasterLightEnabled)
        ];
    }

    public IReadOnlyList<DevicePointViewModel> Points { get; }
    public IReadOnlyList<LightSourceViewModel> LightSources { get; }
    public ICommand JogCommand => _jogCommand;
    public string XPosition => FormatCoordinate(_simulator.Position.X);
    public string YPosition => FormatCoordinate(_simulator.Position.Y);
    public string HPosition => FormatCoordinate(_simulator.Position.H);
    public string TPosition => FormatCoordinate(_simulator.Position.T);
    public bool IsMoving => _movement is not null;

    public string StepText
    {
        get => _stepText;
        set
        {
            if (!Set(ref _stepText, value)) return;
            Notify(nameof(StepError));
            _jogCommand.Refresh();
        }
    }

    public string? StepError =>
        TryReadCoordinate(StepText, MinimumStep, MaximumStep, out _)
            ? null : "请输入 0.001–1000.000 mm 的步长，最多三位小数。";

    public string MotionStatus
    {
        get => _motionStatus;
        private set => Set(ref _motionStatus, value);
    }

    public bool MasterLightEnabled
    {
        get => _masterLightEnabled;
        set
        {
            if (!Set(ref _masterLightEnabled, value)) return;
            foreach (var source in LightSources)
                source.RefreshOutput();
        }
    }

    public void CancelMotion() => _movement?.Cancel();

    internal void CapturePoint(DevicePointViewModel point)
    {
        if (IsMoving) return;
        var position = _simulator.Position;
        point.First = FormatCoordinate(point.Kind switch
        {
            DevicePointKind.H => position.H,
            DevicePointKind.T => position.T,
            _ => position.X
        });
        if (point.IsCorner) point.Second = FormatCoordinate(position.Y);
        MotionStatus = $"已记录{point.Name}当前位置";
    }

    internal Task MoveToPointAsync(DevicePointViewModel point)
    {
        if (!point.TryRead(out decimal first, out decimal second)) return Task.CompletedTask;
        var position = _simulator.Position;
        var target = point.Kind switch
        {
            DevicePointKind.H => position with { H = first },
            DevicePointKind.T => position with { T = first },
            _ => position with { X = first, Y = second }
        };
        return MoveAsync(target, point.Name);
    }

    private Task JogAsync(JogDirection direction)
    {
        if (!TryReadCoordinate(StepText, MinimumStep, MaximumStep, out decimal step))
            return Task.CompletedTask;

        var position = _simulator.Position;
        var target = direction switch
        {
            JogDirection.UpLeft => position with { X = position.X - step, Y = position.Y - step },
            JogDirection.Up => position with { Y = position.Y - step },
            JogDirection.UpRight => position with { X = position.X + step, Y = position.Y - step },
            JogDirection.Left => position with { X = position.X - step },
            JogDirection.Right => position with { X = position.X + step },
            JogDirection.DownLeft => position with { X = position.X - step, Y = position.Y + step },
            JogDirection.Down => position with { Y = position.Y + step },
            JogDirection.DownRight => position with { X = position.X + step, Y = position.Y + step },
            JogDirection.HPlus => position with { H = position.H + step },
            JogDirection.HMinus => position with { H = position.H - step },
            JogDirection.TPlus => position with { T = position.T + step },
            JogDirection.TMinus => position with { T = position.T - step },
            _ => position
        };
        return MoveAsync(target, "点动目标");
    }

    private async Task MoveAsync(DevicePosition target, string destination)
    {
        if (IsMoving) return;
        if (!target.IsInRange)
        {
            MotionStatus = "目标超出模拟坐标范围";
            return;
        }
        if (target == _simulator.Position)
        {
            MotionStatus = $"已在{destination}";
            return;
        }

        using var movement = new CancellationTokenSource();
        _movement = movement;
        MotionStatus = $"正在移动至{destination}…";
        RefreshMotionCommands();

        try
        {
            await _simulator.MoveAsync(target, _ => NotifyPosition(), movement.Token);
            MotionStatus = $"已到达{destination}";
        }
        catch (OperationCanceledException) when (movement.IsCancellationRequested)
        {
            MotionStatus = "已取消模拟移动";
        }
        finally
        {
            _movement = null;
            RefreshMotionCommands();
        }
    }

    private void NotifyPosition()
    {
        Notify(nameof(XPosition));
        Notify(nameof(YPosition));
        Notify(nameof(HPosition));
        Notify(nameof(TPosition));
    }

    private void RefreshMotionCommands()
    {
        Notify(nameof(IsMoving));
        _jogCommand.Refresh();
        foreach (var point in Points)
            point.RefreshCommands();
    }

    internal static string FormatCoordinate(decimal value) =>
        value.ToString("F3", CultureInfo.CurrentCulture);

    internal static bool TryReadCoordinate(string? text, decimal minimum, decimal maximum, out decimal value) =>
        decimal.TryParse(text?.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.CurrentCulture, out value) &&
        value >= minimum && value <= maximum && decimal.Round(value, 3) == value;
}

internal sealed class DevicePointViewModel : DeviceObservable
{
    private readonly DeviceCommand _captureCommand;
    private readonly DeviceCommand _moveCommand;
    private string _first = "";
    private string _second = "";

    internal DevicePointViewModel(DeviceControlViewModel device, DevicePointKind kind, string name)
    {
        Kind = kind;
        Name = name;
        _captureCommand = new DeviceCommand(_ => device.CapturePoint(this), () => !device.IsMoving);
        _moveCommand = new DeviceCommand(async _ => await device.MoveToPointAsync(this),
            () => !device.IsMoving && TryRead(out _, out _));
    }

    internal DevicePointKind Kind { get; }
    public string Name { get; }
    public bool IsCorner => Kind is DevicePointKind.TopLeft or DevicePointKind.BottomRight;
    public string FirstLabel => IsCorner ? "X" : Kind.ToString();
    public string FirstAutomationName => $"{Name} {FirstLabel} 坐标";
    public string SecondAutomationName => $"{Name} Y 坐标";
    public string CaptureAutomationName => $"{Name} 取当前位置";
    public string MoveAutomationName => $"{Name} 移动到位";
    public ICommand CaptureCommand => _captureCommand;
    public ICommand MoveCommand => _moveCommand;

    public string First
    {
        get => _first;
        set
        {
            if (Set(ref _first, value)) RefreshInput();
        }
    }

    public string Second
    {
        get => _second;
        set
        {
            if (Set(ref _second, value)) RefreshInput();
        }
    }

    public string? InputError =>
        IsInvalid(First) || (IsCorner && IsInvalid(Second))
            ? "请输入有效坐标，最多三位小数，范围 ±1,000,000,000 mm。" : null;

    internal bool TryRead(out decimal first, out decimal second)
    {
        second = 0;
        return TryParse(First, out first) && (!IsCorner || TryParse(Second, out second));
    }

    internal void RefreshCommands()
    {
        _captureCommand.Refresh();
        _moveCommand.Refresh();
    }

    private void RefreshInput()
    {
        Notify(nameof(InputError));
        _moveCommand.Refresh();
    }

    private static bool IsInvalid(string? text) => !string.IsNullOrWhiteSpace(text) && !TryParse(text, out _);

    private static bool TryParse(string? text, out decimal coordinate) =>
        DeviceControlViewModel.TryReadCoordinate(text, -DevicePosition.CoordinateLimit,
            DevicePosition.CoordinateLimit, out coordinate);
}

internal sealed class LightSourceViewModel : DeviceObservable
{
    private readonly DeviceControlSimulator _simulator;
    private readonly Func<bool> _masterEnabled;
    private bool _isEnabled;

    public LightSourceViewModel(string name, DeviceControlSimulator simulator, Func<bool> masterEnabled)
    {
        Name = name;
        _simulator = simulator;
        _masterEnabled = masterEnabled;
        Channels = Enumerable.Range(1, 4).Select(number =>
            new LightChannelViewModel(name, $"CH{number}", RefreshOutput)).ToArray();
    }

    public string Name { get; }
    public string EnableAutomationName => $"启用{Name}";
    public IReadOnlyList<LightChannelViewModel> Channels { get; }
    public string OutputStatus => !_masterEnabled() ? "总开关已关闭" : IsEnabled ? "输出已启用" : "本组已关闭";

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (Set(ref _isEnabled, value)) RefreshOutput();
        }
    }

    internal void RefreshOutput()
    {
        bool masterEnabled = _masterEnabled();
        foreach (var channel in Channels)
            channel.Output = _simulator.GetLightOutput(masterEnabled, IsEnabled, channel.Brightness);
        Notify(nameof(OutputStatus));
    }
}

internal sealed class LightChannelViewModel(string sourceName, string name, Action refreshOutput) : DeviceObservable
{
    private decimal? _brightness = 0m;
    private int _output;

    public string Name { get; } = name;
    public string BrightnessAutomationName => $"{sourceName} {Name} 亮度";
    public decimal? Brightness
    {
        get => _brightness;
        set
        {
            if (Set(ref _brightness, value)) refreshOutput();
        }
    }

    public int Output
    {
        get => _output;
        internal set => Set(ref _output, value);
    }
}

internal abstract class DeviceObservable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(name);
        return true;
    }
}

internal sealed class DeviceCommand(Action<object?> execute, Func<bool> canExecute) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canExecute();

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter)) execute(parameter);
    }

    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
