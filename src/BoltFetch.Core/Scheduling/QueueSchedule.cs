using BoltFetch.Settings;

namespace BoltFetch.Scheduling;

public enum ScheduleTransitionKind
{
    Start,
    Stop,
}

public readonly record struct ScheduleTransition(ScheduleTransitionKind Kind, DateTimeOffset AtUtc);

/// <summary>Haftalık yerel saat penceresi. Gece yarısını aşan pencere başladığı güne aittir.</summary>
public sealed record QueueSchedule(TimeOnly? Start, TimeOnly? Stop, ScheduleDays Days)
{
    private bool EndsNextDay => Start is { } start && Stop is { } stop && stop <= start;

    public ScheduleTransition? Next(DateTimeOffset nowUtc, TimeZoneInfo tz) => FindTransition(nowUtc, tz, next: true);

    internal ScheduleTransition? Latest(DateTimeOffset nowUtc, TimeZoneInfo tz) => FindTransition(nowUtc, tz, next: false);

    public bool IsInsideWindow(DateTimeOffset nowUtc, TimeZoneInfo tz)
    {
        if (Start is not { } start || Stop is not { } stop)
        {
            return false;
        }

        var today = LocalDate(nowUtc, tz);
        foreach (var day in SelectedDays(today, -2, 1))
        {
            if (EndsNextDay && day == DateOnly.MaxValue)
            {
                continue;
            }

            var stopDay = EndsNextDay ? day.AddDays(1) : day;
            if (Resolve(day.ToDateTime(start), tz) <= nowUtc && nowUtc < Resolve(stopDay.ToDateTime(stop), tz))
            {
                return true;
            }
        }

        return false;
    }

    private ScheduleTransition? FindTransition(DateTimeOffset nowUtc, TimeZoneInfo tz, bool next)
    {
        ScheduleTransition? best = null;
        var bestLocal = DateTime.MinValue;
        var today = LocalDate(nowUtc, tz);
        // Yerel gün aralığına gece yarısını aşan duruşlar ve ofset değişimleri için pay bırak.
        foreach (var day in SelectedDays(today, next ? -2 : -9, next ? 9 : 1))
        {
            if (Start is { } start)
            {
                Consider(day.ToDateTime(start), ScheduleTransitionKind.Start);
            }

            if (Stop is { } stop && (!EndsNextDay || day < DateOnly.MaxValue))
            {
                var stopDay = EndsNextDay ? day.AddDays(1) : day;
                Consider(stopDay.ToDateTime(stop), ScheduleTransitionKind.Stop);
            }
        }

        return best;

        void Consider(DateTime local, ScheduleTransitionKind kind)
        {
            var at = Resolve(local, tz);
            if (next ? at <= nowUtc || at - nowUtc > TimeSpan.FromDays(8) : at > nowUtc)
            {
                return;
            }

            // Bir DST boşluğunda birleşen saatlerde son yerel geçiş kazanır.
            // Aynı yerel saatte biten ve başlayan bitişik pencereler açık kalır.
            if (best is not { } current || (next ? at < current.AtUtc : at > current.AtUtc)
                || (at == current.AtUtc && (local > bestLocal || (local == bestLocal && kind == ScheduleTransitionKind.Start))))
            {
                best = new ScheduleTransition(kind, at);
                bestLocal = local;
            }
        }
    }

    private IEnumerable<DateOnly> SelectedDays(DateOnly date, int firstOffset, int lastOffset)
    {
        var first = Math.Max(DateOnly.MinValue.DayNumber, date.DayNumber + firstOffset);
        var last = Math.Min(DateOnly.MaxValue.DayNumber, date.DayNumber + lastOffset);
        for (var number = first; number <= last; number++)
        {
            var day = DateOnly.FromDayNumber(number);
            var flag = (ScheduleDays)(1 << (((int)day.DayOfWeek + 6) % 7));
            if ((Days & flag) != 0)
            {
                yield return day;
            }
        }
    }

    private static DateOnly LocalDate(DateTimeOffset utc, TimeZoneInfo tz) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, tz).DateTime);

    private static DateTimeOffset Resolve(DateTime local, TimeZoneInfo tz)
    {
        if (tz.IsInvalidTime(local))
        {
            // Önce boşluğun sonunu ihata et, sonra ilk geçerli tick'i bul.
            var invalid = local.Ticks;
            var valid = invalid;
            do
            {
                valid = Math.Min(valid + TimeSpan.TicksPerHour, DateTime.MaxValue.Ticks);
            }
            while (valid < DateTime.MaxValue.Ticks && tz.IsInvalidTime(new DateTime(valid)));

            while (valid - invalid > 1)
            {
                var middle = invalid + (valid - invalid) / 2;
                if (tz.IsInvalidTime(new DateTime(middle)))
                {
                    invalid = middle;
                }
                else
                {
                    valid = middle;
                }
            }

            local = new DateTime(valid);
        }

        if (tz.IsAmbiguousTime(local))
        {
            var offset = tz.GetAmbiguousTimeOffsets(local).Max();
            return new DateTimeOffset(Math.Clamp(local.Ticks - offset.Ticks, 0, DateTime.MaxValue.Ticks), TimeSpan.Zero);
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, tz);
    }
}
