using CircleToSearch.Ui;
using System.Text.RegularExpressions;
using Xunit;

namespace CircleToSearch.Tests;

public sealed class PluginPaletteTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Window_and_selection_text_meets_wcag_contrast_on_its_surface(bool lightTheme)
    {
        var palette = PluginPalette.For(lightTheme);
        var chip = palette.SelectionChip;
        var chipSurface = chip.Surface with { A = 255 };

        Assert.InRange(ContrastRatio(palette.Roles.OnBackground, palette.Roles.Background), 4.5, 21);
        Assert.InRange(ContrastRatio(chip.Label, chipSurface), 4.5, 21);
        Assert.InRange(ContrastRatio(chip.KeycapText, PluginPalette.Composite(chipSurface, chip.KeycapBackground)), 4.5, 21);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Components_share_surface_and_accent_roles(bool lightTheme)
    {
        var palette = PluginPalette.For(lightTheme);
        var roles = palette.Roles;

        Assert.All(
            new[] { palette.Card.Surface, palette.Toast.Surface, palette.FloatingToolbar.Surface, palette.Provider.MenuSurface },
            surface => Assert.Equal(roles.Surface, surface));
        Assert.All(
            new[] { palette.Card.Primary, palette.Toast.SuccessAccent, palette.FloatingToolbar.Accent },
            accent => Assert.Equal(roles.Primary, accent));
        Assert.Equal(roles.Primary with { A = 0x24 }, palette.TextInteraction.Hover);
        Assert.Equal(roles.Primary with { A = 0x55 }, palette.TextInteraction.Selection);
        Assert.Equal(roles.SecondaryContainer, palette.Provider.MenuHover);
        Assert.Equal(roles.SecondaryContainer, palette.FloatingToolbar.ButtonHover);
        if (!lightTheme) Assert.Equal(SystemAccentColor.Read(), roles.Primary);
    }

    [Theory]
    [InlineData(false, 0x00, 0x78, 0xD4)]
    [InlineData(true, 0x00, 0x78, 0xD4)]
    [InlineData(false, 0xE8, 0x11, 0x23)]
    [InlineData(true, 0xE8, 0x11, 0x23)]
    [InlineData(false, 0x10, 0x7C, 0x10)]
    [InlineData(true, 0x10, 0x7C, 0x10)]
    [InlineData(false, 0xFF, 0xB9, 0x00)]
    [InlineData(true, 0xFF, 0xB9, 0x00)]
    [InlineData(false, 0x00, 0x00, 0x00)]
    [InlineData(true, 0x00, 0x00, 0x00)]
    [InlineData(false, 0x7A, 0x75, 0x74)]
    [InlineData(true, 0x7A, 0x75, 0x74)]
    public void Overlay_accent_roles_meet_wcag_contrast_across_system_accents(
        bool lightTheme, byte red, byte green, byte blue)
    {
        var seed = System.Windows.Media.Color.FromRgb(red, green, blue);
        var roles = PluginPalette.For(lightTheme, seed).Roles;

        Assert.InRange(ContrastRatio(roles.Primary, roles.Surface), 4.5, 21);
        Assert.InRange(ContrastRatio(roles.OnPrimary, roles.Primary), 4.5, 21);
        Assert.InRange(ContrastRatio(roles.OnPrimaryContainer, roles.PrimaryContainer), 4.5, 21);
        Assert.InRange(ContrastRatio(roles.OnSecondaryContainer, roles.SecondaryContainer), 4.5, 21);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Overlay_palette_follows_accent_seed_across_components(bool lightTheme)
    {
        var red = PluginPalette.For(lightTheme, System.Windows.Media.Color.FromRgb(0xE8, 0x11, 0x23));
        var green = PluginPalette.For(lightTheme, System.Windows.Media.Color.FromRgb(0x10, 0x7C, 0x10));

        Assert.NotEqual(red.Roles.Primary, green.Roles.Primary);
        Assert.NotEqual(red.Card.Primary, green.Card.Primary);
        Assert.NotEqual(red.FloatingToolbar.Accent, green.FloatingToolbar.Accent);
        Assert.NotEqual(red.Toast.SuccessAccent, green.Toast.SuccessAccent);
        Assert.NotEqual(red.TextInteraction.Selection, green.TextInteraction.Selection);
        Assert.NotEqual(red.Provider.MenuHover, green.Provider.MenuHover);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Settings_and_onboarding_keep_the_static_brand_palette(bool lightTheme)
    {
        var settings = PluginPalette.Settings(lightTheme);
        var onboarding = PluginPalette.Onboarding(lightTheme);

        Assert.Equal(
            lightTheme ? System.Windows.Media.Color.FromRgb(0x67, 0x50, 0xA4) : System.Windows.Media.Color.FromRgb(0xD0, 0xBC, 0xFF),
            settings.Accent);
        Assert.Equal(settings.Accent with { A = 0x55 }, onboarding.TextHighlight);
        Assert.InRange(ContrastRatio(onboarding.OnAccent, settings.Accent), 4.5, 21);
    }

    [Fact]
    public void Production_ui_has_no_fixed_colors_outside_the_palette()
    {
        var sourceDirectory = Path.Combine(TestOutputPaths.RepoDirectory, "CTS");
        var fixedColor = new Regex(
            @"(?:Color|DrawingColor)\.From(?:Rgb|Argb)\(\s*(?:0x[0-9A-Fa-f]+|\d)|\b(?:Colors|Brushes)\.[A-Za-z]+|#[0-9A-Fa-f]{6,8}",
            RegexOptions.CultureInvariant);
        var violations = Directory
            .EnumerateFiles(sourceDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.EndsWith("PluginPalette.cs", StringComparison.OrdinalIgnoreCase))
            .SelectMany(path => File.ReadLines(path)
                .Select((line, index) => new { path, line, number = index + 1 }))
            .Where(item => fixedColor.IsMatch(item.line))
            .Select(item => $"{Path.GetRelativePath(TestOutputPaths.RepoDirectory, item.path)}:{item.number}")
            .ToArray();

        Assert.True(
            violations.Length == 0,
            $"Fixed colors must be declared in PluginPalette.cs: {string.Join(", ", violations)}");
    }

    private static double ContrastRatio(System.Windows.Media.Color first, System.Windows.Media.Color second)
    {
        var a = RelativeLuminance(first);
        var b = RelativeLuminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double RelativeLuminance(System.Windows.Media.Color color)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255d;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }
}
