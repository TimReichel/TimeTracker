using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TimeTracker.Core;

namespace TimeTracker.UI.ViewModels;

public enum RangePreset { Day, Week, Month, Custom }

/// <summary>
/// Zeitraum-Auswahl (Tag / 7 Tage / 30 Tage / frei) mit Vor-/Zurückblättern. Ersetzt die früher
/// getrennten Tabs "Heute", "Diese Woche" und "Verlauf" durch eine Ansicht mit Umschalter.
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

    /// <summary>Nach jeder Änderung von Zeitraum oder Blätter-Position.</summary>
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
                return from == today ? $"Heute, {Formatting.DateLong(from)}"
                    : from == today.AddDays(-1) ? $"Gestern, {Formatting.DateLong(from)}"
                    : Formatting.DateLong(from) + from.ToString(" yyyy");
            }
            return $"{from:dd.MM.yyyy} – {to:dd.MM.yyyy}";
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
