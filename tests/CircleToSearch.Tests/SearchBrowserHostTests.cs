using System.Windows.Input;
using CircleToSearch.Capture;
using CircleToSearch.Search;
using CircleToSearch.Search.Browser;
using CircleToSearch.Ui;
using Microsoft.Web.WebView2.Core;
using System.Diagnostics;
using Xunit;

namespace CircleToSearch.Tests;

public sealed class SearchBrowserHostTests
{
    [Fact]
    public async Task Show_returns_initialization_failed_when_dispatcher_rejects_post()
    {
        var dispatcher = new TestStaDispatcher { TryPostResult = false };
        using var host = CreateHost(dispatcher);

        var result = await host.ShowAsync(
            new SearchProviderDescriptor("test", "Test"),
            PreparedVisualSearch.ForUrl(new Uri("https://example.com"), null),
            CancellationToken.None);

        Assert.Equal(SearchBrowserShowStatus.InitializationFailed, result.Status);
        Assert.Equal(1, dispatcher.TryPostCalls);
    }

    [Fact]
    public async Task Disposed_host_rejects_new_shows_as_canceled()
    {
        var dispatcher = new TestStaDispatcher();
        var host = CreateHost(dispatcher);
        host.Dispose();

        var result = await host.ShowAsync(
            new SearchProviderDescriptor("test", "Test"),
            PreparedVisualSearch.ForUrl(new Uri("https://example.com"), null),
            CancellationToken.None);

        Assert.Equal(SearchBrowserShowStatus.Canceled, result.Status);
    }

    [Fact]
    public void Repeated_dispose_sends_cleanup_and_disposes_dispatcher_once()
    {
        var dispatcher = new TestStaDispatcher();
        var host = CreateHost(dispatcher);

        host.Dispose();
        host.Dispose();

        Assert.Equal(1, dispatcher.StopCalls);
        Assert.Equal(1, dispatcher.DisposeCalls);
    }

    [Fact]
    public async Task Dispose_completes_a_posted_show_as_canceled()
    {
        var dispatcher = new TestStaDispatcher();
        var host = CreateHost(dispatcher);
        Task<SearchBrowserShowResult>? show = null;
        dispatcher.BeforeSendAction = () => Assert.False(show!.IsCompleted);
        show = host.ShowAsync(
            new SearchProviderDescriptor("test", "Test"),
            PreparedVisualSearch.ForUrl(new Uri("https://example.com"), null),
            CancellationToken.None);
        Assert.False(show.IsCompleted);

        host.Dispose();

        Assert.Equal(SearchBrowserShowStatus.Canceled, (await show).Status);
    }

    [Fact]
    public async Task Dispose_returns_after_timeout_and_defers_dispatcher_cleanup_when_initialization_never_completes()
    {
        var initialization = new TaskCompletionSource<CoreWebView2Environment>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var dispatcher = new TestStaDispatcher { ExecutePostedAction = true };
        var host = CreateHost(
            dispatcher,
            () => initialization.Task,
            TimeSpan.FromMilliseconds(25));
        var show = host.ShowAsync(
            new SearchProviderDescriptor("test", "Test"),
            PreparedVisualSearch.ForUrl(new Uri("https://example.com"), null),
            CancellationToken.None);
        Assert.False(show.IsCompleted);

        var elapsed = Stopwatch.StartNew();
        host.Dispose();
        elapsed.Stop();

        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(1));
        Assert.Equal(0, dispatcher.DisposeCalls);
        Assert.False(show.IsCompleted);

        initialization.SetException(new OperationCanceledException());

        Assert.Equal(SearchBrowserShowStatus.Canceled, (await show).Status);
        Assert.True(SpinWait.SpinUntil(() => dispatcher.DisposeCalls == 1, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task Concurrent_show_waits_at_gate_and_can_be_canceled()
    {
        var dispatcher = new TestStaDispatcher();
        var host = CreateHost(dispatcher);
        var descriptor = new SearchProviderDescriptor("test", "Test");
        var prepared = PreparedVisualSearch.ForUrl(new Uri("https://example.com"), null);
        var first = host.ShowAsync(descriptor, prepared, CancellationToken.None);
        using var secondCancellation = new CancellationTokenSource();
        var second = host.ShowAsync(descriptor, prepared, secondCancellation.Token);
        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        Assert.Equal(1, dispatcher.TryPostCalls);

        secondCancellation.Cancel();

        Assert.Equal(SearchBrowserShowStatus.Canceled, (await second).Status);
        Assert.Equal(1, dispatcher.TryPostCalls);
        host.Dispose();
        Assert.Equal(SearchBrowserShowStatus.Canceled, (await first).Status);
    }

    [Fact]
    public async Task Stop_during_environment_wait_never_creates_view_and_reuses_stop_task()
    {
        var initialization = new TaskCompletionSource<CoreWebView2Environment>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var dispatcher = new TestStaDispatcher { ExecutePostedAction = true };
        var viewCalls = 0;
        var host = CreateHost(dispatcher, () => initialization.Task,
            viewCreated: () => viewCalls++);
        var show = host.ShowAsync(
            new SearchProviderDescriptor("test", "Test"),
            PreparedVisualSearch.ForUrl(new Uri("https://example.com"), null),
            CancellationToken.None);

        var stop = host.StopAsync();
        Assert.Same(stop, host.StopAsync());
        Assert.False(stop.IsCompleted);
        Assert.Equal(0, dispatcher.StopCalls);
        initialization.SetException(new OperationCanceledException());

        Assert.Equal(SearchBrowserShowStatus.Canceled, (await show).Status);
        await stop;
        Assert.Equal(0, viewCalls);
        Assert.Equal(1, dispatcher.StopCalls);
    }

    [Theory]
    [InlineData("https://example.com/search?q=test", "https://example.com/search?q=test")]
    [InlineData("http://localhost:8080/page#top", "http://localhost:8080/page#top")]
    [InlineData("about:blank", null)]
    [InlineData("chrome-extension://abcdef/popup.html", null)]
    [InlineData("data:text/html,hello", null)]
    [InlineData("javascript:void(0)", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Copyable_page_url_accepts_only_http_and_https(string? input, string? expected) =>
        Assert.Equal(expected, SearchBrowserHost.TryGetCopyablePageUrl(input));

    [Fact]
    public void Copy_page_url_menu_item_inserts_before_save_as_or_after_a_separator()
    {
        var pageMenu = new (string Name, bool IsSeparator)[]
        {
            ("back", false), ("reload", false), ("", true), ("saveAs", false), ("print", false),
        };
        Assert.Equal(3, SearchBrowserHost.FindCopyPageUrlInsertIndex(pageMenu, out var pageSeparator));
        Assert.False(pageSeparator);

        var linkMenu = new (string Name, bool IsSeparator)[]
        {
            ("copyLinkLocation", false), ("saveLinkAs", false),
        };
        Assert.Equal(2, SearchBrowserHost.FindCopyPageUrlInsertIndex(linkMenu, out var linkSeparator));
        Assert.True(linkSeparator);

        var trailingSeparatorMenu = new (string Name, bool IsSeparator)[]
        {
            ("copy", false), ("", true),
        };
        Assert.Equal(2, SearchBrowserHost.FindCopyPageUrlInsertIndex(trailingSeparatorMenu, out var trailingSeparator));
        Assert.False(trailingSeparator);

        Assert.Equal(0, SearchBrowserHost.FindCopyPageUrlInsertIndex([], out var emptySeparator));
        Assert.False(emptySeparator);
    }

    [Theory]
    [InlineData(SearchProviderIds.GoogleLens, TextSearchEngines.MatchImageSearch, "Search with Google", "https://www.google.com/search?q=hello%20world")]
    [InlineData(SearchProviderIds.YandexImages, TextSearchEngines.MatchImageSearch, "Search with Yandex", "https://yandex.com/search/?text=hello%20world")]
    [InlineData(SearchProviderIds.TraceMoe, TextSearchEngines.MatchImageSearch, "Search with AniList", "https://anilist.co/search/anime?search=hello%20world")]
    [InlineData(SearchProviderIds.Pinterest, TextSearchEngines.MatchImageSearch, "Search with Google", "https://www.google.com/search?q=hello%20world")]
    [InlineData(SearchProviderIds.GoogleLens, TextSearchEngines.Bing, "Search with Bing", "https://www.bing.com/search?q=hello%20world")]
    [InlineData(SearchProviderIds.GoogleLens, TextSearchEngines.DuckDuckGo, "Search with DuckDuckGo", "https://duckduckgo.com/?q=hello%20world")]
    [InlineData(SearchProviderIds.YandexImages, TextSearchEngines.Google, "Search with Google", "https://www.google.com/search?q=hello%20world")]
    [InlineData(SearchProviderIds.GoogleLens, TextSearchEngines.Kagi, "Search with Kagi", "https://kagi.com/search?q=hello%20world")]
    [InlineData(SearchProviderIds.GoogleLens, TextSearchEngines.Qwant, "Search with Qwant", "https://www.qwant.com/?q=hello%20world")]
    [InlineData(SearchProviderIds.GoogleLens, TextSearchEngines.Startpage, "Search with Startpage", "https://www.startpage.com/sp/search?q=hello%20world")]
    public void Selection_search_builds_label_and_url_for_configured_provider_and_engine(
        string providerId, string engineId, string expectedLabel, string expectedUrl)
    {
        var search = SearchBrowserHost.TryCreateSelectionSearch(
            "  hello world  ", providerId, engineId, new TextSearchUrlBuilder(), TestUiStrings.English);

        var value = Assert.NotNull(search);
        Assert.Equal(expectedLabel, value.Label);
        Assert.Equal(new Uri(expectedUrl), value.Url);
    }

    [Fact]
    public void Selection_search_supports_every_registered_provider_and_engine()
    {
        var builder = new TextSearchUrlBuilder();
        foreach (var providerId in SearchProviderIds.All)
        {
            var matched = SearchBrowserHost.TryCreateSelectionSearch(
                "query", providerId, TextSearchEngines.MatchImageSearch, builder, TestUiStrings.English);
            Assert.NotNull(matched);
            Assert.StartsWith("Search with ", matched.Value.Label, StringComparison.Ordinal);
        }
        foreach (var engine in TextSearchEngines.All)
        {
            var explicitEngine = SearchBrowserHost.TryCreateSelectionSearch(
                "query", SearchProviderIds.GoogleLens, engine.Id, builder, TestUiStrings.English);
            Assert.NotNull(explicitEngine);
            Assert.StartsWith("Search with ", explicitEngine.Value.Label, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Selection_search_returns_null_for_empty_overlong_or_unsupported_input()
    {
        var builder = new TextSearchUrlBuilder(maximumScalarValues: 3);

        Assert.Null(SearchBrowserHost.TryCreateSelectionSearch(
            null, SearchProviderIds.GoogleLens, TextSearchEngines.MatchImageSearch, builder, TestUiStrings.English));
        Assert.Null(SearchBrowserHost.TryCreateSelectionSearch(
            "   \r\n\t ", SearchProviderIds.GoogleLens, TextSearchEngines.MatchImageSearch, builder, TestUiStrings.English));
        Assert.Null(SearchBrowserHost.TryCreateSelectionSearch(
            "abcd", SearchProviderIds.GoogleLens, TextSearchEngines.MatchImageSearch, builder, TestUiStrings.English));
        Assert.Null(SearchBrowserHost.TryCreateSelectionSearch(
            "abc", "unknown", TextSearchEngines.MatchImageSearch, builder, TestUiStrings.English));
        Assert.Null(SearchBrowserHost.TryCreateSelectionSearch(
            "abc", SearchProviderIds.GoogleLens, "unknown", builder, TestUiStrings.English));
    }

    [Fact]
    public void Selection_search_menu_item_inserts_before_print_or_after_copy_group()
    {
        var pageSelectionMenu = new (string Name, bool IsSeparator)[]
        {
            ("copy", false), ("copyLinkToHighlight", false), ("print", false), ("", true), ("other", false),
        };
        Assert.Equal(2, SearchBrowserHost.FindSearchSelectionInsertIndex(pageSelectionMenu));

        var editableSelectionMenu = new (string Name, bool IsSeparator)[]
        {
            ("cut", false), ("copy", false), ("paste", false), ("", true), ("selectAll", false), ("", true), ("print", false),
        };
        Assert.Equal(3, SearchBrowserHost.FindSearchSelectionInsertIndex(editableSelectionMenu));

        var copyOnlyMenu = new (string Name, bool IsSeparator)[]
        {
            ("copy", false),
        };
        Assert.Equal(1, SearchBrowserHost.FindSearchSelectionInsertIndex(copyOnlyMenu));

        var printOnlyMenu = new (string Name, bool IsSeparator)[]
        {
            ("other", false), ("print", false),
        };
        Assert.Equal(1, SearchBrowserHost.FindSearchSelectionInsertIndex(printOnlyMenu));

        Assert.Equal(0, SearchBrowserHost.FindSearchSelectionInsertIndex([("other", false)]));
        Assert.Equal(0, SearchBrowserHost.FindSearchSelectionInsertIndex([]));
    }

    [Fact]
    public void Context_menu_pruning_removes_blocked_items_and_orphaned_separators()
    {
        var pageMenu = new (string Name, bool IsSeparator)[]
        {
            ("back", false), ("reload", false), ("other", true), ("saveAs", false), ("print", false), ("other", true), ("moreTools", false),
        };
        Assert.Equal([6, 5], SearchBrowserHost.FindContextMenuIndicesToRemove(pageMenu));

        var linkMenu = new (string Name, bool IsSeparator)[]
        {
            ("openLinkInNewWindow", false), ("other", true), ("copyLinkLocation", false), ("other", true), ("moreTools", false), ("other", true), ("otherAction", false),
        };
        Assert.Equal([5, 4, 1, 0], SearchBrowserHost.FindContextMenuIndicesToRemove(linkMenu));

        var cleanMenu = new (string Name, bool IsSeparator)[]
        {
            ("copy", false), ("other", true), ("print", false),
        };
        Assert.Empty(SearchBrowserHost.FindContextMenuIndicesToRemove(cleanMenu));
    }

    [Fact]
    public void Ctrl_shift_c_copies_current_page_url_without_conflicting_with_ctrl_c()
    {
        var copied = new List<string>();
        var toasts = new List<ToastNotification>();
        var clipboard = new ClipboardCopyService(copied.Add, toasts.Add, TestUiStrings.English);
        var dispatcher = new TestStaDispatcher();
        using var host = CreateHost(dispatcher, clipboardCopy: clipboard);

        Assert.False(host.HandleCopyPageUrlShortcut(
            Key.C, ModifierKeys.Control, isRepeat: false, "https://example.com/page"));
        Assert.Empty(copied);

        Assert.True(host.HandleCopyPageUrlShortcut(
            Key.C, ModifierKeys.Control | ModifierKeys.Shift, isRepeat: false, "https://example.com/page"));
        Assert.Equal(["https://example.com/page"], copied);
        var toast = Assert.Single(toasts);
        Assert.Equal(ToastTone.Success, toast.Tone);
        Assert.Contains("https://example.com/page", toast.Message);

        Assert.True(host.HandleCopyPageUrlShortcut(
            Key.C, ModifierKeys.Control | ModifierKeys.Shift, isRepeat: true, "https://example.com/page"));
        Assert.Single(copied);

        Assert.True(host.HandleCopyPageUrlShortcut(
            Key.C, ModifierKeys.Control | ModifierKeys.Shift, isRepeat: false, "about:blank"));
        Assert.Single(copied);
    }

    private static SearchBrowserHost CreateHost(
        TestStaDispatcher dispatcher,
        Func<Task<CoreWebView2Environment>>? createEnvironment = null,
        TimeSpan? shutdownTimeout = null,
        Action? viewCreated = null,
        ClipboardCopyService? clipboardCopy = null)
    {
        var directory = Path.Combine(
            TestOutputPaths.TempDirectory,
            "CircleToSearch.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return new SearchBrowserHost(
            new AppPaths().ExtensionArchivePath,
            new AppPaths().CosmeticFiltersPath,
            Path.Combine(directory, "Profile"),
            new PluginLog(directory),
            () => dispatcher,
            createEnvironment ?? (() => throw new InvalidOperationException("This test must not initialize a browser.")),
            (_, _, _) =>
            {
                viewCreated?.Invoke();
                throw new InvalidOperationException("This test must not create a view.");
            },
            shutdownTimeout,
            TestUiStrings.English,
            clipboardCopy);
    }
}
