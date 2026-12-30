using ImageResize.Core.Utilities;
using NUnit.Framework;
using Shouldly;

namespace ImageResize.Core.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class AsyncKeyedLockerTests
{
    [Test]
    public async Task SameKey_Serializes32ConcurrentWaitersWithZeroOverlapAndZeroLeak()
    {
        var locker = new AsyncKeyedLocker();
        var active = 0;
        var maxObservedOverlap = 0;
        var completed = 0;

        var tasks = Enumerable.Range(0, 32).Select(async _ =>
        {
            await using var handle = await locker.LockAsync("shared-key");
            var now = Interlocked.Increment(ref active);
            if (now > maxObservedOverlap)
                Interlocked.Exchange(ref maxObservedOverlap, now);

            await Task.Delay(5);
            Interlocked.Decrement(ref active);
            Interlocked.Increment(ref completed);
        });

        await Task.WhenAll(tasks);

        completed.ShouldBe(32);
        maxObservedOverlap.ShouldBe(1);
        locker.ActiveKeyCount.ShouldBe(0);
    }

    [Test]
    public async Task CancelledWaiter_CleansUpRefCountAndDoesNotLeakOrDeadlock()
    {
        var locker = new AsyncKeyedLocker();
        using var first = await locker.LockAsync("cancel-key");

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(40));
        await Should.ThrowAsync<OperationCanceledException>(async () =>
            await locker.LockAsync("cancel-key", cts.Token));

        first.Dispose();
        locker.ActiveKeyCount.ShouldBe(0);

        // Key remains usable after a cancelled waiter.
        await using (await locker.LockAsync("cancel-key"))
        {
            locker.ActiveKeyCount.ShouldBe(1);
        }

        locker.ActiveKeyCount.ShouldBe(0);
    }
}
