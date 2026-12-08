using System.Globalization;
using BoltFetch.Settings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BoltFetch.Desktop.ViewModels;

public sealed partial class ScheduleSettingsViewModel : ObservableObject
{
    private const string TimeFormat = "HH':'mm";

    public ScheduleSettingsViewModel(AppSettings settings)
    {
        _enabled = settings.ScheduleEnabled;
        _start = FormatTime(settings.ScheduleStart);
        _stop = FormatTime(settings.ScheduleStop);
        _preventSleep = settings.PreventSleepWhileDownloading;
        Days =
        [
            new(ScheduleDays.Monday, "Pazartesi", settings.Days),
            new(ScheduleDays.Tuesday, "Salı", settings.Days),
            new(ScheduleDays.Wednesday, "Çarşamba", settings.Days),
            new(ScheduleDays.Thursday, "Perşembe", settings.Days),
            new(ScheduleDays.Friday, "Cuma", settings.Days),
            new(ScheduleDays.Saturday, "Cumartesi", settings.Days),
            new(ScheduleDays.Sunday, "Pazar", settings.Days),
        ];
    }

    [ObservableProperty]
    private bool _enabled;

    [ObservableProperty]
    private string _start;

    [ObservableProperty]
    private string _stop;

    [ObservableProperty]
    private bool _preventSleep;

    public IReadOnlyList<DayChoice> Days { get; }

    public sealed partial class DayChoice(ScheduleDays day, string label, ScheduleDays selectedDays) : ObservableObject
    {
        public ScheduleDays Day { get; } = day;
        public string Label { get; } = label;

        [ObservableProperty]
        private bool _selected = (selectedDays & day) != 0;
    }

    public string? ApplyTo(AppSettings draft)
    {
        if (!TryParseTime(Start, draft.ScheduleStart, out var start))
        {
            return "Başlama saatini SS:dd biçiminde girin (ör. 08:30).";
        }

        if (!TryParseTime(Stop, draft.ScheduleStop, out var stop))
        {
            return "Durma saatini SS:dd biçiminde girin (ör. 23:00).";
        }

        draft.ScheduleEnabled = Enabled;
        draft.ScheduleStart = start;
        draft.ScheduleStop = stop;
        draft.Days = Days.Where(day => day.Selected).Aggregate(ScheduleDays.None, (mask, day) => mask | day.Day);
        draft.PreventSleepWhileDownloading = PreventSleep;
        return null;
    }

    private static string FormatTime(TimeOnly? time) =>
        time?.ToString(TimeFormat, CultureInfo.InvariantCulture) ?? string.Empty;

    private static bool TryParseTime(string text, TimeOnly? original, out TimeOnly? time)
    {
        time = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        text = text.Trim();
        if (text == FormatTime(original))
        {
            time = original;
            return true;
        }

        if (!TimeOnly.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        time = parsed;
        return true;
    }
}
