using System.ComponentModel;
using System.Windows.Threading;

namespace TechForge.Diagnostics.Center;

public sealed class ThermalMode : INotifyPropertyChanged
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly TimeProvider _clock;
    private CancellationTokenSource? _active;
    private DateTimeOffset? _started;
    private TimeSpan _elapsed;
    private DiagnosticResult? _latest;

    public ThermalMode(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _timer.Tick += (_, _) => Changed();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public Func<int, IProgress<DiagnosticResult>, CancellationToken, Task>? Collect { get; set; }
    public bool IsRemoteEvidence { get; init; }
    public bool CanChangeInterval { get; init; } = true;
    public bool IsVisible { get; private set; }
    public bool Running => _active is { IsCancellationRequested: false };
    public bool Busy => _active is not null;
    public int IntervalSeconds { get; set; } = 1;
    public string Status { get; set; } = "Monitoraggio fermo";
    public string Summary => $"{Status} · {IntervalSeconds} s · {(Running ? RunningElapsed : _elapsed):mm\\:ss} · {Series.Count(s => IsCurrent(s.Reading))}/{Series.Count} sensori attuali";
    private TimeSpan RunningElapsed => _started is { } start ? _clock.GetUtcNow() - start : TimeSpan.Zero;
    public IReadOnlyList<ThermalSeries> Series { get; private set; } = [];

    public void Show(bool visible)
    {
        IsVisible = visible;
        if (!visible) Stop();
        Changed();
    }

    public async Task StartAsync()
    {
        if (!IsVisible || Busy || Collect is not { } collect || IntervalSeconds is not (1 or 2 or 5)) return;
        using var request = new CancellationTokenSource();
        _active = request;
        _started = null;
        _elapsed = TimeSpan.Zero;
        _latest = null;
        Series = [];
        Status = "In attesa di autorizzazione";
        _timer.Start();
        Changed();
        try
        {
            await collect(IntervalSeconds, new DispatchProgress(_timer.Dispatcher, result =>
            {
                if (ReferenceEquals(_active, request) && !request.IsCancellationRequested)
                    Publish(result);
            }), request.Token);
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (Running)
                Status = _latest is null ? (Status == "In attesa di autorizzazione" ? "Raccolta non avviata" : Status) :
                    _latest.State is CompletionState.Failed or CompletionState.TimedOut ? "Errore di raccolta" :
                    _latest.State == CompletionState.Rejected ? "Autorizzazione richiesta" :
                    _latest.Errors.Count > 0 ? "Raccolta terminata con errori" : "Monitoraggio terminato";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Status = "Errore di raccolta"; }
        finally
        {
            if (Running) _elapsed = RunningElapsed;
            _active = null;
            _timer.Stop();
            Changed();
        }
    }

    public void Stop()
    {
        if (!Running) return;
        _elapsed = RunningElapsed;
        Status = "Monitoraggio interrotto";
        _active!.Cancel();
        _timer.Stop();
        Changed();
    }

    public void Invalidate()
    {
        Stop();
        _latest = null;
        Series = [];
        Changed();
    }

    private void Publish(DiagnosticResult result)
    {
        _started ??= result.StartedAt;
        _latest = result;
        Status = result.Errors.Count > 0 ? "Errore di raccolta" : "Monitoraggio in corso";
        var cutoff = _clock.GetUtcNow().AddMinutes(-5);
        var readings = result.Sensors.Where(s => s.Type == "Temperature" && s.Unit == "°C")
            .GroupBy(s => s.Id).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        Series = result.Statistics.Where(s => s.Type == "Temperature" && s.Unit == "°C")
            .Take(128).Select(s => new ThermalSeries(s, readings.GetValueOrDefault(s.SensorId),
                s.Points.Where(p => p.Timestamp >= cutoff).TakeLast(300).ToArray())).ToArray();
        Changed();
    }

    public bool IsCurrent(SensorReading? reading) => Running &&
        _latest?.State is not (CompletionState.Failed or CompletionState.TimedOut or CompletionState.Rejected or CompletionState.Cancelled) &&
        reading is { Availability: MeasurementAvailability.Available, Value: not null } &&
        _clock.GetUtcNow() - reading.Timestamp <= TimeSpan.FromSeconds(IntervalSeconds * 2);

    public IReadOnlyList<ThermalSeries> For(ComponentPresentation component, IEnumerable<ComponentPresentation> components)
    {
        if (_latest is null || components.Count(c => c.Id == component.Id) != 1) return [];
        var hardware = _latest.Hardware.ToLookup(n => n.Id);
        return Series.Where(s =>
        {
            var id = s.Statistics.HardwareId;
            for (int depth = 0; depth < 8 && hardware[id].Count() == 1; depth++)
            {
                var node = hardware[id].Single();
                if (node.Id == component.Id) return node.Category == component.Category;
                if (node.ParentId is not { } parent) break;
                id = parent;
            }
            return false;
        }).ToArray();
    }

    public string Availability(ThermalSeries series) => IsCurrent(series.Reading) ? "Attuale" :
        series.Reading?.Availability switch
        {
            MeasurementAvailability.Unsupported => "Sensore non supportato",
            MeasurementAvailability.AccessDenied => "Autorizzazione richiesta",
            MeasurementAvailability.Invalid => "Errore di raccolta",
            _ when series.LastSuccessful is not null => "Lettura precedente",
            _ => "Sensore non disponibile"
        };

    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    private sealed class DispatchProgress(Dispatcher dispatcher, Action<DiagnosticResult> publish) : IProgress<DiagnosticResult>
    {
        public void Report(DiagnosticResult result) => dispatcher.BeginInvoke(() => publish(result), DispatcherPriority.Normal);
    }
}

public sealed record ThermalSeries(SensorStatistics Statistics, SensorReading? Reading, IReadOnlyList<SensorPoint> Points)
{
    public SensorPoint? LastSuccessful => Points.LastOrDefault(p => p.Value is not null);
    public string Range
    {
        get
        {
            var values = Points.Select(p => p.Value).OfType<double>().ToArray();
            return values.Length == 0 ? "Min N/D · Max N/D · Media N/D" :
                $"Min {Format(values.Min())} · Max {Format(values.Max())} · Media {Format(values.Average())}";
        }
    }
    public static string Format(double? value) => value is double celsius ? $"{celsius:0.#} °C" : "N/D";
}
