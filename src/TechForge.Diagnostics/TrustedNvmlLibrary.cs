using System.Runtime.InteropServices;
using System.Text;

namespace TechForge.Diagnostics;

/// <summary>Only the installed System32 NVML is accepted. No PATH/current-directory DLL search.</summary>
internal interface INvmlLibrary : IDisposable { T? Export<T>(string name) where T : Delegate; }
internal sealed class TrustedNvmlLibrary(IntPtr module, FileStream pinnedFile) : INvmlLibrary
{
    private IntPtr _module = module;
    public static TrustedNvmlLibrary Open()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) throw new PlatformNotSupportedException();
        string path = Path.Combine(Environment.SystemDirectory, "nvml.dll");
        FileStream? file = null; IntPtr loaded = IntPtr.Zero;
        try
        {
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new SensorBackendUnavailableException("DLL NVML reindirizzata: accesso bloccato.");
            if (!VerifyAuthenticode(path)) throw new SensorBackendUnavailableException("Firma/fiducia Windows della DLL NVML non validata con i dati locali; accesso bloccato.");
            loaded = LoadLibraryExW(path, IntPtr.Zero, 0x100 | 0x800); // DLL directory (System32) and System32 dependencies only.
            if (loaded == IntPtr.Zero) throw new SensorBackendUnavailableException("DLL NVML non caricabile; nessun percorso alternativo tentato.");
            return new(loaded, file);
        }
        catch (FileNotFoundException) { file?.Dispose(); throw new SensorBackendUnavailableException("NVML non presente in System32. Nessuna installazione o ricerca in PATH; driver NVIDIA DCH richiesto."); }
        catch { if (loaded != IntPtr.Zero) NativeLibrary.Free(loaded); file?.Dispose(); throw; }
    }
    public T? Export<T>(string name) where T : Delegate => NativeLibrary.TryGetExport(_module, name, out var pointer) ? Marshal.GetDelegateForFunctionPointer<T>(pointer) : null;
    private static bool VerifyAuthenticode(string path)
    {
        var info = new TrustFile { Size = (uint)Marshal.SizeOf<TrustFile>(), Path = path };
        IntPtr pointer = Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>());
        Marshal.StructureToPtr(info, pointer, false);
        var data = new TrustData { Size = (uint)Marshal.SizeOf<TrustData>(), UiChoice = 2, UnionChoice = 1,
            File = pointer, StateAction = 1, ProviderFlags = 0x1000 | 0x80 }; // Cached revocation data for the chain; no network retrieval.
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        try
        {
            if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0 || data.StateData == IntPtr.Zero) return false;
            // Read the signer that Windows actually verified, not a separately parsed embedded certificate.
            var provider = WTHelperProvDataFromStateData(data.StateData);
            if (provider == IntPtr.Zero) return false;
            var signerPointer = WTHelperGetProvSignerFromChain(provider, 0, false, 0);
            if (signerPointer == IntPtr.Zero) return false;
            var signer = Marshal.PtrToStructure<ProviderSignerHeader>(signerPointer);
            if (signer.CertificateCount == 0 || signer.Certificates == IntPtr.Zero) return false;
            var cert = Marshal.PtrToStructure<ProviderCertificateHeader>(signer.Certificates);
            var name = new StringBuilder(256);
            return cert.Certificate != IntPtr.Zero && CertGetNameStringW(cert.Certificate, 4, 0, IntPtr.Zero, name, 256) > 1 && name.ToString() == "NVIDIA Corporation";
        }
        finally
        {
            data.StateAction = 2; WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            Marshal.DestroyStructure<TrustFile>(pointer); Marshal.FreeHGlobal(pointer);
        }
    }
    public void Dispose()
    {
        var module = Interlocked.Exchange(ref _module, IntPtr.Zero);
        try { if (module != IntPtr.Zero) NativeLibrary.Free(module); }
        finally { pinnedFile.Dispose(); }
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct TrustFile
    { public uint Size; [MarshalAs(UnmanagedType.LPWStr)] public string Path; public IntPtr Handle, KnownSubject; }
    [StructLayout(LayoutKind.Sequential)] private struct TrustData
    {
        public uint Size; public IntPtr PolicyCallback, SipClient; public uint UiChoice, RevocationChecks, UnionChoice;
        public IntPtr File; public uint StateAction; public IntPtr StateData, UrlReference; public uint ProviderFlags, UiContext; public IntPtr SignatureSettings;
    }
    [StructLayout(LayoutKind.Sequential)] private struct ProviderSignerHeader
    { public uint Size, TimeLow, TimeHigh, CertificateCount; public IntPtr Certificates; }
    [StructLayout(LayoutKind.Sequential)] private struct ProviderCertificateHeader
    { public uint Size; public IntPtr Certificate; }
    [DllImport("wintrust.dll", ExactSpelling = true)] private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
    [DllImport("wintrust.dll", ExactSpelling = true)] private static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport("wintrust.dll", ExactSpelling = true)] private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provider, uint signer, [MarshalAs(UnmanagedType.Bool)] bool counterSigner, uint counterIndex);
    [DllImport("crypt32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern uint CertGetNameStringW(IntPtr certificate, uint type, uint flags, IntPtr typeParameter, StringBuilder name, uint size);
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);
}
