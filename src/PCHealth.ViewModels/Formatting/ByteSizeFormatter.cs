using System.Globalization;

namespace PCHealth.ViewModels.Formatting;

public static class ByteSizeFormatter
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        double value = bytes;
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < Units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return unitIndex == 0
            ? string.Format(CultureInfo.CurrentCulture, "{0:N0} {1}", value, Units[unitIndex])
            : string.Format(CultureInfo.CurrentCulture, "{0:N1} {1}", value, Units[unitIndex]);
    }

    public static string FormatUptime(TimeSpan uptime)
    {
        if (uptime < TimeSpan.Zero)
        {
            return "0 min";
        }

        if (uptime.Days > 0)
        {
            return $"{uptime.Days} d {uptime.Hours} h {uptime.Minutes} min";
        }

        return uptime.Hours > 0
            ? $"{uptime.Hours} h {uptime.Minutes} min"
            : $"{Math.Max(1, uptime.Minutes)} min";
    }
}
