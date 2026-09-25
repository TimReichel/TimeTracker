using TimeTracker.UI.ViewModels;

namespace TimeTracker.Tests;

public class DateRangeViewModelTests
{
    private static readonly DateOnly Today = new(2026, 9, 25);

    [Fact]
    public void DefaultsToToday()
    {
        var vm = new DateRangeViewModel(() => Today);

        Assert.Equal((Today, Today), vm.Range);
        Assert.StartsWith("Heute", vm.Label);
        Assert.False(vm.CanGoForward);
    }

    [Fact]
    public void WeekPreset_CoversSevenDaysAndPagesByWeek()
    {
        var vm = new DateRangeViewModel(() => Today) { PresetIndex = (int)RangePreset.Week };
        Assert.Equal((Today.AddDays(-6), Today), vm.Range);

        vm.PreviousCommand.Execute(null);

        Assert.Equal((Today.AddDays(-13), Today.AddDays(-7)), vm.Range);
        Assert.True(vm.CanGoForward);
    }

    [Fact]
    public void ChangingPresetResetsOffsetAndRaisesChanged()
    {
        var vm = new DateRangeViewModel(() => Today);
        vm.PreviousCommand.Execute(null);
        var raised = 0;
        vm.Changed += () => raised++;

        vm.PresetIndex = (int)RangePreset.Month;

        Assert.Equal(1, raised);
        Assert.Equal((Today.AddDays(-29), Today), vm.Range);
    }

    [Fact]
    public void CustomRange_IsNormalizedWhenReversed()
    {
        var vm = new DateRangeViewModel(() => Today)
        {
            PresetIndex = (int)RangePreset.Custom,
            CustomFrom = new DateTime(2026, 9, 20),
            CustomTo = new DateTime(2026, 9, 10),
        };

        Assert.Equal((new DateOnly(2026, 9, 10), new DateOnly(2026, 9, 20)), vm.Range);
        Assert.Equal(11, vm.DayCount);
    }
}
