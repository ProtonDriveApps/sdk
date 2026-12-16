using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Proton.Drive.Sdk.CExports;

internal static class InteropManagedThreadPool
{
    public static bool LimitThreadPool(int maxThreads)
    {
        if (maxThreads < 1)
        {
            return false;
        }

        ThreadPool.GetMinThreads(out var minWorkerThreads, out var minCompletionPortThreads);

        // SetMaxThreads rejects a maximum below the minimum, so lower the minimum first, and only as far as the cap.
        if (!ThreadPool.SetMinThreads(Math.Min(minWorkerThreads, maxThreads), Math.Min(minCompletionPortThreads, maxThreads)))
        {
            return false;
        }

        if (!ThreadPool.SetMaxThreads(maxThreads, maxThreads))
        {
            ThreadPool.SetMinThreads(minWorkerThreads, minCompletionPortThreads);
            return false;
        }

        return true;
    }

    [UnmanagedCallersOnly(EntryPoint = "limit_managed_thread_pool", CallConvs = [typeof(CallConvCdecl)])]
    private static byte HandleLimit(int maxThreads) => LimitThreadPool(maxThreads) ? (byte)1 : (byte)0;
}
