using System.Runtime.InteropServices;
using System.Text;

namespace TechForge.Diagnostics;

/// <summary>Fixed NVML query allowlist. No device setter, process/UUID/serial query or general export API.</summary>
public sealed class NvmlTelemetryFactory : INvidiaTelemetryFactory
{
    public INvidiaTelemetrySession Open() => new NvmlNativeSession(TrustedNvmlLibrary.Open());
}

internal sealed class NvmlNativeSession : INvidiaTelemetrySession
{
    private readonly INvmlLibrary _library;
    private readonly Shutdown _shutdown;
    private readonly Count _count;
    private readonly HandleByIndex _handle;
    private bool _initialized, _disposed;
    public NvmlNativeSession(INvmlLibrary library)
    {
        _library = library;
        try
        {
            var init = Required<Init>("nvmlInit_v2");
            _shutdown = Required<Shutdown>("nvmlShutdown");
            _count = Required<Count>("nvmlDeviceGetCount_v2");
            _handle = Required<HandleByIndex>("nvmlDeviceGetHandleByIndex_v2");
            int status = init();
            if (status != 0) throw new SensorBackendUnavailableException("Inizializzazione NVML non riuscita: " + StatusReason(status));
            _initialized = true;
        }
        catch { library.Dispose(); throw; }
    }
    private T Required<T>(string name) where T : Delegate => Optional<T>(name) ?? throw new SensorBackendUnavailableException("DLL NVML incompatibile: API di base assente.");
    private T? Optional<T>(string name) where T : Delegate => _library.Export<T>(name);
    public IReadOnlyList<NvidiaDeviceSample> Read(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        int countStatus = _count(out uint count);
        if (countStatus != 0) throw new SensorBackendUnavailableException("Enumerazione NVML non disponibile: " + StatusReason(countStatus));
        var result = new List<NvidiaDeviceSample>();
        for (uint index = 0; index < Math.Min(count, 4); index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int handleStatus = _handle(index, out var device);
            if (handleStatus != 0 || device == IntPtr.Zero)
            {
                result.Add(new((int)index, "GPU NVIDIA #" + index, [new("device.unavailable", "Indicator", "Accesso GPU", null, null,
                    Availability(handleStatus == 0 ? 15 : handleStatus), StatusReason(handleStatus == 0 ? 15 : handleStatus))]));
                continue;
            }
            var metrics = new List<VendorSensorValue>();
            var name = new StringBuilder(128); var getName = Optional<Name>("nvmlDeviceGetName");
            string label = getName is not null && getName(device, name, 128) == 0 ? ToolExecutionContext.Text(name.ToString()) : "GPU NVIDIA #" + index;
            var temp = Optional<TemperatureV>("nvmlDeviceGetTemperatureV");
            if (temp is not null)
            {
                var info = new TemperatureInfo { Version = 12 | (1u << 24), SensorType = 0 };
                int status = temp(device, ref info); Add("temperature", "Temperature", "Temperatura GPU", "°C", status, info.Temperature);
            }
            else
            {
                // Published older ABI, selected only if the newer symbol is absent. No retry on failure.
                var legacy = Optional<UIntQueryWithArgument>("nvmlDeviceGetTemperature"); uint value = 0;
                int status = legacy is null ? 3 : legacy(device, 0, out value);
                Add("temperature", "Temperature", "Temperatura GPU (API compatibile)", "°C", status, value);
            }
            var utilization = Optional<UtilizationQuery>("nvmlDeviceGetUtilizationRates");
            var util = new Utilization(); int utilStatus = utilization is null ? 3 : utilization(device, out util);
            Add("load", "Load", "Utilizzo GPU", "%", utilStatus, util.Gpu);
            Add("memory.activity", "Load", "Attività controller memoria GPU", "%", utilStatus, util.Memory);
            Clock("clock.graphics", "Clock grafico GPU", 0); Clock("clock.memory", "Clock memoria GPU", 2);
            Unsigned("power", "Power", "Potenza GPU riportata", "W", "nvmlDeviceGetPowerUsage", .001);
            var memory = Optional<MemoryQuery>("nvmlDeviceGetMemoryInfo"); var memoryInfo = new Memory();
            int memoryStatus = memory is null ? 3 : memory(device, out memoryInfo);
            // WDDM may deny/omit memory accounting; never reinterpret an API failure as zero.
            Add("memory.total", "Data", "Framebuffer totale riportato", "GiB", memoryStatus, memoryInfo.Total / 1073741824d, ValueOrigin.Reported);
            Add("memory.used", "Data", "Framebuffer utilizzato riportato", "GiB", memoryStatus, memoryInfo.Used / 1073741824d, ValueOrigin.Reported);
            Add("memory.free", "Data", "Framebuffer libero riportato", "GiB", memoryStatus, memoryInfo.Free / 1073741824d, ValueOrigin.Reported);
            Unsigned("pcie.generation", "PcieGeneration", "Generazione PCIe corrente", null, "nvmlDeviceGetCurrPcieLinkGeneration", 1, ValueOrigin.Reported);
            Unsigned("pcie.width", "PcieWidth", "Larghezza PCIe corrente", "lanes", "nvmlDeviceGetCurrPcieLinkWidth", 1, ValueOrigin.Reported);
            var fan = Optional<FanQuery>("nvmlDeviceGetFanSpeedRPM"); var fanInfo = new FanInfo { Version = 12 | (1u << 24), Fan = 0 };
            int fanStatus = fan is null ? 3 : fan(device, ref fanInfo);
            Add("fan.0", "Fan", "Ventola GPU 0 · RPM desiderati", "RPM", fanStatus, fanInfo.Speed, ValueOrigin.Reported);
            var events = Optional<ULongQuery>("nvmlDeviceGetCurrentClocksEventReasons") ?? Optional<ULongQuery>("nvmlDeviceGetCurrentClocksThrottleReasons");
            var supported = Optional<ULongQuery>("nvmlDeviceGetSupportedClocksEventReasons") ?? Optional<ULongQuery>("nvmlDeviceGetSupportedClocksThrottleReasons");
            ulong eventMask = 0, supportedMask = 0;
            int eventStatus = events is null ? 3 : events(device, out eventMask);
            int supportedStatus = supported is null ? 3 : supported(device, out supportedMask);
            Flag("event.sw.thermal", "Limitazione termica software riportata", 0x20);
            Flag("event.hw.thermal", "Limitazione termica hardware riportata", 0x40);
            Flag("event.sw.power", "Limite di potenza software riportato", 0x4);
            Flag("event.hw.power", "Power brake hardware riportato", 0x80);
            metrics.Add(new("hotspot", "Temperature", "Hotspot GPU", "°C", null, MeasurementAvailability.Unsupported, "Nessuna query hotspot validata; non dedotto dalla temperatura GPU."));
            metrics.Add(new("voltage", "Voltage", "Tensione GPU", "V", null, MeasurementAvailability.Unsupported, "Query tensione non implementata in questo adapter."));
            result.Add(new((int)index, label, metrics));

            void Add(string key, string type, string title, string? unit, int status, double value, ValueOrigin origin = ValueOrigin.Measured)
            {
                cancellationToken.ThrowIfCancellationRequested();
                metrics.Add(new(key, type, title, unit, status == 0 ? value : null,
                    Availability(status), status == 0 ? null : StatusReason(status), origin));
            }
            void Clock(string key, string title, uint domain)
            {
                var query = Optional<UIntQueryWithArgument>("nvmlDeviceGetClockInfo"); uint value = 0;
                int status = query is null ? 3 : query(device, domain, out value); Add(key, "Clock", title, "MHz", status, value, ValueOrigin.Reported);
            }
            void Unsigned(string key, string type, string title, string? unit, string symbol, double scale, ValueOrigin origin = ValueOrigin.Measured)
            {
                var query = Optional<UIntQuery>(symbol); uint value = 0; int status = query is null ? 3 : query(device, out value);
                Add(key, type, title, unit, status, value * scale, origin);
            }
            void Flag(string key, string title, ulong bit)
            {
                int status = eventStatus != 0 ? eventStatus : supportedStatus != 0 ? supportedStatus : (supportedMask & bit) == 0 ? 3 : 0;
                Add(key, "Indicator", title, "0/1", status, (eventMask & bit) == 0 ? 0 : 1, ValueOrigin.Reported);
            }
        }
        return result;
    }
    public static MeasurementAvailability Availability(int status) => status switch { 0 => MeasurementAvailability.Available, 3 or 13 => MeasurementAvailability.Unsupported, 4 => MeasurementAvailability.AccessDenied, _ => MeasurementAvailability.Missing };
    public static string StatusReason(int status) => status switch
    {
        3 => "Query o campo non supportato dall'API/driver/GPU.", 4 => "Permesso negato dal driver; nessuna elevazione automatica.",
        9 => "Driver NVIDIA non attivo.", 13 => "Funzione non presente nella DLL NVML installata.", 15 => "GPU non raggiungibile; lettura non valida.",
        _ => "Errore NVML " + status + "; valore non disponibile."
    };
    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        try { if (_initialized) { _initialized = false; if (_shutdown() != 0) throw new InvalidOperationException("NVML shutdown failed."); } }
        finally { _library.Dispose(); }
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Init();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Shutdown();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Count(out uint count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int HandleByIndex(uint index, out IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] private delegate int Name(IntPtr device, StringBuilder name, uint length);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int UIntQuery(IntPtr device, out uint value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int UIntQueryWithArgument(IntPtr device, uint argument, out uint value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ULongQuery(IntPtr device, out ulong value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int UtilizationQuery(IntPtr device, out Utilization value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int MemoryQuery(IntPtr device, out Memory value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int TemperatureV(IntPtr device, ref TemperatureInfo value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int FanQuery(IntPtr device, ref FanInfo value);
    [StructLayout(LayoutKind.Sequential)] internal struct TemperatureInfo { public uint Version, SensorType; public int Temperature; }
    [StructLayout(LayoutKind.Sequential)] internal struct FanInfo { public uint Version, Fan, Speed; }
    [StructLayout(LayoutKind.Sequential)] internal struct Utilization { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] internal struct Memory { public ulong Total, Free, Used; }
}
