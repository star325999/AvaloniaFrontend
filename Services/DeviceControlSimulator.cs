namespace AvaloniaFrontend.Services;

internal readonly record struct DevicePosition(decimal X, decimal Y, decimal H, decimal T)
{
    internal const decimal CoordinateLimit = 1_000_000_000m;

    public bool IsInRange =>
        Math.Abs(X) <= CoordinateLimit && Math.Abs(Y) <= CoordinateLimit &&
        Math.Abs(H) <= CoordinateLimit && Math.Abs(T) <= CoordinateLimit;
}

internal sealed class DeviceControlSimulator
{
    public DevicePosition Position { get; private set; }

    public async Task MoveAsync(DevicePosition target, Action<DevicePosition> reportPosition,
        CancellationToken cancellationToken)
    {
        var start = Position;
        const int samples = 6;

        for (int sample = 1; sample <= samples; sample++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(55), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            decimal fraction = (decimal)sample / samples;
            Position = new DevicePosition(
                Interpolate(start.X, target.X, fraction),
                Interpolate(start.Y, target.Y, fraction),
                Interpolate(start.H, target.H, fraction),
                Interpolate(start.T, target.T, fraction));
            reportPosition(Position);
        }
    }

    public int GetLightOutput(bool masterEnabled, bool sourceEnabled, decimal? brightness) =>
        masterEnabled && sourceEnabled ? (int)Math.Clamp(brightness ?? 0m, 0m, 255m) : 0;

    private static decimal Interpolate(decimal start, decimal end, decimal fraction) =>
        decimal.Round(start + (end - start) * fraction, 3);
}
