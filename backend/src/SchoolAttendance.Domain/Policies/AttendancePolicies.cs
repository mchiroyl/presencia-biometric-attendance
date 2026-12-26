using TimeZoneConverter;

namespace SchoolAttendance.Domain.Policies;

public readonly record struct AttendanceClassification(string? TrafficLight, int? DeviationMinutes);

public static class SchedulePolicy
{
    public const int EntryDeadlineMinute = 405;   // 06:45
    public const int EntryYellowLimitMinute = 430; // 07:10

    public static AttendanceClassification Classify(DateTime utcNow, string ianaTimeZone, string direction, string? scheduledExit)
    {
        if (string.IsNullOrEmpty(scheduledExit))
        {
            return new AttendanceClassification(null, null);
        }

        var utc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var tz = TZConvert.GetTimeZoneInfo(ianaTimeZone);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        // Resolución de un minuto: 06:45:59 sigue perteneciendo al minuto 06:45.
        var minute = local.Hour * 60 + local.Minute;

        if (direction == "IN")
        {
            var light = minute <= EntryDeadlineMinute ? "green" : minute <= EntryYellowLimitMinute ? "yellow" : "red";
            return new AttendanceClassification(light, Math.Max(0, minute - EntryDeadlineMinute));
        }

        var parts = scheduledExit.Split(':');
        var exitMinute = int.Parse(parts[0]) * 60 + int.Parse(parts[1]);
        return new AttendanceClassification(minute < exitMinute ? "yellow" : "green", Math.Max(0, exitMinute - minute));
    }
}

public static class AttendancePolicy
{
    public static DateOnly GetSchoolDate(DateTime utcNow, string ianaTimeZone)
    {
        var utc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var tz = TZConvert.GetTimeZoneInfo(ianaTimeZone);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        return DateOnly.FromDateTime(local);
    }

    public static string NextDirection(string? lastDirection) => lastDirection == "IN" ? "OUT" : "IN";
}
