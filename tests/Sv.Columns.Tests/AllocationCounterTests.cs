using System.Diagnostics;
using System.Runtime;
using System.Runtime.CompilerServices;
using Xunit;

namespace Sv.AllocationCounter;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AllocationCounterCollection
{
    public const string Name = "Allocation counter";
}

[Collection(AllocationCounterCollection.Name)]
public sealed class AllocationCounterTests
{
    [Fact]
    public void Collections_on_another_thread_do_not_move_this_threads_counter()
    {
        var stop = false;
        var collector = new Thread(() =>
        {
            var kept = new List<byte[]>();
            while (!Volatile.Read(ref stop))
            {
                for (var i = 0; i < 50; i++)
                {
                    kept.Add(new byte[2000]);
                }

                if (kept.Count > 20000)
                {
                    kept.Clear();
                }

                GC.Collect(2, GCCollectionMode.Forced, blocking: false);
                Thread.Sleep(1);
            }
        });
        var moved = 0;
        var worst = 0L;
        Measure(1000);
        collector.Start();
        try
        {
            var end = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
            do
            {
                GC.KeepAlive(new byte[100]);
                var bytes = Measure(200000);
                moved += bytes == 0 ? 0 : 1;
                worst = Math.Max(worst, bytes);
            }
            while (Stopwatch.GetTimestamp() < end);
        }
        finally
        {
            Volatile.Write(ref stop, true);
            collector.Join();
        }

        Assert.True(moved == 0, moved + " windows without an allocation read up to " + worst + " bytes");
        Assert.Equal(GCLatencyMode.Batch, GCSettings.LatencyMode);
    }

    [Fact]
    public void One_small_object_still_shows()
    {
        Allocate();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Allocate();
        Assert.Equal(24, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Allocate() => GC.KeepAlive(new object());

    [MethodImpl(MethodImplOptions.NoInlining)]
    static long Measure(int steps)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var sum = 0L;
        for (var i = 0; i < steps; i++)
        {
            sum = (sum << 1) ^ i;
        }

        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        return sum == long.MinValue ? -1 : bytes;
    }
}
