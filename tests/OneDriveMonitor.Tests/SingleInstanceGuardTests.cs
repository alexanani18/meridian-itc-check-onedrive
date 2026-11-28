using System.Diagnostics;
using Meridian.OneDriveMonitor.App;

namespace Meridian.OneDriveMonitor.Tests;

public class SingleInstanceGuardTests
{
    private static string UniqueName() => @"Local\Meridian.Tests." + Guid.NewGuid().ToString("N");

    [Fact]
    public void Second_acquire_with_same_name_fails_until_first_is_released()
    {
        var name = UniqueName();

        Assert.True(SingleInstanceGuard.TryAcquire(name, out var first));
        Assert.False(SingleInstanceGuard.TryAcquire(name, out var second));
        Assert.Null(second);

        first!.Dispose();
        Assert.True(SingleInstanceGuard.TryAcquire(name, out var third));
        third!.Dispose();
    }

    [Fact]
    public void Different_names_do_not_block_each_other()
    {
        Assert.True(SingleInstanceGuard.TryAcquire(UniqueName(), out var a));
        Assert.True(SingleInstanceGuard.TryAcquire(UniqueName(), out var b));
        a!.Dispose();
        b!.Dispose();
    }

    [Fact]
    public void Default_name_is_per_user_and_session_local()
    {
        var name = SingleInstanceGuard.DefaultName();
        Assert.StartsWith(@"Local\Meridian.OneDriveMonitor.S-", name);
    }

    [Fact]
    public void Dispose_is_idempotent()
    {
        Assert.True(SingleInstanceGuard.TryAcquire(UniqueName(), out var guard));
        guard!.Dispose();
        Assert.Null(Record.Exception(guard.Dispose));
    }
}
