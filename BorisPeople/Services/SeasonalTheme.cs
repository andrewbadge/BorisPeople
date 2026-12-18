namespace BorisPeople.Services;

/// <summary>A seasonal look, applied on top of the Light / Dark / System theme.</summary>
public enum Season
{
    None,
    Christmas,
    NewYear,
    Easter,
    Halloween
}

/// <summary>Which season it is, and whether the user (or IT, through the MSI) wants seasonal themes.</summary>
public static class SeasonalTheme
{
    /// <summary>
    /// The season a date falls in: all of December is Christmas, 1–7 January is New Year, and Good
    /// Friday to Easter Monday is Easter, and 24–31 October is Halloween.
    /// </summary>
    public static Season For(DateOnly date)
    {
        var easter = EasterSunday(date.Year);
        return date switch
        {
            { Month: 12 } => Season.Christmas,
            { Month: 1, Day: <= 7 } => Season.NewYear,
            { Month: 10, Day: >= 24 } => Season.Halloween,
            _ when date >= easter.AddDays(-2) && date <= easter.AddDays(1) => Season.Easter,
            _ => Season.None
        };
    }

    /// <summary>
    /// Western (Gregorian) Easter Sunday, by the Anonymous Gregorian algorithm (Meeus/Jones/Butcher).
    /// Checked against 2008, 2024–2027 and 2038.
    /// </summary>
    public static DateOnly EasterSunday(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4;
        int f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int n = h + l - 7 * m + 114;
        return new DateOnly(year, n / 31, n % 31 + 1);
    }

    /// <summary>The SeasonalThemes setting: on unless set to False.</summary>
    public static bool IsEnabled => ConfigurationService.GetUserSetting(SettingNames.SeasonalThemes) != bool.FalseString;

    /// <summary>Today's season, or None when seasonal themes are off. --season forces one, whatever the date or setting.</summary>
    public static Season Current => Forced ?? (IsEnabled ? For(DateOnly.FromDateTime(DateTime.Now)) : Season.None);

    /// <summary>From "--season christmas" (or "--season none"), so it can be screenshotted any time of year.</summary>
    private static readonly Season? Forced = ParseForced(Environment.GetCommandLineArgs());

    private static Season? ParseForced(string[] args)
    {
        var i = Array.FindIndex(args, a => a.Equals("--season", StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length && Enum.TryParse<Season>(args[i + 1], ignoreCase: true, out var season)
            ? season
            : null;
    }
}
