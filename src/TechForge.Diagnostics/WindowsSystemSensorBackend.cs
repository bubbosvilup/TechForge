using System.Runtime.InteropServices;

namespace TechForge.Diagnostics;

public sealed record CpuTimes(ulong Idle, ulong Kernel, ulong User);
public sealed record WindowsSystemSample(CpuTimes? CpuTimes, ulong? PhysicalTotal, ulong? PhysicalAvailable,
    IReadOnlyList<uint?> LogicalProcessorMhz, IReadOnlyList<string> Limitations);
public interface IWindowsSystemSensorApi { WindowsSystemSample Read(); }

public sealed class WindowsSystemSensorBackend(IWindowsSystemSensorApi api) : IHardwareSensorBackend
{
    private readonly IWindowsSystemSensorApi _api = api;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _cpu = Guid.NewGuid().ToString(), _memory = Guid.NewGuid().ToString();
    private readonly Dictionary<string, string> _ids = [];
    public string Source => "Windows documented system sensors/D02";
    public async Task<IHardwareSensorSession> OpenAsync(CancellationToken cancellationToken)
    {
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false)) throw new InvalidOperationException("Windows sensors are busy.");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var baseline = await Task.Run(_api.Read, cancellationToken).ConfigureAwait(false);
            return new Session(this, baseline.CpuTimes);
        }
        catch { _gate.Release(); throw; }
    }
    public static double? Utilization(CpuTimes? previous, CpuTimes? current)
    {
        if (previous is null || current is null || current.Idle < previous.Idle || current.Kernel < previous.Kernel || current.User < previous.User) return null;
        double idle = current.Idle - previous.Idle;
        double total = (double)(current.Kernel - previous.Kernel) + (current.User - previous.User);
        return total > 0 && idle <= total ? (total - idle) / total * 100 : null;
    }
    private string Id(string key)
    {
        if (!_ids.TryGetValue(key, out var value)) _ids.Add(key, value = Guid.NewGuid().ToString());
        return value;
    }
    private sealed class Session(WindowsSystemSensorBackend owner, CpuTimes? baseline) : IHardwareSensorSession
    {
        private readonly SemaphoreSlim _reads = new(1, 1);
        private CpuTimes? _previous = baseline;
        private bool _first = true, _disposed;
        public async Task<SensorSnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            await _reads.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                // A snapshot needs an actual counter delta, not a fabricated instantaneous CPU percentage.
                if (_first) { _first = false; await Task.Delay(150, cancellationToken).ConfigureAwait(false); }
                var sample = await Task.Run(owner._api.Read, cancellationToken).ConfigureAwait(false);
                var now = DateTimeOffset.UtcNow;
                var readings = new List<SensorReading>();
                double? load = Utilization(_previous, sample.CpuTimes); _previous = sample.CpuTimes;
                Add(owner._cpu, "cpu.load", "Cpu", "Load", "Utilizzo CPU (gruppo processori Windows)", "%", load, ValueOrigin.Derived,
                    "Richiede due contatori validi; su sistemi oltre 64 CPU copre il gruppo del thread chiamante.");
                for (int i = 0; i < Math.Min(32, sample.LogicalProcessorMhz.Count); i++)
                {
                    var mhz = sample.LogicalProcessorMhz[i];
                    Add(owner._cpu, "cpu.clock." + i, "Cpu", "Clock", $"Processore logico {i} · frequenza riportata", "MHz", mhz is > 0 ? mhz : null,
                        ValueOrigin.Reported, "Windows non ha fornito una frequenza valida; non è una misura del clock effettivo.");
                }
                if (sample.LogicalProcessorMhz.Count == 0)
                    Add(owner._cpu, "cpu.clock.unavailable", "Cpu", "Clock", "Frequenza CPU riportata", "MHz", null, ValueOrigin.Reported, "ProcessorInformation non disponibile.");
                bool memoryValid = sample.PhysicalTotal is > 0 && sample.PhysicalAvailable is ulong available && available <= sample.PhysicalTotal;
                double? total = memoryValid ? sample.PhysicalTotal / 1073741824d : null;
                double? free = memoryValid ? sample.PhysicalAvailable / 1073741824d : null;
                Add(owner._memory, "memory.total", "Memory", "Data", "Memoria fisica visibile", "GiB", total, ValueOrigin.Reported, "GlobalMemoryStatusEx non disponibile o incoerente.");
                Add(owner._memory, "memory.free", "Memory", "Data", "Memoria fisica disponibile", "GiB", free, ValueOrigin.Reported, "GlobalMemoryStatusEx non disponibile o incoerente.");
                Add(owner._memory, "memory.used", "Memory", "Data", "Memoria fisica utilizzata", "GiB", total - free, ValueOrigin.Derived, "Capacità fisiche non disponibili.");
                Add(owner._memory, "memory.load", "Memory", "Load", "Utilizzo memoria fisica", "%", memoryValid ? (total - free) / total * 100 : null, ValueOrigin.Derived, "Capacità fisiche non disponibili.");
                var limitations = sample.Limitations.Take(8).ToList();
                limitations.Add("Frequenze CPU riportate dal sistema operativo; nessuna temperatura, potenza o tensione CPU viene dedotta.");
                if (sample.LogicalProcessorMhz.Count > 32) limitations.Add("Frequenze limitate ai primi 32 processori logici.");
                return new([new(owner._cpu, null, "Cpu", "Processore · Windows"), new(owner._memory, null, "Memory", "Memoria fisica · Windows")], readings, limitations);

                void Add(string hardware, string key, string category, string type, string label, string unit, double? value, ValueOrigin origin, string missing)
                {
                    readings.Add(ToolExecutionContext.Normalize(new(owner.Id(key), hardware, category, type, label, unit, value,
                        value is null ? MeasurementAvailability.Missing : MeasurementAvailability.Available, now, owner.Source,
                        origin, origin == ValueOrigin.Derived ? EvidenceQuality.Derived : EvidenceQuality.ProviderReported,
                        value is null ? missing : null)));
                }
            }
            finally { _reads.Release(); }
        }
        public async ValueTask DisposeAsync()
        {
            await _reads.WaitAsync().ConfigureAwait(false);
            try { if (_disposed) return; _disposed = true; owner._gate.Release(); }
            finally { _reads.Release(); }
        }
    }
}

// Fixed read-only calls only. No power-policy setter, privilege acquisition or device handle.
public sealed class WindowsSystemSensorApi : IWindowsSystemSensorApi
{
    public WindowsSystemSample Read()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var limits = new List<string>();
        CpuTimes? times = GetSystemTimes(out var idle, out var kernel, out var user) ? new(idle, kernel, user) : null;
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        bool memoryOk = GlobalMemoryStatusEx(ref memory);
        uint count = GetActiveProcessorCount(0xffff);
        uint?[] clocks = [];
        if (count is > 0 and <= 256)
        {
            var power = new ProcessorPowerInformation[count];
            uint result = CallNtPowerInformation(11, IntPtr.Zero, 0, power, (uint)(Marshal.SizeOf<ProcessorPowerInformation>() * power.Length));
            if (result == 0) clocks = power.Select(p => p.CurrentMhz > 0 ? (uint?)p.CurrentMhz : null).ToArray();
            else limits.Add("Windows ProcessorInformation non disponibile; nessun tentativo di elevazione.");
        }
        if (count > 64) limits.Add("Utilizzo CPU riferito al gruppo processori del thread; frequenze riportate, massimo 32 voci esposte.");
        if (!memoryOk) limits.Add("GlobalMemoryStatusEx non disponibile.");
        return new(times, memoryOk ? memory.TotalPhysical : null, memoryOk ? memory.AvailablePhysical : null, clocks, limits);
    }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }
    [StructLayout(LayoutKind.Sequential)] private struct ProcessorPowerInformation
    { public uint Number, MaxMhz, CurrentMhz, MhzLimit, MaxIdleState, CurrentIdleState; }
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern uint GetActiveProcessorCount(ushort group);
    [DllImport("powrprof.dll", ExactSpelling = true)] private static extern uint CallNtPowerInformation(uint level, IntPtr input, uint inputSize,
        [Out] ProcessorPowerInformation[] output, uint outputSize);
}
