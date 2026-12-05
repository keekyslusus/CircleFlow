using System.IO;
using System.Text.Json;
using CircleToSearch.Capture;

namespace CircleToSearch.Settings;

internal sealed record SettingsLoadResult(AppSettings Settings, bool Recovered, IReadOnlyList<string> ResetFields);

internal sealed class SettingsStore(AppPaths paths)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _gate = new();

    public SettingsLoadResult Load()
    {
        lock (_gate)
        {
            if (!File.Exists(paths.SettingsFilePath))
            {
                var defaults = new AppSettings();
                Write(defaults, createBackup: false);
                return new(defaults, false, []);
            }
            AppSettings settings;
            IReadOnlyList<string> invalidTypes = [];
            var recovered = false;
            try { settings = Read(paths.SettingsFilePath, out invalidTypes); }
            catch (JsonException)
            {
                var corrupt = Path.Combine(paths.DataDirectory,
                    $"settings.corrupt-{DateTime.UtcNow:yyyyMMddTHHmmssfffffff}-{Guid.NewGuid():N}.json");
                File.Copy(paths.SettingsFilePath, corrupt, overwrite: false);
                // A settings file existed, so this is not a first run even when nothing could be recovered.
                settings = new AppSettings { OnboardingCompleted = true };
                if (File.Exists(paths.SettingsBackupFilePath))
                    try { settings = Read(paths.SettingsBackupFilePath, out invalidTypes); }
                    catch (JsonException) { }
                recovered = true;
            }
            var normalized = SettingsValidator.Normalize(settings, out var invalidFields);
            var resetFields = invalidTypes.Concat(invalidFields).Distinct().ToArray();
            if (recovered || resetFields.Length != 0 || normalized != settings)
                Write(normalized, createBackup: !recovered && resetFields.Length == 0);
            return new(normalized, recovered, Array.AsReadOnly(resetFields));
        }
    }

    public void Save(AppSettings settings)
    {
        var normalized = SettingsValidator.Normalize(settings, out var invalidFields);
        if (invalidFields.Count != 0) throw new ArgumentException("Settings contain invalid fields.", nameof(settings));
        lock (_gate) Write(normalized, createBackup: true);
    }

    private static AppSettings Read(string path, out IReadOnlyList<string> invalidFields)
    {
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("The settings document must be an object.");
        var invalid = new List<string>();
        int Number(string field, int fallback)
        {
            if (!root.TryGetProperty(field, out var value)) return fallback;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
            invalid.Add(field);
            return fallback;
        }
        string Text(string field, string fallback)
        {
            if (!root.TryGetProperty(field, out var value)) return fallback;
            if (value.ValueKind == JsonValueKind.String) return value.GetString()!;
            invalid.Add(field);
            return fallback;
        }
        bool Flag(string field, bool fallback)
        {
            if (!root.TryGetProperty(field, out var value)) return fallback;
            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean();
            invalid.Add(field);
            return fallback;
        }
        SelectionToolbarAction Actions(string field, SelectionToolbarAction fallback)
        {
            if (!root.TryGetProperty(field, out var value)) return fallback;
            if (value.ValueKind == JsonValueKind.String && Enum.TryParse<SelectionToolbarAction>(value.GetString(), out var actions))
                return actions;
            invalid.Add(field);
            return fallback;
        }
        var defaults = new AppSettings();
        var searchProviderId = Text(nameof(AppSettings.SearchProviderId), defaults.SearchProviderId);
        // A file saved before providers could be hidden keeps its selected provider in the menu.
        var hiddenByDefault = HiddenSearchProviders.Parse(defaults.HiddenSearchProviderIds)
            .Where(id => !string.Equals(id, searchProviderId.Trim(), StringComparison.OrdinalIgnoreCase));
        var settings = defaults with
        {
            SearchProviderId = searchProviderId,
            HiddenSearchProviderIds = Text(nameof(AppSettings.HiddenSearchProviderIds),
                HiddenSearchProviders.Format(hiddenByDefault)),
            TextSearchEngineId = Text(nameof(AppSettings.TextSearchEngineId), defaults.TextSearchEngineId),
            TextSearchInBuiltInBrowser = Flag(nameof(AppSettings.TextSearchInBuiltInBrowser),
                defaults.TextSearchInBuiltInBrowser),
            HotkeyGesture = Text(nameof(AppSettings.HotkeyGesture), defaults.HotkeyGesture),
            IgnoreHotkeyInFullscreen = Flag(nameof(AppSettings.IgnoreHotkeyInFullscreen), defaults.IgnoreHotkeyInFullscreen),
            UiSounds = Flag(nameof(AppSettings.UiSounds), defaults.UiSounds),
            HiddenToolbarActions = Actions(nameof(AppSettings.HiddenToolbarActions), defaults.HiddenToolbarActions),
            ScanQrCodes = Flag(nameof(AppSettings.ScanQrCodes), defaults.ScanQrCodes),
            CloudTextRecognition = Flag(nameof(AppSettings.CloudTextRecognition), defaults.CloudTextRecognition),
            OverlayZoom = Flag(nameof(AppSettings.OverlayZoom), defaults.OverlayZoom),
            OverlayPen = Flag(nameof(AppSettings.OverlayPen), defaults.OverlayPen),
            BrowserDataCleanupDays = Number(nameof(AppSettings.BrowserDataCleanupDays), defaults.BrowserDataCleanupDays),
            SaveMusicHistory = Flag(nameof(AppSettings.SaveMusicHistory), defaults.SaveMusicHistory),
            MusicHistoryRetentionDays = Number(nameof(AppSettings.MusicHistoryRetentionDays),
                defaults.MusicHistoryRetentionDays),
            MaxLongSidePx = Number(nameof(AppSettings.MaxLongSidePx), defaults.MaxLongSidePx),
            PaddingPx = Number(nameof(AppSettings.PaddingPx), defaults.PaddingPx),
            HideDelayMilliseconds = Number(nameof(AppSettings.HideDelayMilliseconds), defaults.HideDelayMilliseconds),
            LassoMinDiagonalPx = Number(nameof(AppSettings.LassoMinDiagonalPx), defaults.LassoMinDiagonalPx),
            OcrLanguageTag = Text(nameof(AppSettings.OcrLanguageTag), defaults.OcrLanguageTag),
            AppLanguageTag = Text(nameof(AppSettings.AppLanguageTag), defaults.AppLanguageTag),
            TranslationLanguageTag = Text(nameof(AppSettings.TranslationLanguageTag), defaults.TranslationLanguageTag),
            ImageTranslationPrivacyConsentAccepted = Flag(nameof(AppSettings.ImageTranslationPrivacyConsentAccepted),
                defaults.ImageTranslationPrivacyConsentAccepted),
            // A file saved before onboarding existed belongs to someone who already uses the app.
            OnboardingCompleted = Flag(nameof(AppSettings.OnboardingCompleted), fallback: true),
        };
        invalidFields = invalid.AsReadOnly();
        return settings;
    }

    private void Write(AppSettings settings, bool createBackup)
    {
        var temporary = Path.Combine(paths.DataDirectory, $"settings-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, settings, JsonOptions);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(paths.SettingsFilePath))
                File.Replace(temporary, paths.SettingsFilePath, createBackup ? paths.SettingsBackupFilePath : null);
            else File.Move(temporary, paths.SettingsFilePath);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
