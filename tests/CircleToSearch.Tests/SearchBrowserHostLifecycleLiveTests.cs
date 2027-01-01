using Microsoft.Extensions.Time.Testing;
using System.Windows.Threading;
using CircleToSearch.Capture;
using CircleToSearch.Interop;
using CircleToSearch.Search;
using CircleToSearch.Search.Browser;
using CircleToSearch.Ui;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace CircleToSearch.Tests;

public sealed class SearchBrowserHostLifecycleLiveTests
{
    [SkippableTheory]
    [Trait("Category", "Live")]
    [InlineData("document.querySelector('a').click()", true)]
    [InlineData("window.open('/target.html', '_blank')", true)]
    [InlineData("window.open('about:blank', '_blank')", false)]
    [InlineData("window.open('javascript:alert(1)', '_blank')", false)]
    public async Task Popup_requests_stay_in_the_configured_browser(string script, bool navigates)
    {
        TestSwitches.Require("CTS_WEBVIEW2_LIVE");
        var directory = Path.Combine(TestOutputPaths.TempDirectory,
            "CircleFlow.PopupLinks", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "index.html"),
            "<!doctype html><a href='/target.html' target='_blank' rel='noopener'>Open</a>");
        await File.WriteAllTextAsync(Path.Combine(directory, "target.html"),
            "<!doctype html><body style='margin:0'><div style='height:3000px'>Target</div></body>");
        var (host, dispatcher, views) = CreateHost();
        await using (host)
        {
            Assert.Equal(SearchBrowserShowStatus.Shown, (await host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(new ImmediateOperation(), null),
                CancellationToken.None)).Status);
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Assert.True(dispatcher.TryPost(async () =>
            {
                try
                {
                    var view = Assert.Single(views);
                    var grid = Assert.IsType<System.Windows.Controls.Grid>(view.Window.Content);
                    var core = grid.Children.OfType<WebView2>().Single().CoreWebView2;
                    core.SetVirtualHostNameToFolderMapping("popup.test", directory,
                        CoreWebView2HostResourceAccessKind.DenyCors);
                    async Task Navigate(Action start)
                    {
                        var finished = new TaskCompletionSource<bool>(
                            TaskCreationOptions.RunContinuationsAsynchronously);
                        void OnCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
                            => finished.TrySetResult(args.IsSuccess);
                        core.NavigationCompleted += OnCompleted;
                        try
                        {
                            start();
                            Assert.True(await finished.Task.WaitAsync(TimeSpan.FromSeconds(10)));
                        }
                        finally { core.NavigationCompleted -= OnCompleted; }
                    }

                    await Navigate(() => core.Navigate("https://popup.test/index.html"));
                    var popupHandled = new TaskCompletionSource<bool>(
                        TaskCreationOptions.RunContinuationsAsynchronously);
                    void OnPopup(object? sender, CoreWebView2NewWindowRequestedEventArgs args)
                        => popupHandled.TrySetResult(args.Handled && args.NewWindow is null);
                    core.NewWindowRequested += OnPopup;
                    try
                    {
                        if (navigates)
                            await Navigate(() => _ = core.ExecuteScriptAsync(script));
                        else
                            await core.ExecuteScriptAsync(script);
                        Assert.True(await popupHandled.Task.WaitAsync(TimeSpan.FromSeconds(10)));
                        Assert.Equal(navigates ? "https://popup.test/target.html" : "https://popup.test/index.html",
                            core.Source);
                        Assert.False(view.IsClosed);
                        Assert.Single(views);
                        Assert.Equal("true", await core.ExecuteScriptAsync(
                            "document.querySelector('[data-circle-flow-scrollbar=overlay]') !== null"));
                        if (navigates)
                        {
                            Assert.Equal("true", await core.ExecuteScriptAsync(
                                "window.innerWidth === document.documentElement.clientWidth"));
                            Assert.Equal("true", await core.ExecuteScriptAsync(
                                "window.scrollTo(0, 500); window.scrollY > 0"));
                            Assert.True(core.CanGoBack);
                            await Navigate(core.GoBack);
                            Assert.Equal("https://popup.test/index.html", core.Source);
                        }
                    }
                    finally { core.NewWindowRequested -= OnPopup; }
                    completion.SetResult();
                }
                catch (Exception exception) { completion.SetException(exception); }
            }));
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(45));
        }
    }

    [SkippableFact]
    [Trait("Category", "Live")]
    public async Task Context_menu_hides_more_tools_and_shows_selection_search()
    {
        TestSwitches.Require("CTS_WEBVIEW2_LIVE");
        var directory = Path.Combine(TestOutputPaths.TempDirectory,
            "CircleFlow.ContextMenu", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "index.html"),
            "<!doctype html><body style='margin:0;padding:24px'><p id='t' style='font-size:24px'>Hello CircleFlow</p></body>");
        var copiedUrl = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clipboard = new ClipboardCopyService(text => copiedUrl.TrySetResult(text), _ => { }, TestUiStrings.English);
        var urlBuilder = new TextSearchUrlBuilder();
        var (host, dispatcher, views) = CreateHost(
            clipboardCopy: clipboard,
            createSelectionSearch: selection => SearchBrowserHost.TryCreateSelectionSearch(
                selection, SearchProviderIds.GoogleLens, TextSearchEngines.MatchImageSearch, urlBuilder, TestUiStrings.English));
        await using (host)
        {
            Assert.Equal(SearchBrowserShowStatus.Shown, (await host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(new ImmediateOperation(), null),
                CancellationToken.None)).Status);
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Assert.True(dispatcher.TryPost(async () =>
            {
                try
                {
                    var view = Assert.Single(views);
                    var grid = Assert.IsType<System.Windows.Controls.Grid>(view.Window.Content);
                    var core = grid.Children.OfType<WebView2>().Single().CoreWebView2;
                    core.SetVirtualHostNameToFolderMapping("menu.test", directory,
                        CoreWebView2HostResourceAccessKind.DenyCors);
                    var navDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    void OnNavCompleted(object? s, CoreWebView2NavigationCompletedEventArgs e) =>
                        navDone.TrySetResult(e.IsSuccess);
                    core.NavigationCompleted += OnNavCompleted;
                    try
                    {
                        core.Navigate("https://menu.test/index.html");
                        Assert.True(await navDone.Task.WaitAsync(TimeSpan.FromSeconds(10)));
                    }
                    finally { core.NavigationCompleted -= OnNavCompleted; }

                    async Task<(string Name, CoreWebView2ContextMenuItemKind Kind, string Label)[]> CaptureMenuAsync(
                        int x, int y, string? selectLabel = null)
                    {
                        var seen = new TaskCompletionSource<(string, CoreWebView2ContextMenuItemKind, string)[]>(
                            TaskCreationOptions.RunContinuationsAsynchronously);
                        void OnMenu(object? s, CoreWebView2ContextMenuRequestedEventArgs args)
                        {
                            var snapshot = args.MenuItems
                                .Select(item => (item.Name, item.Kind, item.Label))
                                .ToArray();
                            if (selectLabel is not null)
                            {
                                var target = args.MenuItems.FirstOrDefault(item => item.Label == selectLabel);
                                if (target is not null) args.SelectedCommandId = target.CommandId;
                            }
                            args.Handled = true;
                            seen.TrySetResult(snapshot);
                        }
                        core.ContextMenuRequested += OnMenu;
                        try
                        {
                            await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                                $"{{\"type\":\"mousePressed\",\"x\":{x},\"y\":{y},\"button\":\"right\",\"clickCount\":1}}");
                            await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                                $"{{\"type\":\"mouseReleased\",\"x\":{x},\"y\":{y},\"button\":\"right\",\"clickCount\":1}}");
                            return await seen.Task.WaitAsync(TimeSpan.FromSeconds(5));
                        }
                        finally { core.ContextMenuRequested -= OnMenu; }
                    }

                    var pageItems = await CaptureMenuAsync(10, 10, TestUiStrings.English.BrowserCopyPageUrl);
                    Assert.DoesNotContain(pageItems, item => item.Name == "moreTools");
                    Assert.NotEqual(CoreWebView2ContextMenuItemKind.Separator, pageItems[^1].Kind);
                    Assert.Contains(pageItems, item => item.Label == TestUiStrings.English.BrowserCopyPageUrl);
                    Assert.Equal("https://menu.test/index.html", await copiedUrl.Task.WaitAsync(TimeSpan.FromSeconds(5)));

                    await core.ExecuteScriptAsync(
                        "const r = document.createRange(); r.selectNodeContents(document.getElementById('t')); const s = getSelection(); s.removeAllRanges(); s.addRange(r);");
                    var navigatedUrl = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                    void OnNavigationStarting(object? s, CoreWebView2NavigationStartingEventArgs e)
                    {
                        e.Cancel = true;
                        navigatedUrl.TrySetResult(e.Uri);
                    }
                    core.NavigationStarting += OnNavigationStarting;
                    try
                    {
                        var selectionItems = await CaptureMenuAsync(40, 40, "Search with Google");
                        Assert.DoesNotContain(selectionItems, item => item.Name == "moreTools");
                        var searchIndex = Array.FindIndex(selectionItems, item => item.Label == "Search with Google");
                        var printIndex = Array.FindIndex(selectionItems, item => item.Name == "print");
                        Assert.True(searchIndex >= 0);
                        Assert.Equal(printIndex - 1, searchIndex);
                        Assert.Equal(TestUiStrings.English.BrowserCopyPageUrl, selectionItems[^1].Label);
                        Assert.Equal(
                            "https://www.google.com/search?q=Hello%20CircleFlow",
                            await navigatedUrl.Task.WaitAsync(TimeSpan.FromSeconds(5)));
                    }
                    finally { core.NavigationStarting -= OnNavigationStarting; }
                    completion.SetResult();
                }
                catch (Exception ex) { completion.SetException(ex); }
            }));
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
    }

    [SkippableFact]
    [Trait("Category", "Live")]
    public async Task Successful_shows_reuse_view_until_close()
    {
        TestSwitches.Require("CTS_WEBVIEW2_LIVE");
        var (host, dispatcher, views) = CreateHost();
        await using (host)
        {
            var prepared = PreparedVisualSearch.ForBrowserOperation(
                new ImmediateOperation(), null);
            Assert.Equal(SearchBrowserShowStatus.Shown, (await host.ShowAsync(
                Descriptor(), prepared, CancellationToken.None)).Status);
            Assert.Equal(SearchBrowserShowStatus.Shown, (await host.ShowAsync(
                Descriptor(), prepared, CancellationToken.None)).Status);
            Assert.Single(views);

            dispatcher.Send(() => views[0].Window.Close());
            Assert.True(views[0].IsClosed);
            Assert.Equal(SearchBrowserShowStatus.Shown, (await host.ShowAsync(
                Descriptor(), prepared, CancellationToken.None)).Status);
            Assert.Equal(2, views.Count);
            await host.StopAsync();
        }
    }

    [SkippableFact]
    [Trait("Category", "Live")]
    public async Task Idle_browser_gets_a_new_thread_and_environment()
    {
        TestSwitches.Require("CTS_WEBVIEW2_LIVE");
        var time = new FakeTimeProvider();
        var environments = 0;
        var (host, _, views) = CreateHost(
            environmentCreating: () => Interlocked.Increment(ref environments), time: time);
        await using (host)
        {
            var reveal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var operation = new HeldOperation();
            var hidden = host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(operation, null, reveal.Task), CancellationToken.None);
            await operation.Entered.WaitAsync(TimeSpan.FromSeconds(20));
            var first = views[0].Window.Dispatcher;

            time.Advance(RenewableStaThread.IdleTimeout);
            operation.Release();
            reveal.SetResult();
            Assert.Equal(SearchBrowserShowStatus.Shown, (await hidden).Status);

            time.Advance(RenewableStaThread.IdleTimeout);
            await first.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            Assert.False(first.HasShutdownStarted);

            first.Invoke(views[0].Window.Close);
            time.Advance(RenewableStaThread.IdleTimeout);
            Assert.True(SpinWait.SpinUntil(() => first.HasShutdownFinished, TimeSpan.FromSeconds(5)));

            Assert.Equal(SearchBrowserShowStatus.Shown, (await host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(new ImmediateOperation(), null),
                CancellationToken.None)).Status);
            Assert.NotSame(first, views[1].Window.Dispatcher);
            Assert.Equal(2, environments);
        }
    }

    [SkippableFact]
    [Trait("Category", "Live")]
    public async Task Close_cancels_operation_and_stop_waits_for_its_ui_path()
    {
        TestSwitches.Require("CTS_WEBVIEW2_LIVE");
        var (host, dispatcher, views) = CreateHost();
        await using (host)
        {
            var operation = new HeldOperation();
            var show = host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(operation, null),
                CancellationToken.None);
            await operation.Entered.WaitAsync(TimeSpan.FromSeconds(20));
            dispatcher.Send(() => views[0].Window.Close());
            var stop = host.StopAsync();
            Assert.False(stop.IsCompleted);
            operation.Release();
            Assert.Equal(SearchBrowserShowStatus.Canceled, (await show).Status);
            await stop;
        }
    }

    [SkippableFact]
    [Trait("Category", "Live")]
    public async Task Factory_failure_allows_retry_and_stop()
    {
        TestSwitches.Require("CTS_WEBVIEW2_LIVE");
        var attempts = 0;
        var (host, _, views) = CreateHost(() => ++attempts == 1);
        await using (host)
        {
            var prepared = PreparedVisualSearch.ForBrowserOperation(
                new ImmediateOperation(), null);
            Assert.Equal(SearchBrowserShowStatus.InitializationFailed, (await host.ShowAsync(
                Descriptor(), prepared, CancellationToken.None)).Status);
            Assert.Empty(views);
            Assert.Equal(SearchBrowserShowStatus.Shown, (await host.ShowAsync(
                Descriptor(), prepared, CancellationToken.None)).Status);
            Assert.Single(views);
            await host.StopAsync();
        }
    }

    [SkippableFact]
    [Trait("Category", "Live")]
    public async Task Close_during_entrance_skips_browser_initialization_and_operation()
    {
        TestSwitches.Require("CTS_WEBVIEW2_LIVE");
        var (host, _, views) = CreateHost(closeDuringEntrance: true);
        await using (host)
        {
            var operation = new CountingOperation();
            var result = await host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(operation, null),
                CancellationToken.None);
            Assert.Equal(SearchBrowserShowStatus.Canceled, result.Status);
            Assert.Single(views);
            Assert.True(views[0].IsClosed);
            Assert.Equal(0, operation.Calls);
            await host.StopAsync();
        }
    }

    [SkippableFact]
    [Trait("Category", "Live")]
    public async Task Background_show_runs_hidden_and_activates_only_after_reveal()
    {
        TestSwitches.Require("CTS_WEBVIEW2_LIVE");
        var (host, dispatcher, views) = CreateHost();
        await using (host)
        {
            var reveal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var operation = new HeldOperation();
            var show = host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(operation, null, revealAfter: reveal.Task),
                CancellationToken.None);
            await operation.Entered.WaitAsync(TimeSpan.FromSeconds(20));
            var view = Assert.Single(views);
            Assert.False(ShowActivated(dispatcher, view));

            reveal.SetResult();
            Assert.True(SpinWait.SpinUntil(() => ShowActivated(dispatcher, view), TimeSpan.FromSeconds(5)));
            operation.Release();
            Assert.Equal(SearchBrowserShowStatus.Shown, (await show).Status);
            Assert.False(view.IsClosed);
            await host.StopAsync();
        }
    }

    [SkippableFact]
    [Trait("Category", "Live")]
    public async Task Canceled_background_show_closes_only_its_hidden_window()
    {
        TestSwitches.Require("CTS_WEBVIEW2_LIVE");
        var (host, _, views) = CreateHost();
        await using (host)
        {
            using var cancellation = new CancellationTokenSource();
            var operation = new CancelableOperation();
            var show = host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(operation, null,
                    revealAfter: new TaskCompletionSource().Task),
                cancellation.Token);
            await operation.Entered.WaitAsync(TimeSpan.FromSeconds(20));
            cancellation.Cancel();

            Assert.Equal(SearchBrowserShowStatus.Canceled, (await show).Status);
            Assert.True(Assert.Single(views).IsClosed);
            await host.StopAsync();
        }
    }

    [SkippableFact]
    [Trait("Category", "Live")]
    public async Task Background_show_that_succeeds_before_reveal_is_shown_once_revealed()
    {
        TestSwitches.Require("CTS_WEBVIEW2_LIVE");
        var (host, dispatcher, views) = CreateHost();
        await using (host)
        {
            var reveal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var operation = new CountingOperation();
            var show = host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(operation, null, revealAfter: reveal.Task),
                CancellationToken.None);
            Assert.True(SpinWait.SpinUntil(() => operation.Calls == 1, TimeSpan.FromSeconds(20)));
            await Task.Delay(300);
            var view = Assert.Single(views);
            Assert.False(show.IsCompleted);
            Assert.False(ShowActivated(dispatcher, view));

            reveal.SetResult();
            Assert.Equal(SearchBrowserShowStatus.Shown, (await show).Status);
            Assert.True(ShowActivated(dispatcher, view));
            Assert.False(view.IsClosed);
            await host.StopAsync();
        }
    }

    [SkippableFact]
    [Trait("Category", "Live")]
    public async Task New_show_replaces_a_background_show_that_was_never_revealed()
    {
        TestSwitches.Require("CTS_WEBVIEW2_LIVE");
        var (host, _, views) = CreateHost();
        await using (host)
        {
            var hiddenOperation = new CancelableOperation();
            var hidden = host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(hiddenOperation, null,
                    revealAfter: new TaskCompletionSource().Task),
                CancellationToken.None);
            await hiddenOperation.Entered.WaitAsync(TimeSpan.FromSeconds(20));

            var shown = await host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(new ImmediateOperation(), null),
                CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

            Assert.Equal(SearchBrowserShowStatus.Canceled, (await hidden).Status);
            Assert.Equal(SearchBrowserShowStatus.Shown, shown.Status);
            Assert.Equal(2, views.Count);
            Assert.True(views[0].IsClosed);
            Assert.False(views[1].IsClosed);
            await host.StopAsync();
        }
    }

    [SkippableTheory]
    [Trait("Category", "Live")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Background_show_leaves_an_open_results_window_alone_until_reveal(bool submit)
    {
        TestSwitches.Require("CTS_WEBVIEW2_LIVE");
        var (host, _, views) = CreateHost();
        await using (host)
        {
            Assert.Equal(SearchBrowserShowStatus.Shown, (await host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(new ImmediateOperation(), null),
                CancellationToken.None)).Status);
            using var cancellation = new CancellationTokenSource();
            var reveal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var operation = new CountingOperation();
            var show = host.ShowAsync(Descriptor(),
                PreparedVisualSearch.ForBrowserOperation(operation, null, revealAfter: reveal.Task),
                cancellation.Token);
            await Task.Delay(500);
            Assert.Equal(0, operation.Calls);

            if (submit) reveal.SetResult();
            else cancellation.Cancel();

            Assert.Equal(submit ? SearchBrowserShowStatus.Shown : SearchBrowserShowStatus.Canceled,
                (await show).Status);
            Assert.Equal(submit ? 1 : 0, operation.Calls);
            Assert.False(Assert.Single(views).IsClosed);
            await host.StopAsync();
        }
    }

    private static bool ShowActivated(StaDispatcher dispatcher, SearchBrowserWindowView view)
    {
        var activated = false;
        dispatcher.Send(() => activated = view.Window.ShowActivated);
        return activated;
    }

    private static SearchProviderDescriptor Descriptor() => new("test", "Test");

    private static (SearchBrowserHost Host, StaDispatcher Dispatcher, List<SearchBrowserWindowView> Views)
        CreateHost(
            Func<bool>? failFactory = null,
            bool closeDuringEntrance = false,
            ClipboardCopyService? clipboardCopy = null,
            Func<string?, SearchBrowserHost.BrowserSelectionSearch?>? createSelectionSearch = null,
            Action? environmentCreating = null,
            TimeProvider? time = null)
    {
        var paths = new AppPaths(Path.Combine(
            TestOutputPaths.TempDirectory, "CircleFlow.HostLifecycle", Guid.NewGuid().ToString("N")));
        AppDataDirectory.Initialize(paths);
        var dispatcher = new StaDispatcher(CompositionRoot.SearchBrowserThreadName);
        var first = dispatcher;
        var views = new List<SearchBrowserWindowView>();
        var environments = new WebViewEnvironmentFactory(
            paths, TestUiStrings.English, new TestPluginNotifier());
        var host = new SearchBrowserHost(
            new AppPaths().ExtensionArchivePath,
            new AppPaths().CosmeticFiltersPath,
            paths.SearchProfileDirectory,
            new PluginLog(paths.LogsDirectory),
            () => Interlocked.Exchange(ref first, null) ?? new StaDispatcher(CompositionRoot.SearchBrowserThreadName),
            () =>
            {
                environmentCreating?.Invoke();
                return environments.CreateAsync(paths.SearchProfileDirectory, enableExtensions: true);
            },
            (content, anchor, lightTheme) =>
            {
                if (failFactory?.Invoke() == true) throw new InvalidOperationException("Factory failed.");
                var view = closeDuringEntrance
                    ? new SearchBrowserWindowView(
                        TestUiStrings.English, content, lightTheme,
                        window => new BottomResultsPanel(window, anchor, animationsEnabled: true))
                    : CompositionRoot.CreateSearchBrowserWindowView(
                        TestUiStrings.English, content, anchor, lightTheme);
                if (closeDuringEntrance)
                    view.Window.Loaded += (_, _) =>
                        view.Window.Dispatcher.BeginInvoke(() => view.Window.Close());
                views.Add(view);
                return view;
            },
            strings: TestUiStrings.English,
            clipboardCopy: clipboardCopy,
            createSelectionSearch: createSelectionSearch,
            time: time);
        return (host, dispatcher, views);
    }

    private sealed class ImmediateOperation : IVisualSearchBrowserOperation
    {
        public Task<VisualSearchBrowserOperationStatus> ExecuteAsync(
            IVisualSearchBrowserSession session, CancellationToken cancel) =>
            Task.FromResult(VisualSearchBrowserOperationStatus.Succeeded);
    }

    private sealed class HeldOperation : IVisualSearchBrowserOperation
    {
        private readonly TaskCompletionSource<VisualSearchBrowserOperationStatus> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _entered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Entered => _entered.Task;

        public Task<VisualSearchBrowserOperationStatus> ExecuteAsync(
            IVisualSearchBrowserSession session, CancellationToken cancel)
        {
            _entered.TrySetResult();
            return _completion.Task;
        }

        internal void Release() => _completion.TrySetResult(VisualSearchBrowserOperationStatus.Succeeded);
    }

    private sealed class CancelableOperation : IVisualSearchBrowserOperation
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Entered => _entered.Task;

        public async Task<VisualSearchBrowserOperationStatus> ExecuteAsync(
            IVisualSearchBrowserSession session, CancellationToken cancel)
        {
            _entered.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, cancel); }
            catch (OperationCanceledException) { }
            return VisualSearchBrowserOperationStatus.Canceled;
        }
    }

    private sealed class CountingOperation : IVisualSearchBrowserOperation
    {
        internal int Calls { get; private set; }

        public Task<VisualSearchBrowserOperationStatus> ExecuteAsync(
            IVisualSearchBrowserSession session, CancellationToken cancel)
        {
            Calls++;
            return Task.FromResult(VisualSearchBrowserOperationStatus.Succeeded);
        }
    }
}
