using Avalonia.Threading;
using AvaloniaFrontend.Models;

namespace AvaloniaFrontend.ViewModels;

internal enum RunPhase { Ready, Running, Paused, Stopped, Complete }

internal sealed class InspectionRun
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly Dictionary<int, bool> _passed = [];
    private TrayChip[] _queue = [];
    public InspectionPlan? Plan { get; private set; }
    public RunPhase Phase { get; private set; }
    public bool Occupied => Phase is RunPhase.Running or RunPhase.Paused;
    public TrayChip? Current => Occupied && _passed.Count < _queue.Length ? _queue[_passed.Count] : null;
    public int Done => _passed.Count;
    public int Total => _queue.Length;
    public int Errors => _passed.Count(pair => !pair.Value);
    public string Progress => $"{Phase switch { RunPhase.Running => "模拟检测中", RunPhase.Paused => "已暂停", RunPhase.Stopped => "已停止", RunPhase.Complete => "模拟检测完成", _ => "就绪" }}  ·  {Done}/{Total}";
    public event Action? Changed;

    public InspectionRun() => _timer.Tick += (_, _) => Advance();

    public void Select(InspectionPlan plan)
    {
        if (Occupied) return;
        Plan = plan;
        _queue = plan.Chips.Where(c => !c.Masked).ToArray();
        _passed.Clear();
        Phase = RunPhase.Ready;
        Changed?.Invoke();
    }

    public void Start()
    {
        if (_queue.Length == 0 || Phase == RunPhase.Running) return;
        if (Phase != RunPhase.Paused) _passed.Clear();
        Phase = RunPhase.Running;
        _timer.Start();
        Changed?.Invoke();
    }

    public void Pause()
    {
        if (Phase != RunPhase.Running) return;
        _timer.Stop();
        Phase = RunPhase.Paused;
        Changed?.Invoke();
    }

    public void Stop()
    {
        _timer.Stop();
        if (!Occupied) return;
        Phase = RunPhase.Stopped;
        Changed?.Invoke();
    }

    private void Advance()
    {
        if (Phase != RunPhase.Running || Current is not { } chip) return;
        _passed[chip.Id] = chip.Id % 7 != 0;
        if (Done == Total) { _timer.Stop(); Phase = RunPhase.Complete; }
        Changed?.Invoke();
    }

    public (string Label, string Brush) Status(TrayChip chip)
    {
        if (chip.Masked) return ("屏蔽", "MapSkipBrush");
        if (_passed.TryGetValue(chip.Id, out var ok)) return ok ? ("OK", "MapOkBrush") : ("NG", "MapNgBrush");
        if (Current == chip) return (Phase == RunPhase.Paused ? "暂停" : "检测中", "MapActiveBrush");
        return ("待检", "MapReadyBrush");
    }
}
