using System.Globalization;

namespace T9Boost.Core.Common;

/// <summary>Formatação em português brasileiro usada pela interface e pelos relatórios.</summary>
public static class Format
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string Bytes(long bytes)
    {
        if (bytes < 0) return "-" + Bytes(bytes == long.MinValue ? long.MaxValue : -bytes);
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var format = unit == 0 ? "0" : value >= 100 ? "0" : value >= 10 ? "0.0" : "0.00";
        return value.ToString(format, Culture) + " " + Units[unit];
    }

    public static string Count(long value) => value.ToString("N0", Culture);

    public static string Plural(long count, string singular, string plural) =>
        $"{Count(count)} {(count == 1 ? singular : plural)}";

    public static string Date(DateTime? utc) => utc is null ? "—" : utc.Value.ToLocalTime().ToString("dd/MM/yyyy", Culture);

    public static string DateTime(DateTime? utc) => utc is null ? "—" : utc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Culture);

    public static string Percent(double value) => value.ToString("0", Culture) + "%";

    public static string Age(DateTime utc, DateTime nowUtc)
    {
        var days = (int)Math.Max(0, (nowUtc - utc).TotalDays);
        if (days < 1) return "hoje";
        if (days < 60) return Plural(days, "dia", "dias");
        var months = (int)(days / 30.44);
        if (months < 24) return Plural(months, "mês", "meses");
        return Plural((int)(days / 365.25), "ano", "anos");
    }

    public static string Duration(TimeSpan span) =>
        span.TotalSeconds < 1 ? "menos de 1 s"
        : span.TotalMinutes < 1 ? $"{span.TotalSeconds:0} s"
        : span.TotalHours < 1 ? $"{(int)span.TotalMinutes} min {span.Seconds} s"
        : $"{(int)span.TotalHours} h {span.Minutes} min";
}
