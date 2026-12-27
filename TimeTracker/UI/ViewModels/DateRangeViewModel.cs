using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TimeTracker.Core;

namespace TimeTracker.UI.ViewModels;

public enum RangePreset { Day, Week, Month, Custom }

/// <summary>
/// Period selection (day / 7 days / 30 days / custom) with paging back and forth. Replaces the former
/// separate tabs "Today", "This week" and "History" with one view and a switch.
/// </summary>
public sealed partial class DateRangeViewModel : ObservableObject
{
    private readonly Func<DateOnly> _today;

    public DateRangeViewModel(Func<DateOnly> today)
    {
        _today = today;
        _customFrom = today().AddDays(-6).ToDateTime(TimeOnly.MinValue);
        _customTo = today().ToDateTime(TimeOnly.MinValue);
    }

    /// <summary>After every change of the period or paging position.</summary>
    public event Action? Changed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustom), nameof(Label), nameof(CanGoForward))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(PreviousCommand))]
    private RangePreset _preset = RangePreset.Day;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label), nameof(CanGoForward))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand))]
    private int _offset;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    private DateTime? _customFrom;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    private DateTime? _customTo;

    public bool IsCustom => Preset == RangePreset.Custom;

    public int PresetIndex
    {
        get => (int)Preset;
        set
        {
            if (value < 0 || (int)Preset == value)
                return;
            Preset = (RangePreset)value;
            Offset = 0;
            OnPropertyChanged();
            Changed?.Invoke();
        }
    }

    public (DateOnly From, DateOnly To) Range
    {
        get
        {
            var today = _today();
            switch (Preset)
            {
                case RangePreset.Day:
                    var day = today.AddDays(Offset);
                    return (day, day);
                case RangePreset.Week:
                    var weekEnd = today.AddDays(Offset * 7);
                    return (weekEnd.AddDays(-6), weekEnd);
                case RangePreset.Month:
                    var monthEnd = today.AddDays(Offset * 30);
                    return (monthEnd.AddDays(-29), monthEnd);
                default:
                    var from = DateOnly.FromDateTime(CustomFrom ?? today.ToDateTime(TimeOnly.MinValue));
                    var to = DateOnly.FromDateTime(CustomTo ?? today.ToDateTime(TimeOnly.MinValue));
                    return from <= to ? (from, to) : (to, from);
            }
        }
    }

    public string Label
    {
        get
        {
            var (from, to) = Range;
            var today = _today();
            if (from == to)
            {
                return from == today ? $"Today, {Formatting.DateLong(from)}"
                    : from == today.AddDays(-1) ? $"Yesterday, {Formatting.DateLong(from)}"
                    : Formatting.DateLong(from) + from.ToString(", yyyy", Formatting.Culture);
            }
            return $"{Formatting.Date(from)} – {Formatting.Date(to)}";
        }
    }

    public int DayCount => Range.To.DayNumber - Range.From.DayNumber + 1;

    public bool CanGoForward => !IsCustom && Offset < 0;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Previous()
    {
        Offset--;
        Changed?.Invoke();
    }

    private bool CanGoBack() => !IsCustom;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void Next()
    {
        Offset++;
        Changed?.Invoke();
    }

    partial void OnCustomFromChanged(DateTime? value) => Changed?.Invoke();

    partial void OnCustomToChanged(DateTime? value) => Changed?.Invoke();
}
