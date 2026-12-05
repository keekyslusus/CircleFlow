using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CircleToSearch.Capture;
using CircleToSearch.Capture.OverlayInteractions;
using CircleToSearch.TextRecognition;
using Xunit;
using GdiRectangle = System.Drawing.Rectangle;
using GdiSize = System.Drawing.Size;

namespace CircleToSearch.Tests;

public sealed class OverlayImageTextCoordinatorTests
{
    [Fact]
    public void Rapid_language_changes_start_only_the_last_effective_language_after_debounce()
    {
        Assert.Null(RunOnSta(() =>
        {
            var source = Source(100, 40);
            var visual = OverlayVisualFactory.CreateRoot(
                source, new Size(100, 40), 0, false, TestUiStrings.English);
            var lasso = new SelectionOverlayController(
                visual.Selection, visual.Root, new GdiRectangle(0, 0, 100, 40), 1, 0, 12,
                false, () => true, (_, _) => true, () => { }, _ => { }, () => { }, () => { },
                subscribeInput: false);
            var text = new TextSelectionOverlayController(
                visual.TextSelection, visual.Root, visual.Selection.InputSurface,
                new OverlayCoordinateMapper(1, false, new GdiSize(100, 40)),
                new OcrTextHitTester(),
                new ClipboardCopyService(_ => { }, _ => { }, TestUiStrings.English),
                () => "google-lens", _ => { }, TestUiStrings.English, false);
            var pointer = new PointerGestureRouter(
                visual.Selection, visual.Root, lasso, text,
                () => true, (_, _) => true, _ => new Point(20, 20));
            var recognizer = new GestureObservingRecognizer(() => pointer.ActiveGesture);
            var ocr = new OcrOverlayController(source, visual.Root.Dispatcher, recognizer,
                "en-US", _ => { });
            var clock = DateTime.UtcNow;
            var scheduled = new List<Action>();
            try
            {
                using var coordinator = new OverlayImageTextCoordinator(
                    pointer, text, ocr, null, TestUiStrings.English, "en-US",
                    source, new OcrLanguageCatalog([
                        new("en-US", "English"), new("ru-RU", "Russian"), new("de-DE", "German")]),
                    now: () => clock,
                    scheduleDelay: (_, callback) => scheduled.Add(callback));
                coordinator.Start();
                Assert.Equal(["en-US"], recognizer.Languages);
                coordinator.OnInputLanguageChanged("ru-RU");
                clock += TimeSpan.FromMilliseconds(100);
                coordinator.OnInputLanguageChanged("de-DE");
                clock += TimeSpan.FromMilliseconds(50);
                coordinator.OnInputLanguageChanged("de-AT");
                Assert.Equal(2, scheduled.Count);
                Assert.Equal(["en-US"], recognizer.Languages);
                clock += TimeSpan.FromMilliseconds(300);
                foreach (var callback in scheduled) callback();
                Assert.Equal(["en-US", "de-DE"], recognizer.Languages);
            }
            finally
            {
                ocr.Dispose();
                pointer.Dispose();
                text.Dispose();
                lasso.Dispose();
                visual.TranslationAction.LoadingIndicator.Dispose();
                visual.Music.LoadingIndicator.Dispose();
                visual.Music.Waveform.Dispose();
                visual.Bottom.LayoutTransitions.Dispose();
                visual.Effects.SceneRipples.Dispose();
            }
        }));
    }

    [Fact]
    public void Deferred_layout_switch_reaches_ocr_only_when_applied_with_a_new_layout()
    {
        Assert.Null(RunOnSta(() =>
        {
            var source = Source(100, 40);
            var visual = OverlayVisualFactory.CreateRoot(
                source, new Size(100, 40), 0, false, TestUiStrings.English);
            var lasso = new SelectionOverlayController(
                visual.Selection, visual.Root, new GdiRectangle(0, 0, 100, 40), 1, 0, 12,
                false, () => true, (_, _) => true, () => { }, _ => { }, () => { }, () => { },
                subscribeInput: false);
            var text = new TextSelectionOverlayController(
                visual.TextSelection, visual.Root, visual.Selection.InputSurface,
                new OverlayCoordinateMapper(1, false, new GdiSize(100, 40)),
                new OcrTextHitTester(),
                new ClipboardCopyService(_ => { }, _ => { }, TestUiStrings.English),
                () => "google-lens", _ => { }, TestUiStrings.English, false);
            var pointer = new PointerGestureRouter(
                visual.Selection, visual.Root, lasso, text,
                () => true, (_, _) => true, _ => new Point(20, 20));
            var recognizer = new GestureObservingRecognizer(() => pointer.ActiveGesture);
            var ocr = new OcrOverlayController(source, visual.Root.Dispatcher, recognizer,
                "en-US", _ => { });
            var clock = DateTime.UtcNow;
            var scheduled = new List<Action>();
            try
            {
                using var coordinator = new OverlayImageTextCoordinator(
                    pointer, text, ocr, null, TestUiStrings.English, "en-US",
                    source, new OcrLanguageCatalog([new("en-US", "English"), new("ru-RU", "Russian")]),
                    now: () => clock,
                    scheduleDelay: (_, callback) => scheduled.Add(callback));
                coordinator.Start();

                coordinator.DeferInputLanguageChanges();
                coordinator.OnInputLanguageChanged("ru-RU");
                coordinator.OnInputLanguageChanged("en-US");
                coordinator.ApplyDeferredInputLanguage();
                Assert.Empty(scheduled);

                coordinator.DeferInputLanguageChanges();
                coordinator.OnInputLanguageChanged("ru-RU");
                Assert.Empty(scheduled);
                Assert.Equal(["en-US"], recognizer.Languages);
                coordinator.ApplyDeferredInputLanguage();
                clock += TimeSpan.FromMilliseconds(300);
                Assert.Single(scheduled).Invoke();
                Assert.Equal(["en-US", "ru-RU"], recognizer.Languages);

                coordinator.DeferInputLanguageChanges();
                coordinator.OnInputLanguageChanged("en-US");
                Assert.Single(scheduled);
                Assert.Equal(["en-US", "ru-RU"], recognizer.Languages);
            }
            finally
            {
                ocr.Dispose();
                pointer.Dispose();
                text.Dispose();
                lasso.Dispose();
                visual.TranslationAction.LoadingIndicator.Dispose();
                visual.Music.LoadingIndicator.Dispose();
                visual.Music.Waveform.Dispose();
                visual.Bottom.LayoutTransitions.Dispose();
                visual.Effects.SceneRipples.Dispose();
            }
        }));
    }

    [Fact]
    public void Language_independent_recognition_ignores_missing_ocr_languages_and_layout_switches()
    {
        Assert.Null(RunOnSta(() =>
        {
            var source = Source(100, 40);
            var visual = OverlayVisualFactory.CreateRoot(
                source, new Size(100, 40), 0, false, TestUiStrings.English);
            var lasso = new SelectionOverlayController(
                visual.Selection, visual.Root, new GdiRectangle(0, 0, 100, 40), 1, 0, 12,
                false, () => true, (_, _) => true, () => { }, _ => { }, () => { }, () => { },
                subscribeInput: false);
            var text = new TextSelectionOverlayController(
                visual.TextSelection, visual.Root, visual.Selection.InputSurface,
                new OverlayCoordinateMapper(1, false, new GdiSize(100, 40)),
                new OcrTextHitTester(),
                new ClipboardCopyService(_ => { }, _ => { }, TestUiStrings.English),
                () => "google-lens", _ => { }, TestUiStrings.English, false);
            var pointer = new PointerGestureRouter(
                visual.Selection, visual.Root, lasso, text,
                () => true, (_, _) => true, _ => new Point(20, 20));
            var recognizer = new GestureObservingRecognizer(() => pointer.ActiveGesture);
            var ocr = new OcrOverlayController(source, visual.Root.Dispatcher, recognizer, null, _ => { });
            var scheduled = new List<Action>();
            try
            {
                using var coordinator = new OverlayImageTextCoordinator(
                    pointer, text, ocr, null, TestUiStrings.English, "ja-JP",
                    source, new OcrLanguageCatalog([new("en-US", "English"), new("ru-RU", "Russian")]),
                    scheduleDelay: (_, callback) => scheduled.Add(callback),
                    languageIndependent: true);
                coordinator.Start();
                Assert.Equal([null], recognizer.Languages);

                coordinator.OnInputLanguageChanged("ru-RU");
                coordinator.OnInputLanguageChanged("en-US");
                Assert.Empty(scheduled);
                Assert.Equal([null], recognizer.Languages);
            }
            finally
            {
                ocr.Dispose();
                pointer.Dispose();
                text.Dispose();
                lasso.Dispose();
                visual.TranslationAction.LoadingIndicator.Dispose();
                visual.Music.LoadingIndicator.Dispose();
                visual.Music.Waveform.Dispose();
                visual.Bottom.LayoutTransitions.Dispose();
                visual.Effects.SceneRipples.Dispose();
            }
        }));
    }

    [Fact]
    public void Image_change_cancels_active_gesture_before_restarting_ocr()
    {
        var failure = RunOnSta(() =>
        {
            var source = Source(100, 40);
            var translated = Source(100, 40);
            var visual = OverlayVisualFactory.CreateRoot(
                source, new Size(100, 40), 0, false, TestUiStrings.English);
            using var actionTray = new ActionTrayOverlayController(visual.Actions, visual.Bottom.Root);
            var lasso = new SelectionOverlayController(
                visual.Selection,
                visual.Root,
                new GdiRectangle(0, 0, 100, 40),
                1,
                0,
                12,
                false,
                () => true,
                (_, _) => true,
                actionTray.HideForSelection,
                _ => { },
                () => { },
                () => { },
                subscribeInput: false);
            var text = new TextSelectionOverlayController(
                visual.TextSelection,
                visual.Root,
                visual.Selection.InputSurface,
                new OverlayCoordinateMapper(1, false, new GdiSize(100, 40)),
                new OcrTextHitTester(),
                new ClipboardCopyService(_ => { }, _ => { }, TestUiStrings.English),
                () => "google-lens",
                _ => { },
                TestUiStrings.English,
                false);
            var pointer = new PointerGestureRouter(
                visual.Selection,
                visual.Root,
                lasso,
                text,
                () => true,
                (_, _) => true,
                _ => new Point(20, 20));
            var recognizer = new GestureObservingRecognizer(() => pointer.ActiveGesture);
            var ocr = new OcrOverlayController(
                source,
                visual.Root.Dispatcher,
                recognizer,
                "en-US",
                _ => { });

            try
            {
                visual.Selection.InputSurface.RaiseEvent(new MouseButtonEventArgs(
                    Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseLeftButtonDownEvent,
                    Source = visual.Selection.InputSurface,
                });
                Assert.Equal(ActivePointerGesture.Lasso, pointer.ActiveGesture);
                lasso.Update(new Point(60, 25));
                Assert.False(visual.Selection.SelectionFrame.Data.IsEmpty());
                Assert.False(visual.Actions.Tray.IsHitTestVisible);

                using var coordinator = new OverlayImageTextCoordinator(
                    pointer,
                    text,
                    ocr,
                    null,
                    TestUiStrings.English,
                    "en-US",
                    restoreActionTray: actionTray.Restore);
                coordinator.OnImageChanged(translated, "ru-RU");

                Assert.Equal(ActivePointerGesture.None, pointer.ActiveGesture);
                Assert.True(visual.Selection.SelectionFrame.Data.IsEmpty());
                Assert.Empty(visual.Selection.Halo.Points);
                Assert.Empty(visual.Selection.Accent.Points);
                Assert.True(visual.Actions.Tray.IsHitTestVisible);
                Assert.Equal(ActivePointerGesture.None, recognizer.GestureAtStart);
                Assert.Same(translated, recognizer.Image);
                Assert.Equal("ru-RU", recognizer.Language);

                visual.Selection.InputSurface.RaiseEvent(new MouseButtonEventArgs(
                    Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseLeftButtonDownEvent,
                    Source = visual.Selection.InputSurface,
                });
                lasso.Update(new Point(60, 25));
                coordinator.OnInputLanguageChanged("de-DE");
                Assert.Equal(ActivePointerGesture.None, pointer.ActiveGesture);
                Assert.True(visual.Selection.SelectionFrame.Data.IsEmpty());
                Assert.True(visual.Actions.Tray.IsHitTestVisible);
            }
            finally
            {
                ocr.Dispose();
                pointer.Dispose();
                text.Dispose();
                lasso.Dispose();
                visual.TranslationAction.LoadingIndicator.Dispose();
                visual.Music.LoadingIndicator.Dispose();
                visual.Music.Waveform.Dispose();
                visual.Bottom.LayoutTransitions.Dispose();
                visual.Effects.SceneRipples.Dispose();
            }
        });

        Assert.Null(failure);
    }

    [Fact]
    public void Language_independent_cache_reuses_original_after_layout_switch_and_translation()
    {
        var failure = RunOnSta(() =>
        {
            var original = Source(100, 40);
            var translated = Source(100, 40);
            var visual = OverlayVisualFactory.CreateRoot(original, new Size(100, 40), 0, false, TestUiStrings.English);
            var lasso = new SelectionOverlayController(
                visual.Selection, visual.Root, new System.Drawing.Rectangle(0, 0, 100, 40), 1, 0, 10, false,
                () => true, (_, _) => true, () => { }, _ => { }, () => { }, () => { }, subscribeInput: false);
            var text = new TextSelectionOverlayController(
                visual.TextSelection, visual.Root, visual.Selection.InputSurface,
                new OverlayCoordinateMapper(1, false, new GdiSize(100, 40)), new OcrTextHitTester(),
                new ClipboardCopyService(_ => { }, _ => { }, TestUiStrings.English), () => "google-lens", _ => { },
                TestUiStrings.English, false);
            var pointer = new PointerGestureRouter(
                visual.Selection, visual.Root, lasso, text, () => true, (_, _) => true, _ => new Point(20, 20));
            var calls = new List<BitmapSource>();
            var deliveries = 0;
            DispatcherFrame? waiting = null;
            var targetDeliveries = 0;
            var recognizer = new CountingRecognizer(image => calls.Add(image));
            var ocr = new OcrOverlayController(
                original, visual.Root.Dispatcher, recognizer, "en-US",
                _ =>
                {
                    if (++deliveries >= targetDeliveries && waiting is not null) waiting.Continue = false;
                },
                languageIndependent: true);
            using var coordinator = new OverlayImageTextCoordinator(
                pointer, text, ocr, null, TestUiStrings.English, "en-US", original,
                new CircleToSearch.TextRecognition.OcrLanguageCatalog([new("en-US", "English"), new("ru-RU", "Russian")]),
                languageIndependent: true);

            try
            {
                void WaitFor(int count)
                {
                    if (deliveries >= count) return;
                    targetDeliveries = count;
                    waiting = new DispatcherFrame();
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    timer.Tick += (_, _) => waiting.Continue = false;
                    timer.Start();
                    Dispatcher.PushFrame(waiting);
                    timer.Stop();
                    waiting = null;
                }
                coordinator.Start();
                WaitFor(1);
                coordinator.OnInputLanguageChanged("ru-RU");
                coordinator.OnImageChanged(translated, "ru");
                WaitFor(2);
                coordinator.OnImageChanged(original, null);
                WaitFor(3);

                Assert.Equal(3, deliveries);
                Assert.Equal([original, translated], calls);
            }
            finally
            {
                ocr.Dispose();
                pointer.Dispose();
                text.Dispose();
                lasso.Dispose();
                visual.TranslationAction.LoadingIndicator.Dispose();
                visual.Music.LoadingIndicator.Dispose();
                visual.Music.Waveform.Dispose();
                visual.Bottom.LayoutTransitions.Dispose();
                visual.Effects.SceneRipples.Dispose();
            }
        });

        Assert.Null(failure);
    }

    private sealed class CountingRecognizer(Action<BitmapSource> onRecognize) : IOcrRecognizer
    {
        public Task<OcrRecognitionOutcome> RecognizeAsync(
            BitmapSource source, string? requestedLanguageTag, CancellationToken cancellationToken)
        {
            onRecognize(source);
            return Task.FromResult(OcrRecognitionOutcome.NoText());
        }
    }

    private static BitmapSource Source(int width, int height)
    {
        var stride = width * 4;
        var source = BitmapSource.Create(
            width, height, 96, 96, PixelFormats.Bgra32, null, new byte[stride * height], stride);
        source.Freeze();
        return source;
    }

    private static Exception? RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception exception) { failure = exception; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(10));
        Assert.False(thread.IsAlive, "the STA thread did not finish in time");
        return failure;
    }

    private sealed class GestureObservingRecognizer(
        Func<ActivePointerGesture> activeGesture) : IOcrRecognizer
    {
        internal ActivePointerGesture? GestureAtStart { get; private set; }
        internal BitmapSource? Image { get; private set; }
        internal string? Language { get; private set; }
        internal List<string?> Languages { get; } = [];

        public Task<OcrRecognitionOutcome> RecognizeAsync(
            BitmapSource source,
            string? requestedLanguageTag,
            CancellationToken cancellationToken)
        {
            GestureAtStart = activeGesture();
            Image = source;
            Language = requestedLanguageTag;
            Languages.Add(requestedLanguageTag);
            var completion = new TaskCompletionSource<OcrRecognitionOutcome>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
            return completion.Task;
        }
    }
}
