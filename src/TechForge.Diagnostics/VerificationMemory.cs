using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using TechForge.Core;

namespace TechForge.Diagnostics;

public interface IVerificationMemory : IDisposable
{
    long Bytes { get; }
    bool NonPaged { get; }
    Span<ulong> Window(long wordOffset, int words);
}
public sealed record MemoryAvailability(long TotalBytes, long AvailableBytes)
{
    public long ReserveBytes => Math.Max(512L * 1048576, TotalBytes / 10);
    public int RecommendedMiB => (int)Math.Clamp((AvailableBytes - ReserveBytes) / 1048576, 0, 1048576);
    public int RecommendedPhysicalMiB => (int)Math.Clamp((AvailableBytes - ReserveBytes) /
        (1048576L + 1048576L / Environment.SystemPageSize * IntPtr.Size), 0, 1048576);
}

/// <summary>Allocates only pages granted to this process. No physical-device mapping, kernel driver or security-policy changes.</summary>
public sealed unsafe class WindowsVerificationMemory : IVerificationMemory
{
    private nint address, pageFrames;
    private nuint pages;
    public long Bytes { get; private set; }
    public bool NonPaged { get; private set; }
    private WindowsVerificationMemory() { }

    public static MemoryAvailability Available()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status)) throw new Win32Exception(Marshal.GetLastWin32Error());
        return new(checked((long)status.TotalPhysical), checked((long)status.AvailablePhysical));
    }
    public static WindowsVerificationMemory Allocate(MemoryVerificationPlan plan)
    {
        _ = MemoryVerificationPlan.Read(plan.Json());
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) throw new PlatformNotSupportedException();
        var budget = Available();
        long metadata = plan.Backend == "PhysicalPages" ? checked(plan.Bytes / Environment.SystemPageSize * sizeof(nuint)) : 0;
        if (plan.Bytes + metadata > budget.AvailableBytes - budget.ReserveBytes)
            throw new InsufficientMemoryException("Insufficient available memory while retaining the operating-system reserve. No automatic budget reduction.");
        var memory = new WindowsVerificationMemory { Bytes = plan.Bytes, NonPaged = plan.Backend == "PhysicalPages" };
        try
        {
            if (memory.NonPaged)
            {
                nuint requested = checked((nuint)(plan.Bytes / Environment.SystemPageSize));
                memory.pageFrames = (nint)NativeMemory.AllocZeroed(requested, (nuint)sizeof(nuint));
                if (memory.pageFrames == 0) throw new OutOfMemoryException();
                using (var privilege = LockMemoryPrivilege.EnableAssignedPrivilege())
                {
                    var actual = requested;
                    if (!AllocateUserPhysicalPages(new(-1), ref actual, memory.pageFrames)) throw new Win32Exception(Marshal.GetLastWin32Error());
                    memory.pages = actual;
                }
                if (memory.pages != requested) throw new InsufficientMemoryException("Windows supplied fewer physical pages than the approved plan. Partial allocation rejected.");
                memory.address = VirtualAlloc(0, checked((nuint)plan.Bytes), 0x2000 | 0x00400000, 0x04); // RESERVE | PHYSICAL
                if (memory.address == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (!MapUserPhysicalPages(memory.address, memory.pages, memory.pageFrames)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            else
            {
                memory.address = VirtualAlloc(0, checked((nuint)plan.Bytes), 0x1000 | 0x2000, 0x04); // COMMIT | RESERVE
                if (memory.address == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            return memory;
        }
        catch { memory.Dispose(); throw; }
    }

    public Span<ulong> Window(long wordOffset, int words)
    {
        if (address == 0 || wordOffset < 0 || words < 0 || wordOffset > Bytes / sizeof(ulong) - words)
            throw new ArgumentOutOfRangeException(nameof(wordOffset));
        return new((ulong*)address + wordOffset, words);
    }
    public void Dispose()
    {
        bool released = true;
        if (pages != 0)
        {
            var count = pages;
            released = FreeUserPhysicalPages(new(-1), ref count, pageFrames) && count == pages;
            pages = 0;
        }
        if (address != 0) { released &= VirtualFree(address, 0, 0x8000); address = 0; }
        if (pageFrames != 0) { NativeMemory.Free((void*)pageFrames); pageFrames = 0; }
        // The isolated worker exits on this failure; parent awaits process exit before releasing execution ownership.
        if (!released) throw new InvalidOperationException("Owned native memory release was not confirmed; worker exit required.");
    }

    [StructLayout(LayoutKind.Sequential)] private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint VirtualAlloc(nint address, nuint bytes, uint type, uint protection);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool VirtualFree(nint address, nuint bytes, uint type);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AllocateUserPhysicalPages(nint process, ref nuint pages, nint frames);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool FreeUserPhysicalPages(nint process, ref nuint pages, nint frames);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool MapUserPhysicalPages(nint address, nuint pages, nint frames);
}

internal sealed class LockMemoryPrivilege : IDisposable
{
    private readonly SafeAccessTokenHandle token;
    private TokenPrivileges previous;
    private LockMemoryPrivilege(SafeAccessTokenHandle token, TokenPrivileges previous) { this.token = token; this.previous = previous; }
    internal static LockMemoryPrivilege EnableAssignedPrivilege()
    {
        if (!OpenProcessToken(new(-1), 0x20 | 0x08, out var token)) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            if (!LookupPrivilegeValue(null, "SeLockMemoryPrivilege", out var luid)) throw new Win32Exception(Marshal.GetLastWin32Error());
            var requested = new TokenPrivileges { Count = 1, Luid = luid, Attributes = 2 };
            Marshal.SetLastPInvokeError(0);
            bool adjusted = AdjustTokenPrivileges(token, false, ref requested, (uint)Marshal.SizeOf<TokenPrivileges>(), out var old, out _);
            int error = Marshal.GetLastWin32Error();
            if (!adjusted || error != 0) throw new Win32Exception(error);
            return new(token, old);
        }
        catch { token.Dispose(); throw; }
    }
    public void Dispose()
    {
        try
        {
            Marshal.SetLastPInvokeError(0);
            bool restored = AdjustTokenPrivileges(token, false, ref previous, 0, 0, 0);
            int error = Marshal.GetLastWin32Error();
            if (!restored || error != 0) throw new Win32Exception(error);
        }
        finally { token.Dispose(); }
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Luid { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] internal struct TokenPrivileges { public uint Count; public Luid Luid; public uint Attributes; }
    [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool OpenProcessToken(nint process, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool LookupPrivilegeValue(string? system, string name, out Luid luid);
    [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token, [MarshalAs(UnmanagedType.Bool)] bool disable, ref TokenPrivileges state, uint length, out TokenPrivileges previous, out uint required);
    [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token, [MarshalAs(UnmanagedType.Bool)] bool disable, ref TokenPrivileges state, uint length, nint previous, nint required);
}
