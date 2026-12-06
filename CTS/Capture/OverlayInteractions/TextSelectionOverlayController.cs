using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using CircleToSearch.Links;
using CircleToSearch.Search;
using CircleToSearch.TextRecognition;
using CircleToSearch.Ui;
using GdiRectangle = System.Drawing.Rectangle;

namespace CircleToSearch.Capture.OverlayInteractions;

internal sealed class TextSelectionOverlayController : IDisposable
{
    private readonly TextSelectionVisual _visual;
    private readonly FrameworkElement _coordinateRoot;
    private readonly FrameworkElement _inputSurface;
    private readonly OverlayCoordinateMapper _mapper;
    private readonly OcrTextHitTester _hitTester;
    private readonly ClipboardCopyService _clipboardCopy;
    private readonly Func<string> _selectedProviderId;
    private readonly Action<IOverlayCommand> _publish;
    private readonly UiStrings _strings;
    private readonly Brush _hoverHighlight;
    private readonly Brush _selectionHighlight;
    private readonly Action<bool>? _textHoverChanged;
    private readonly Func<Rect, Rect> _toViewport;
    private readonly Func<bool> _canInteract;
    private readonly Action<bool>? _selectionActiveChanged;
    private OcrDocument? _fullDocument;
    private OcrDocument? _document;
    private GdiRectangle? _scope;
    private OcrDocument? _gestureDocument;
    private OcrWord? _anchor;
    private OcrWord? _current;
    private OcrWord? _hovered;
    private TextSelectionRange? _selection;
    private ScreenLink? _link;
    private bool _disposed;
    private bool _actionPublished;
    private bool _overText;

    internal TextSelectionOverlayController(
        TextSelectionVisual visual,
        FrameworkElement coordinateRoot,
        FrameworkElement inputSurface,
        OverlayCoordinateMapper mapper,
        OcrTextHitTester hitTester,
        ClipboardCopyService clipboardCopy,
        Func<string> selectedProviderId,
        Action<IOverlayCommand> publish,
        UiStrings strings,
        bool lightTheme,
        Action<bool>? textHoverChanged = null,
        Func<Rect, Rect>? toViewport = null,
        Func<bool>? canInteract = null,
        Action<bool>? selectionActiveChanged = null)
    {
        _visual = visual;
        _coordinateRoot = coordinateRoot;
        _inputSurface = inputSurface;
        _mapper = mapper;
        _hitTester = hitTester;
        _clipboardCopy = clipboardCopy;
        _selectedProviderId = selectedProviderId;
        _publish = publish;
        _strings = strings;
        var textInteraction = PluginPalette.For(lightTheme).TextInteraction;
        _hoverHighlight = OverlayVisualResources.Frozen(textInteraction.Hover);
        _selectionHighlight = OverlayVisualResources.Frozen(textInteraction.Selection);
        _textHoverChanged = textHoverChanged;
        _toViewport = toViewport ?? (rect => rect);
        _canInteract = canInteract ?? (() => true);
        _selectionActiveChanged = selectionActiveChanged;
        _visual.CopyButton.Click += OnCopy;
        _visual.SearchButton.Click += OnSearch;
        _visual.OpenLinkButton.Click += OnOpenLink;
    }

    internal bool HasSelection => _selection is not null;
    internal bool IsActionMenuOpen => _visual.Toolbar.IsOpen;

    internal bool TryHandleShortcut(Key key, ModifierKeys modifiers)
    {
        if (_disposed || _selection is null || !IsActionMenuOpen) return false;
        if (OverlayShortcuts.Copy.Matches(key, modifiers)) return KeyboardShortcut.Press(_visual.CopyButton);
        return OverlayShortcuts.Search.Matches(key, modifiers) && KeyboardShortcut.Press(_visual.SearchButton);
    }

    internal void SetDocument(OcrDocument? document)
    {
        _fullDocument = document;
        _document = ScopeDocument(document, _scope);
        if (document is null)
        {
            EndHover(resetCursor: true);
            Dismiss();
        }
        else
        {
            _hovered = null;
            if (_document is null) SetOverText(false);
            if (_selection is null) _visual.HighlightLayer.Children.Clear();
        }
    }

    internal void SetScope(GdiRectangle? scope)
    {
        if (_scope == scope) return;
        _scope = scope;
        _document = ScopeDocument(_fullDocument, scope);
        EndHover(resetCursor: true);
        if (_selection is not null) Dismiss();
    }

    internal bool IsPointInScope(Point point) =>
        _scope is { } scope && scope.Contains(_mapper.ToPhysical(point, clamp: false));

    internal bool CanBegin(Point point) =>
        !_disposed && _canInteract() && HitTest(_document, point, requireInsideScope: true) is not null;

    internal bool Begin(Point point)
    {
        if (_disposed || !_canInteract()) return false;
        var word = HitTest(_document, point, requireInsideScope: true);
        if (word is null) return false;
        var wasSelected = _selection is not null;
        ClearSelectionState();
        _gestureDocument = _document;
        _anchor = word;
        _current = word;
        RenderRange(TextSelectionRange.Create(_gestureDocument!, word, word), showMenu: false);
        _coordinateRoot.Cursor = Cursors.IBeam;
        _inputSurface.CaptureMouse();
        if (!wasSelected) _selectionActiveChanged?.Invoke(true);
        _publish(new TextSelectionStarted(_selectedProviderId()));
        return true;
    }

    internal void Update(Point point)
    {
        if (_gestureDocument is null || _anchor is null) return;
        var word = HitTest(_gestureDocument, point, requireInsideScope: false);
        if (word is null || ReferenceEquals(word, _current)) return;
        _current = word;
        RenderRange(TextSelectionRange.Create(_gestureDocument, _anchor, word), showMenu: false);
    }

    internal void Complete(Point point)
    {
        if (_gestureDocument is null || _anchor is null) return;
        Update(point);
        var range = TextSelectionRange.Create(_gestureDocument, _anchor, _current ?? _anchor);
        ReleaseCapture();
        _gestureDocument = null;
        _anchor = null;
        _current = null;
        RenderRange(range, showMenu: true);
    }

    internal void Hover(Point point)
    {
        if (_disposed || _gestureDocument is not null || IsActionMenuOpen) return;
        if (!_canInteract())
        {
            EndHover(resetCursor: true);
            return;
        }
        var word = HitTest(_document, point, requireInsideScope: true);
        SetOverText(word is not null);
        var cursor = word is null ? Cursors.Cross : Cursors.IBeam;
        if (!ReferenceEquals(_coordinateRoot.Cursor, cursor)) _coordinateRoot.Cursor = cursor;
        if (ReferenceEquals(word, _hovered)) return;
        _hovered = word;
        if (_selection is null) RenderHighlights(word is null ? [] : [word.BoundsPx], hover: true);
    }

    internal void EndHover(bool resetCursor = false)
    {
        if (_disposed || _gestureDocument is not null) return;
        SetOverText(false);
        if (resetCursor && ReferenceEquals(_coordinateRoot.Cursor, Cursors.IBeam)) _coordinateRoot.Cursor = Cursors.Cross;
        if (_hovered is null) return;
        _hovered = null;
        if (_selection is null) RenderHighlights([], hover: true);
    }

    internal void Dismiss(bool animate = true)
    {
        var wasSelected = _selection is not null;
        ClearSelectionState(animate);
        if (wasSelected) _selectionActiveChanged?.Invoke(false);
    }

    private void ClearSelectionState(bool animate = true)
    {
        ReleaseCapture();
        _gestureDocument = null;
        _anchor = null;
        _current = null;
        _selection = null;
        _hovered = null;
        _actionPublished = false;
        _visual.Toolbar.Hide(animate);
        _visual.HighlightLayer.Children.Clear();
    }

    private static OcrDocument? ScopeDocument(OcrDocument? document, GdiRectangle? scope) =>
        scope is { } region ? document?.Within(region) : document;

    private OcrWord? HitTest(OcrDocument? document, Point point, bool requireInsideScope)
    {
        if (document is null) return null;
        var physical = _mapper.ToPhysical(point, clamp: false);
        if (requireInsideScope && _scope is { } scope && !scope.Contains(physical)) return null;
        return _hitTester.HitTest(document, physical);
    }

    internal void CancelGesture()
    {
        if (_gestureDocument is null) return;
        Dismiss();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _visual.CopyButton.Click -= OnCopy;
        _visual.SearchButton.Click -= OnSearch;
        _visual.OpenLinkButton.Click -= OnOpenLink;
        Dismiss(animate: false);
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (_selection is null) return;
        _clipboardCopy.TryCopy(_selection.Text);
        e.Handled = true;
    }

    private void OnSearch(object sender, RoutedEventArgs e)
    {
        if (_selection is null || _actionPublished) return;
        _actionPublished = true;
        DisableActions();
        _publish(new SearchSelectedText(_selection.Text, _selectedProviderId()));
        e.Handled = true;
    }

    private void OnOpenLink(object sender, RoutedEventArgs e)
    {
        if (_link?.Target is not { } target || _actionPublished) return;
        _actionPublished = true;
        DisableActions();
        _publish(new OpenLink(target));
        e.Handled = true;
    }

    // Search and Open link both end the session, so only the first click may leave the overlay.
    private void DisableActions()
    {
        _visual.SearchButton.IsEnabled = false;
        _visual.OpenLinkButton.IsEnabled = false;
    }

    private void RenderRange(TextSelectionRange range, bool showMenu)
    {
        _selection = range;
        _link = null;
        _actionPublished = false;
        RenderHighlights(range.HighlightBoundsPx, hover: false);
        if (!showMenu) return;
        _visual.SearchButton.IsEnabled = true;
        _visual.OpenLinkButton.IsEnabled = true;
        ShowOpenLink(ScreenLink.FromRecognizedText(range.Text));
        ShowToolbar(range);
    }

    // Keeps the actions beside the selection while the screen under them is zoomed or panned.
    internal void FollowView()
    {
        if (!_disposed && _selection is not null && IsActionMenuOpen) ShowToolbar(_selection);
    }

    private void ShowToolbar(TextSelectionRange range) =>
        _visual.Toolbar.Show(
            _toViewport(_mapper.ToDips(range.BoundsPx)),
            new Size(_coordinateRoot.ActualWidth, _coordinateRoot.ActualHeight));

    // OCR misreads links often, so Open link sits beside Search instead of replacing it, and the button shows the
    // host that would really open.
    private void ShowOpenLink(ScreenLink? link)
    {
        _link = link;
        var button = _visual.OpenLinkButton;
        button.Visibility = link is null ? Visibility.Collapsed : Visibility.Visible;
        if (link is null) return;
        _visual.Toolbar.SetActionContent(button, LinkActionContent.Label(link), LinkActionContent.Icon(link));
        var description = _strings.LinkOpen(link.Label);
        button.ToolTip = description;
        AutomationProperties.SetName(button, description);
    }

    private void RenderHighlights(IReadOnlyList<GdiRectangle> rectangles, bool hover)
    {
        _visual.HighlightLayer.Children.Clear();
        var fill = hover ? _hoverHighlight : _selectionHighlight;
        foreach (var bounds in rectangles)
        {
            var dips = _mapper.ToDips(bounds);
            var rectangle = new Rectangle
            {
                Width = dips.Width,
                Height = dips.Height,
                Fill = fill,
                RadiusX = 2,
                RadiusY = 2,
            };
            Canvas.SetLeft(rectangle, dips.Left);
            Canvas.SetTop(rectangle, dips.Top);
            _visual.HighlightLayer.Children.Add(rectangle);
        }
    }

    private void ReleaseCapture()
    {
        if (ReferenceEquals(Mouse.Captured, _inputSurface)) Mouse.Capture(null);
    }

    private void SetOverText(bool overText)
    {
        if (_overText == overText) return;
        _overText = overText;
        _textHoverChanged?.Invoke(overText);
    }
}
