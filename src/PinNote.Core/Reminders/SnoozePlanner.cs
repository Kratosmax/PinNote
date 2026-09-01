namespace PinNote.Core.Reminders;

public enum SnoozePreset
{
    FiveMinutes,
    ThirtyMinutes,
    OneHour,
    TwoHours,
    TomorrowMorning,
    TomorrowNoon,
    TomorrowEvening
}

public static class SnoozePlanner
{
    public static DateTimeOffset GetDue(SnoozePreset preset, DateTimeOffset now) => preset switch
    {
        SnoozePreset.FiveMinutes => now.AddMinutes(5),
        SnoozePreset.ThirtyMinutes => now.AddMinutes(30),
        SnoozePreset.OneHour => now.AddHours(1),
        SnoozePreset.TwoHours => now.AddHours(2),
        SnoozePreset.TomorrowMorning => TomorrowMorning(now),
        SnoozePreset.TomorrowNoon => TomorrowAt(now, 12),
        SnoozePreset.TomorrowEvening => TomorrowAt(now, 19),
        _ => throw new ArgumentOutOfRangeException(nameof(preset))
    };

    private static DateTimeOffset TomorrowMorning(DateTimeOffset now)
    {
        return TomorrowAt(now, 9);
    }

    private static DateTimeOffset TomorrowAt(DateTimeOffset now, int hour)
    {
        var local = now.LocalDateTime.Date.AddDays(1).AddHours(hour);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }
}
