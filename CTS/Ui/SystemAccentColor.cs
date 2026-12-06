namespace CircleToSearch.Ui;

using Microsoft.Win32;
using System.Windows.Media;

public static class SystemAccentColor
{
    private const double PastelChroma = 40.0;
    private const double PastelTone = 80.0;
    private const double SecondaryChroma = 16.0;
    private static volatile AccentCache? _cache;

    // WinRT UISettings would pull Microsoft.Windows.SDK.NET.dll (~24 MB) into the release
    // directory; the registry keys below hold the same accent the Settings app shows.
    // Read live instead of cached across launches: the raw value is re-checked on read,
    // while derived HCT tones are memoized for the current raw color.
    public static Color Read()
    {
        return ReadCached().Pastel;
    }

    public static Color ReadRaw()
    {
        return TryRead(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentColorMenu")
            ?? TryRead(@"Software\Microsoft\Windows\DWM", "AccentColor")
            ?? PluginPalette.SystemAccentFallback;
    }

    public static Color ToPastel(Color color)
    {
        return HctColorConverter.Convert(NormalizeSeed(color), PastelChroma, PastelTone);
    }

    internal static AccentRoles ReadRoles(bool lightTheme)
    {
        var entry = ReadCached();
        return lightTheme ? entry.LightRoles : entry.DarkRoles;
    }

    internal static AccentRoles RolesFrom(Color seed, bool lightTheme)
    {
        var normalized = NormalizeSeed(seed with { A = 255 });
        return lightTheme
            ? new AccentRoles(
                Primary: HctColorConverter.Convert(normalized, PastelChroma, 40),
                OnPrimary: HctColorConverter.Convert(normalized, PastelChroma, 100),
                PrimaryContainer: HctColorConverter.Convert(normalized, PastelChroma, 90),
                OnPrimaryContainer: HctColorConverter.Convert(normalized, PastelChroma, 10),
                SecondaryContainer: HctColorConverter.Convert(normalized, SecondaryChroma, 90),
                OnSecondaryContainer: HctColorConverter.Convert(normalized, SecondaryChroma, 10))
            : new AccentRoles(
                Primary: HctColorConverter.Convert(normalized, PastelChroma, PastelTone),
                OnPrimary: HctColorConverter.Convert(normalized, PastelChroma, 20),
                PrimaryContainer: HctColorConverter.Convert(normalized, PastelChroma, 30),
                OnPrimaryContainer: HctColorConverter.Convert(normalized, PastelChroma, 90),
                SecondaryContainer: HctColorConverter.Convert(normalized, SecondaryChroma, 30),
                OnSecondaryContainer: HctColorConverter.Convert(normalized, SecondaryChroma, 90));
    }

    internal static Color? FromDword(int raw) =>
        Color.FromRgb((byte)raw, (byte)(raw >> 8), (byte)(raw >> 16));

    private static AccentCache ReadCached()
    {
        var raw = ReadRaw();
        var cached = _cache;
        if (cached is not null && cached.Raw == raw) return cached;
        var darkRoles = RolesFrom(raw, lightTheme: false);
        var entry = new AccentCache(
            raw,
            darkRoles.Primary,
            darkRoles,
            RolesFrom(raw, lightTheme: true));
        _cache = entry;
        return entry;
    }

    private static Color NormalizeSeed(Color color) =>
        color.R == 0 && color.G == 0 && color.B == 0
            ? Color.FromArgb(color.A, 1, 1, 1)
            : color;

    private static Color? TryRead(string keyPath, string valueName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            return key?.GetValue(valueName) is int raw ? FromDword(raw) : null;
        }
        catch
        {
            return null;
        }
    }

    private sealed record AccentCache(
        Color Raw,
        Color Pastel,
        AccentRoles DarkRoles,
        AccentRoles LightRoles);
}

internal sealed record AccentRoles(
    Color Primary,
    Color OnPrimary,
    Color PrimaryContainer,
    Color OnPrimaryContainer,
    Color SecondaryContainer,
    Color OnSecondaryContainer);
