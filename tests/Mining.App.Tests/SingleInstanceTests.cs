using Mining.App.Services;

namespace Mining.App.Tests;

public class SingleInstanceTests
{
    private static string NewName() => $@"Local\Substrate.Test.{Guid.NewGuid():N}";

    [Fact]
    public void A_second_copy_is_refused_while_the_first_runs()
    {
        var name = NewName();
        using var first = SingleInstance.TryClaim(name);
        Assert.NotNull(first);
        Assert.Null(SingleInstance.TryClaim(name));
    }

    [Fact]
    public void A_copy_can_start_again_once_the_first_has_closed()
    {
        var name = NewName();
        SingleInstance.TryClaim(name)!.Dispose();
        using var again = SingleInstance.TryClaim(name);
        Assert.NotNull(again);
    }

    [Fact]
    public void Other_names_do_not_block_each_other()
    {
        using var a = SingleInstance.TryClaim(NewName());
        using var b = SingleInstance.TryClaim(NewName());
        Assert.NotNull(a);
        Assert.NotNull(b);
    }
}
