using System.Globalization;
using CircleToSearch.Capture;
using CircleToSearch.MusicRecognition;
using CircleToSearch.Search;
using CircleToSearch.Settings;
using CircleToSearch.TextRecognition;
using CircleToSearch.Translation;
using CircleToSearch.Ui;
using CircleToSearch.Updates;

namespace CircleToSearch.Shell.SettingsPreview;

internal sealed class SettingsWindowModel(
    SettingsService settings,
    ProviderSelectionStore providers,
    OcrLanguageCatalog ocrLanguages,
    MusicHistory musicHistory,
    MusicResultPresenter musicResults,
    UiLanguage language,
    CultureInfo culture,
    ProjectSupport project,
    UrlOpeningService urlOpening,
    AppPaths paths,
    UiStrings strings,
    Func<string?> webViewRuntimeVersion,
    Func<string?> audioOutputName,
    WindowsStartupRegistration startup,
    Action showOnboarding,
    Action openTestBrowser,
    Action showTestNotifications,
    Func<Task<UpdateCheckOutcome>>? checkForUpdates)
{
    private const string OcrLanguageSettingsUri = "ms-settings:regionlanguage";

    public IReadOnlyList<SearchProviderDescriptor> Providers => providers.Providers;
    public string TextSearchEngineId => settings.Snapshot.TextSearchEngineId;
    public bool TextSearchInBuiltInBrowser => settings.Snapshot.TextSearchInBuiltInBrowser;
    public IReadOnlyList<OcrLanguageOption> OcrLanguages => ocrLanguages.AvailableLanguages;
    // Languages can be installed from Windows Settings while this window is open.
    public bool RefreshOcrLanguages() => ocrLanguages.Refresh();
    // A saved language whose pack was removed falls back to the keyboard layout at runtime, so show that.
    public string OcrLanguageTag => ocrLanguages.Resolve(settings.Snapshot.OcrLanguageTag)?.Tag ?? string.Empty;
    public string TranslationLanguageName => TranslationTargetLanguage.DisplayName(TranslationTargetLanguage.From(culture), strings);
    public IReadOnlyList<TranslationLanguageOption> TranslationTargets => TranslationLanguages.Options(strings, culture);
    public string TranslationLanguageTag => settings.Snapshot.TranslationLanguageTag;
    public IReadOnlyList<AppLanguageOption> AppLanguages => language.Catalog.Available;
    public string AppLanguageTag => language.Catalog.Find(settings.Snapshot.AppLanguageTag);
    public string HotkeyGesture => settings.Snapshot.HotkeyGesture;
    public bool IgnoreHotkeyInFullscreen => settings.Snapshot.IgnoreHotkeyInFullscreen;
    public bool UiSounds => settings.Snapshot.UiSounds;
    public bool ScanQrCodes => settings.Snapshot.ScanQrCodes;

    public bool CloudTextRecognition => settings.Snapshot.CloudTextRecognition;
    public bool OverlayZoom => settings.Snapshot.OverlayZoom;
    public bool OverlayPen => settings.Snapshot.OverlayPen;
    public int BrowserDataCleanupDays => settings.Snapshot.BrowserDataCleanupDays;
    public bool LaunchAtStartup => startup.IsEnabled;
    public bool SaveMusicHistory => settings.Snapshot.SaveMusicHistory;
    public int MusicHistoryRetentionDays => settings.Snapshot.MusicHistoryRetentionDays;
    public IReadOnlyList<MusicHistoryEntry> MusicHistory => musicHistory.Entries;
    public TimeProvider Time => musicHistory.Time;
    public ProjectSupport Project => project;
    public string? WebViewRuntimeVersion => webViewRuntimeVersion();
    public string? AudioOutputName => audioOutputName();
    // Kept for this run only, so developer tools never stay visible after a restart.
    public bool DeveloperSettingsUnlocked { get; private set; }

    public void UnlockDeveloperSettings() => DeveloperSettingsUnlocked = true;

    public void ShowOnboarding() => showOnboarding();

    public void OpenTestBrowser() => openTestBrowser();

    public void ShowTestNotifications() => showTestNotifications();

    // False for a copy without Update.exe, such as the development build.
    public bool CanCheckForUpdates => checkForUpdates is not null;

    public Task<UpdateCheckOutcome> CheckForUpdatesAsync() =>
        (checkForUpdates ?? throw new InvalidOperationException("This copy cannot check for updates."))();

    public IReadOnlyList<SearchProviderDescriptor> ProvidersShownInMenu => providers.ShownInMenu;

    public bool IsProviderShownInMenu(string providerId) => providers.IsShownInMenu(providerId);

    public bool CanHideProviderFromMenu(string providerId) => ProviderSelectionStore.CanHideFromMenu(providerId);

    public bool ShowProviderInMenu(string providerId, bool shown) => providers.ShowInMenu(providerId, shown);

    public bool SelectTextSearchEngine(string engineId) => settings.SetTextSearchEngine(engineId).Success;

    public bool SelectTextSearchInBuiltInBrowser(bool builtIn) =>
        settings.SetTextSearchInBuiltInBrowser(builtIn).Success;

    public bool SelectOcrLanguage(string languageTag) =>
        settings.Apply(new SettingsEdits { OcrLanguageTag = languageTag }).Success;

    public bool SelectTranslationLanguage(string languageTag) => settings.SetTranslationLanguage(languageTag).Success;

    public bool SelectAppLanguage(string languageTag)
    {
        if (!settings.SetAppLanguage(languageTag).Success) return false;
        language.Apply(settings.Snapshot.AppLanguageTag);
        return true;
    }

    public bool SelectIgnoreHotkeyInFullscreen(bool ignore) => settings.SetIgnoreHotkeyInFullscreen(ignore).Success;

    public bool SelectUiSounds(bool enabled) => settings.SetUiSounds(enabled).Success;

    public bool SelectScanQrCodes(bool scan) => settings.SetScanQrCodes(scan).Success;

    public bool SelectCloudTextRecognition(bool enabled) => settings.SetCloudTextRecognition(enabled).Success;

    public bool SelectOverlayZoom(bool enabled) => settings.SetOverlayZoom(enabled).Success;

    public bool SelectOverlayPen(bool enabled) => settings.SetOverlayPen(enabled).Success;

    public bool SelectBrowserDataCleanup(int days) => settings.SetBrowserDataCleanupDays(days).Success;

    public bool SelectLaunchAtStartup(bool enabled) => startup.TrySet(enabled);

    public bool SelectSaveMusicHistory(bool save) => settings.SetSaveMusicHistory(save).Success;

    // The history logs its own write failures and removes old tracks again on its next change.
    public bool SelectMusicHistoryRetention(int days)
    {
        if (!settings.SetMusicHistoryRetentionDays(days).Success) return false;
        musicHistory.ApplyRetention();
        return true;
    }

    public bool ClearMusicHistory() => musicHistory.Clear();

    public event Action MusicHistoryChanged
    {
        add => musicHistory.Changed += value;
        remove => musicHistory.Changed -= value;
    }

    public bool CanOpenInShazam(MusicHistoryEntry entry) => musicResults.CanOpen(entry.Track);

    public void OpenInShazam(MusicHistoryEntry entry)
    {
        if (musicResults.CanOpen(entry.Track)) musicResults.Open(entry.Track);
    }

    public bool IsToolbarActionShown(SelectionToolbarAction action) =>
        !settings.Snapshot.HiddenToolbarActions.HasFlag(action);

    public bool ShowToolbarAction(SelectionToolbarAction action, bool shown)
    {
        var hidden = settings.Snapshot.HiddenToolbarActions;
        return settings.SetHiddenToolbarActions(shown ? hidden & ~action : hidden | action).Success;
    }

    public string ChangeHotkey(string gesture) =>
        ShortcutText.ChangeMessage(settings.ChangeHotkey(gesture), gesture, strings.SettingsShortcutSaved, strings);

    // Null means ProviderSelectionStore has already reported the failure.
    public string? ResetToDefaults()
    {
        var defaults = new AppSettings();
        if (!providers.Save(defaults.SearchProviderId)) return null;
        if (!settings.SetHiddenSearchProviders(HiddenSearchProviders.Parse(defaults.HiddenSearchProviderIds)).Success)
            return strings.StorageSaveFailed;
        if (!SelectTextSearchEngine(defaults.TextSearchEngineId)) return strings.StorageSaveFailed;
        if (!SelectTextSearchInBuiltInBrowser(defaults.TextSearchInBuiltInBrowser)) return strings.StorageSaveFailed;
        if (!SelectOcrLanguage(defaults.OcrLanguageTag)) return strings.StorageSaveFailed;
        if (!SelectTranslationLanguage(defaults.TranslationLanguageTag)) return strings.StorageSaveFailed;
        if (!SelectAppLanguage(defaults.AppLanguageTag)) return strings.StorageSaveFailed;
        if (!SelectIgnoreHotkeyInFullscreen(defaults.IgnoreHotkeyInFullscreen)) return strings.StorageSaveFailed;
        if (!SelectOverlayZoom(defaults.OverlayZoom)) return strings.StorageSaveFailed;
        if (!SelectOverlayPen(defaults.OverlayPen)) return strings.StorageSaveFailed;
        if (!SelectUiSounds(defaults.UiSounds)) return strings.StorageSaveFailed;
        if (!settings.SetHiddenToolbarActions(defaults.HiddenToolbarActions).Success) return strings.StorageSaveFailed;
        if (!SelectScanQrCodes(defaults.ScanQrCodes)) return strings.StorageSaveFailed;
        if (!SelectCloudTextRecognition(defaults.CloudTextRecognition)) return strings.StorageSaveFailed;
        if (!SelectBrowserDataCleanup(defaults.BrowserDataCleanupDays)) return strings.StorageSaveFailed;
        if (!SelectSaveMusicHistory(defaults.SaveMusicHistory)) return strings.StorageSaveFailed;
        if (!SelectMusicHistoryRetention(defaults.MusicHistoryRetentionDays)) return strings.StorageSaveFailed;
        return ShortcutText.ChangeMessage(settings.ChangeHotkey(defaults.HotkeyGesture), defaults.HotkeyGesture,
            strings.SettingsResetDone, strings);
    }

    public void OpenDataFolder() => urlOpening.TryOpen(paths.DataDirectory, strings.SettingsOpenFolderFailed);

    public void OpenLogsFolder() => urlOpening.TryOpen(paths.LogsDirectory, strings.SettingsOpenFolderFailed);

    public void OpenLicenses() => urlOpening.TryOpen(paths.LicensesDirectory, strings.SettingsOpenFolderFailed);

    public void OpenOcrLanguageSettings() =>
        urlOpening.TryOpen(OcrLanguageSettingsUri, strings.SettingsOpenLanguageSettingsFailed);
}
