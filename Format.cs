using System.Globalization;

namespace UnstableMcNotch;

internal static class Format
{
    /// <summary>"now", "14m", "2h 05m", "3d 4h": short enough for the pill.</summary>
    public static string Until(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1))
        {
            return "now";
        }

        if (span < TimeSpan.FromHours(1))
        {
            return $"{(int)Math.Ceiling(span.TotalMinutes)}m";
        }

        if (span < TimeSpan.FromDays(1))
        {
            int minutes = (int)Math.Ceiling(span.TotalMinutes);
            return $"{minutes / 60}h {minutes % 60:00}m";
        }

        return $"{(int)span.TotalDays}d {span.Hours}h";
    }

    /// <summary>The moment in the user's own time zone, such as "07:00" or "Sat 07:00".</summary>
    public static string LocalTime(DateTimeOffset at, DateTimeOffset now)
    {
        DateTimeOffset local = at.ToLocalTime();
        string time = local.ToString("t", CultureInfo.CurrentCulture);
        return local.Date == now.ToLocalTime().Date ? time : $"{local.ToString("ddd", CultureInfo.CurrentCulture)} {time}";
    }

    public static string Ago(DateTimeOffset at, DateTimeOffset now)
    {
        TimeSpan span = now - at;
        return span < TimeSpan.FromMinutes(1) ? "just now"
            : span < TimeSpan.FromHours(1) ? $"{(int)span.TotalMinutes} min ago"
            : span < TimeSpan.FromDays(1) ? $"{(int)span.TotalHours} h ago"
            : span < TimeSpan.FromDays(7) ? $"{(int)span.TotalDays} d ago"
            : at.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture);
    }

    public static string Players(int count) => count == 1 ? "1 online" : $"{count.ToString("N0", CultureInfo.CurrentCulture)} online";

    /// <summary>Moves a scheduled time forward by whole periods until it is in the future.</summary>
    public static DateTimeOffset RollForward(DateTimeOffset at, TimeSpan period, DateTimeOffset now)
    {
        if (at > now)
        {
            return at;
        }

        long steps = (long)Math.Floor((now - at) / period) + 1;
        return at + (period * steps);
    }

    /// <summary>The next whole UTC hour, or the next <paramref name="hour"/>:00 UTC.</summary>
    public static DateTimeOffset NextUtc(DateTimeOffset now, int? hour = null)
    {
        DateTimeOffset utc = now.ToUniversalTime();
        var top = new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero);
        if (hour is null)
        {
            return top.AddHours(1);
        }

        DateTimeOffset at = top.AddHours(hour.Value - utc.Hour);
        return at > now ? at : at.AddDays(1);
    }
}
