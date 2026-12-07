using Mining.App.ViewModels;
using Mining.Core.Config;
using Mining.Core.Ores;
using Mining.Core.Pipeline;

namespace Mining.App.Tests;

public class MoveOverlayTests
{
    private static MainViewModel Vm() => new(() => new Settings(), _ => { }, OreCatalog.Default);

    [Fact]
    public void Move_overlay_starts_edit_mode_when_the_game_is_running()
    {
        var vm = Vm();
        var calls = 0;
        vm.MoveOverlay = () => calls++;
        vm.Latest = Make.State(EngineStatus.Active);

        vm.MoveOverlayCommand.Execute(null);

        Assert.Equal(1, calls);
    }

    [Fact]
    public void Move_overlay_works_while_the_game_is_running_but_not_focused()
    {
        var vm = Vm();
        var calls = 0;
        vm.MoveOverlay = () => calls++;
        vm.Latest = Make.State(EngineStatus.GameNotFocused, ReadingPipeline.GameNotFocusedText);

        vm.MoveOverlayCommand.Execute(null);

        Assert.Equal(1, calls);
    }

    [Fact]
    public void Move_overlay_says_to_start_the_game_instead_of_starting_edit_mode_that_would_close_at_once()
    {
        var vm = Vm();
        var calls = 0;
        vm.MoveOverlay = () => calls++;
        vm.Latest = Make.State(EngineStatus.GameNotFocused, ReadingPipeline.GameNotRunningText);

        vm.MoveOverlayCommand.Execute(null);

        Assert.Equal(0, calls);
        Assert.Contains("Star Citizen", vm.Notices[0]);
        Assert.Contains(vm.EditModeHotkeyText, vm.Notices[0]);
    }

    [Fact]
    public void Move_overlay_does_nothing_without_a_host()
    {
        var vm = Vm();
        vm.Latest = Make.State(EngineStatus.Active);
        vm.MoveOverlayCommand.Execute(null); // no MoveOverlay set: must not throw
    }
}
