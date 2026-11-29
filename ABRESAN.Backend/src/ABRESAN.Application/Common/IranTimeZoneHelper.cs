using System.Globalization;

namespace ABRESAN.Application.Common;

/// <summary>
/// Cross-platform Iran display timezone helper (Asia/Tehran, UTC+03:30).
/// All database timestamps remain authoritative UTC; Iran timezone is strictly for calendar date derivation and display.
/// </summary>
public static class IranTimeZoneHelper
{
    private static readonly TimeZoneInfo IranZone = ResolveIranTimeZone();

    private static TimeZoneInfo ResolveIranTimeZone()
    {
        foreach (var id in new[] { "Asia/Tehran", "Iran Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone(
            id: "Asia/Tehran",
            baseUtcOffset: TimeSpan.FromMinutes(210),
            displayName: "(UTC+03:30) Tehran",
            standardDisplayName: "Iran Standard Time");
    }

    public static DateTimeOffset ToIranTime(DateTimeOffset utcTimestamp)
    {
        return TimeZoneInfo.ConvertTime(utcTimestamp.ToUniversalTime(), IranZone);
    }

    public static DateOnly GetIranDate(DateTimeOffset utcTimestamp)
    {
        var local = ToIranTime(utcTimestamp);
        return DateOnly.FromDateTime(local.Date);
    }

    public static string? FormatIranDisplay(DateTimeOffset? utcTimestamp)
    {
        if (!utcTimestamp.HasValue)
        {
            return null;
        }

        var local = ToIranTime(utcTimestamp.Value);
        return local.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
    }
}
