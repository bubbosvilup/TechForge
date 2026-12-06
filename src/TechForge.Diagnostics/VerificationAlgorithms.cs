using System.Numerics;
using System.Security.Cryptography;
using TechForge.Core;

namespace TechForge.Diagnostics;

public static class VerificationAlgorithms
{
    public static int MemoryOperations(string set) => set == "Extended" ? 146 : 18;
    public static VerificationSnapshot Memory(Guid id, MemoryVerificationPlan plan, IVerificationMemory memory,
        Action<VerificationSnapshot> progress, CancellationToken token)
    {
        var snapshot = new VerificationSnapshot(id, "Running", plan.Backend, plan.Bytes, memory.Bytes, 0, 0, 0, 0, null,
            memory.NonPaged, "Starting", "Pending");
        const int windowWords = 65536; // 512 KiB windows support allocations larger than Span's 2 GiB limit.
        long words = memory.Bytes / sizeof(ulong);
        var lastPublish = DateTimeOffset.MinValue;
        void Publish(bool force = false)
        {
            if (force || DateTimeOffset.UtcNow - lastPublish >= TimeSpan.FromSeconds(1))
            { progress(snapshot); lastPublish = DateTimeOffset.UtcNow; }
        }
        try
        {
            for (int pass = 0; pass < plan.Passes; pass++)
            for (int operation = 0; operation < MemoryOperations(plan.PatternSet); operation++)
            {
                snapshot = snapshot with { Phase = MemoryPhase(operation), CompletedPasses = pass };
                bool march = operation is >= 13 and <= 17;
                bool reverse = march ? operation is 15 or 16 : (operation & 1) != 0;
                // Fill and compare in separate complete sweeps: values are retained across the approved region.
                for (long offset = 0; !march && offset < words; offset += windowWords)
                {
                    token.ThrowIfCancellationRequested();
                    var block = memory.Window(offset, (int)Math.Min(windowWords, words - offset));
                    for (int i = 0; i < block.Length; i++) block[i] = Expected(operation, offset + i, pass);
                    Publish();
                }
                for (long walked = 0; walked < words; walked += windowWords)
                {
                    token.ThrowIfCancellationRequested();
                    int count = (int)Math.Min(windowWords, words - walked);
                    long offset = reverse ? words - walked - count : walked;
                    var block = memory.Window(offset, count);
                    long compared = snapshot.ComparedBytes;
                    for (int step = 0; step < block.Length; step++)
                    {
                        int i = reverse ? block.Length - step - 1 : step;
                        ulong actual = Volatile.Read(ref block[i]);
                        compared += sizeof(ulong);
                        if (actual != Expected(operation, offset + i, pass))
                        {
                            snapshot = snapshot with { ComparedBytes = compared, Mismatches = 1, FirstMismatchByteOffset = (offset + i) * sizeof(ulong), State = "Completed", Phase = "MismatchObserved" };
                            Publish(true); return snapshot;
                        }
                        if (march && operation != 17) Volatile.Write(ref block[i], ~actual);
                    }
                    snapshot = snapshot with { ComparedBytes = compared };
                    Publish();
                }
                snapshot = snapshot with { CompletedOperations = snapshot.CompletedOperations + 1,
                    CompletedPasses = operation == MemoryOperations(plan.PatternSet) - 1 ? pass + 1 : pass };
                Publish(true);
            }
            if (plan.RetentionSeconds > 0)
            {
                snapshot = snapshot with { Phase = "Retention" }; Publish(true);
                for (int second = 0; second < plan.RetentionSeconds; second++)
                { if (token.WaitHandle.WaitOne(1000)) token.ThrowIfCancellationRequested(); Publish(true); }
                int lastOperation = MemoryOperations(plan.PatternSet) - 1;
                for (long offset = 0; offset < words; offset += windowWords)
                {
                    token.ThrowIfCancellationRequested();
                    var block = memory.Window(offset, (int)Math.Min(windowWords, words - offset));
                    long compared = snapshot.ComparedBytes;
                    for (int i = 0; i < block.Length; i++)
                    {
                        compared += sizeof(ulong);
                        if (Volatile.Read(ref block[i]) != Expected(lastOperation, offset + i, plan.Passes - 1))
                            return snapshot with { ComparedBytes = compared, Mismatches = 1, FirstMismatchByteOffset = (offset + i) * 8,
                                State = "Completed", Phase = "RetentionMismatchObserved" };
                    }
                    snapshot = snapshot with { ComparedBytes = compared }; Publish();
                }
                snapshot = snapshot with { CompletedOperations = snapshot.CompletedOperations + 1 };
            }
            return snapshot with { State = "Completed", Phase = "PlannedPatternsCompleted" };
        }
        catch (OperationCanceledException) { return snapshot with { State = "Cancelled", Phase = "Interrupted" }; }
    }

    public static ulong Expected(int operation, long index, int pass) => operation switch
    {
        0 => 0, 1 => ulong.MaxValue, 2 => 0xAAAAAAAAAAAAAAAA, 3 => 0x5555555555555555,
        4 => 0x3333333333333333, 5 => 0xCCCCCCCCCCCCCCCC, 6 => 0x0F0F0F0F0F0F0F0F, 7 => 0xF0F0F0F0F0F0F0F0,
        8 => unchecked((ulong)index), 9 => ~unchecked((ulong)index),
        10 => Mix(unchecked((ulong)index ^ ((ulong)pass + 1) * 0x9E3779B97F4A7C15)),
        11 => ~Mix(unchecked((ulong)index ^ ((ulong)pass + 1) * 0x9E3779B97F4A7C15)),
        12 or 13 or 15 or 17 => 0, 14 or 16 => ulong.MaxValue,
        >= 18 and < 82 => 1UL << (operation - 18),
        _ => ~(1UL << (operation - 82))
    };
    private static ulong Mix(ulong value)
    { value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9; value = (value ^ (value >> 27)) * 0x94D049BB133111EB; return value ^ (value >> 31); }
    private static string MemoryPhase(int operation) => operation switch
    { < 8 => "SolidAndCheckerboard", < 10 => "AddressPattern", < 12 => "DeterministicRandomAndInverse", < 18 => "MarchAscendingAndDescending", < 82 => "WalkingOne", _ => "WalkingZero" };

    public static bool CpuKnownVectors()
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData("abc"u8, digest);
        if (!digest.SequenceEqual(Convert.FromHexString("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD"))) return false;
        ulong integer = 0;
        for (ulong i = 1; i <= 10000; i++) integer += i;
        if (integer != 50005000) return false;
        double sum = 0;
        for (int row = 0; row < 16; row++) for (int col = 0; col < 16; col++)
        {
            double product = 0;
            for (int k = 0; k < 16; k++) product += (row + k) * (k == col ? 1d : 0d);
            if (product != row + col) return false;
            sum += product;
        }
        if (sum != 3840) return false;
        var vector = new Vector<double>(1.25) * new Vector<double>(4) + new Vector<double>(3);
        for (int lane = 0; lane < Vector<double>.Count; lane++) if (vector[lane] != 8) return false;
        return true;
    }
}
