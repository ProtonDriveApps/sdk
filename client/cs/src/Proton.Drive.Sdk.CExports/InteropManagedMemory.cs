using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Proton.Drive.Sdk.CExports;

internal static class InteropManagedMemory
{
    private static readonly Lock CollectionLock = new();
    private static long _completedCollectionCount;

    public static long CompletedCollectionCount => Interlocked.Read(ref _completedCollectionCount);

    public static void CollectOrJoinRunningCollection()
    {
        var completedCountOnArrival = CompletedCollectionCount;

        lock (CollectionLock)
        {
            if (CompletedCollectionCount == completedCountOnArrival)
            {
                Collect();
                Interlocked.Increment(ref _completedCollectionCount);
            }
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "collect_managed_memory", CallConvs = [typeof(CallConvCdecl)])]
    private static void HandleCollect() => CollectOrJoinRunningCollection();

#pragma warning disable S1215 // Collecting on request is the purpose: the host knows when its memory limit needs headroom.
    private static void Collect()
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);

        // Native memory owned by managed objects, such as crypto keys, is released only by their finalizers.
        GC.WaitForPendingFinalizers();
    }
#pragma warning restore S1215
}
