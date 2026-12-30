using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using MuteSnip.Annotations;
using MuteSnip.Capture;
using MuteSnip.Context;
using MuteSnip.Evidence;
using MuteSnip.Export;
using MuteSnip.Privacy;
using DrawingColor = System.Drawing.Color;
using DrawingPoint = System.Drawing.Point;
using DrawingRectangle = System.Drawing.Rectangle;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace MuteSnip.Overlay;

public enum OverlayAction
{
    Cancel,
    Copy,
    Save,
    AddEvidenceStep,
    FinishEvidence
}

public partial class OverlayWindow : Window
{
    private const int SWP_SHOWWINDOW = 0x0040;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    public static readonly DependencyProperty HintTextProperty =
        DependencyProperty.RegisterAttached(
            "HintText",
            typeof(string),
            typeof(OverlayWindow),
            new PropertyMetadata(null));

    public static string? GetHintText(DependencyObject obj) => (string?)obj.GetValue(HintTextProperty);
    public static void SetHintText(DependencyObject obj, string? value) => obj.SetValue(HintTextProperty, value);

    private readonly CapturedScreen _capturedScreen;
    private readonly AnnotationDocument _annotations = new();
    private readonly WindowsOcrService _ocrService = new();
    private readonly CompiledCustomPiiRules? _customPiiRules;
    private readonly bool _autoBlurOnSelect;
    private readonly bool _startPreSelected;
    private readonly int _activeEvidenceStepCount;
    private readonly bool _evidenceModeHighlighted;
    private readonly int _queueIndex;
    private readonly int _queueTotal;
    private readonly DrawingRectangle? _initialSelectionPhysicalRect;
    private readonly string _exportFormatLabel;
    private QaContext _context;
    private bool _includeContextFooter;
    private bool _isScanningPii;
    private bool _hasScannedPii;
    private bool _needsPiiRescan;
    private IReadOnlyList<OcrLineBox>? _cachedOcrLines;
    private int _ocrCacheGeneration;
    private bool _isExtractingOcrText;
    private CancellationTokenSource? _autoBlurCts;
    private CancellationTokenSource? _ocrTextCts;
    private DispatcherTimer? _mdFeedbackTimer;
    private DispatcherTimer? _ocrTextFeedbackTimer;

    private WpfPoint _startPoint;
    private bool _isSelecting;

    private bool _isAnnotating;
    private bool _isDrawing;
    private bool _isEditingText;
    private DrawingPoint _pendingTextPhysicalPoint;
    private Guid? _draggingItemId;
    private AnnotationItem? _draggingOriginalSnapshot;
    private DrawingPoint _dragLastPhysicalPoint;
    private bool _dragDidMove;
    private bool _isDraggingToolbar;
    private bool _toolbarManuallyPositioned;
    private bool _isToolbarFaded;
    private bool _suppressSizeSliderSync;
    private bool _isToolbarHiddenByCtrl;
    private double _chromeDpiScale = 1.0;
    private string? _activeResizeHandle;
    private Rect _resizeStartUiRect;
    private WpfPoint _toolbarDragOffset;
    private WpfPoint _drawStartLocal;
    private Rect _selectionUiRect;
    private DrawingRectangle _selectionPhysicalRect;
    private Bitmap? _baseCroppedBitmap;

    private AnnotationTool _activeTool = AnnotationTool.Rectangle;
    private AnnotationTool _lastShapeTool = AnnotationTool.Rectangle;
    private DrawingColor _activeColor = DrawingColor.FromArgb(239, 68, 68); // #EF4444
    private int _sizePercent = 100;

    public OverlayAction Action { get; private set; } = OverlayAction.Cancel;
    public Bitmap? CroppedResult { get; private set; }
    public string? EvidenceStepCaption { get; private set; }
    public bool IncludeContextFooter => _includeContextFooter;
    public bool UseSolidRedaction => _annotations.RedactionStyle == RedactionStyle.Solid;
    public string AnnotationSizeCode => _sizePercent switch
    {
        70 => "S",
        100 => "M",
        150 => "L",
        _ => $"{_sizePercent}%"
    };
    public QaContext CapturedContext => _context;

    private bool CanRecordCurrentEvidenceStep => _activeEvidenceStepCount < EvidenceSession.MaxSteps;
    private int CurrentEvidenceStepNumber => Math.Min(_activeEvidenceStepCount + 1, EvidenceSession.MaxSteps);
    private bool CanKeepAddingEvidenceSteps => _activeEvidenceStepCount + 1 < EvidenceSession.MaxSteps;
    private bool IsTypingInTextControl => _isEditingText || (EvidenceCaptionBox is not null && EvidenceCaptionBox.IsKeyboardFocusWithin);

    public OverlayWindow(
        CapturedScreen capturedScreen,
        QaContext context,
        bool includeContextFooter = false,
        bool useSolidRedaction = false,
        string annotationSize = "M",
        CompiledCustomPiiRules? customPiiRules = null,
        bool autoBlurOnSelect = false,
        bool startPreSelected = false,
        string exportFormatLabel = "PNG",
        int activeEvidenceStepCount = 0,
        bool evidenceModeHighlighted = false,
        int queueIndex = 0,
        int queueTotal = 0,
        DrawingRectangle? initialSelectionPhysicalRect = null)
    {
        InitializeComponent();
        _capturedScreen = capturedScreen;
        _context = context;
        _includeContextFooter = includeContextFooter;
        _customPiiRules = customPiiRules;
        _autoBlurOnSelect = autoBlurOnSelect;
        _startPreSelected = startPreSelected;
        _activeEvidenceStepCount = Math.Max(0, activeEvidenceStepCount);
        _evidenceModeHighlighted = evidenceModeHighlighted || _activeEvidenceStepCount > 0;
        _queueIndex = Math.Max(0, queueIndex);
        _queueTotal = Math.Max(0, queueTotal);
        _initialSelectionPhysicalRect = initialSelectionPhysicalRect;
        _exportFormatLabel = string.IsNullOrWhiteSpace(exportFormatLabel) ? "PNG" : exportFormatLabel;
        _annotations.RedactionStyle = useSolidRedaction ? RedactionStyle.Solid : RedactionStyle.Mosaic;
        _sizePercent = ParseAnnotationSizePercent(annotationSize);

        ConfigureEvidenceAndSaveUi();
        ConfigureQueueUi();

        BackgroundImage.Source = ScreenshotExporter.ToBitmapSource(_capturedScreen.Image);
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnClosed;

        UpdateToolbarState();
    }

    private void ConfigureEvidenceAndSaveUi()
    {
        int stepNum = CurrentEvidenceStepNumber;
        bool canRecordStep = CanRecordCurrentEvidenceStep;
        bool canAddMore = canRecordStep && CanKeepAddingEvidenceSteps;

        SetHintText(SaveButton, $"Save (Ctrl+S) — Save {_exportFormatLabel} to default folder");
        SetHintText(SaveImageMenuButton, $"Save Image (Ctrl+S) — Save {_exportFormatLabel} to default folder");
        SaveImageMenuText.Text = $"Save {_exportFormatLabel} (Ctrl+S)";

        SaveEvidenceBadgeText.Text = canRecordStep ? $"#{stepNum}" : "FULL";
        SaveEvidenceBadgeText.Visibility = _evidenceModeHighlighted ? Visibility.Visible : Visibility.Collapsed;
        SaveSplitGroup.BorderBrush = _evidenceModeHighlighted
            ? new SolidColorBrush(WpfColor.FromRgb(56, 189, 248))
            : WpfBrushes.Transparent;

        EvidenceCaptionBox.IsEnabled = canRecordStep;
        EvidenceCaptionPlaceholder.Text = canRecordStep
            ? $"Step {stepNum} note (optional)…"
            : $"Session full ({EvidenceSession.MaxSteps} steps) — export from tray";

        AddEvidenceStepButton.IsEnabled = canAddMore;
        AddEvidenceStepText.Text = !canRecordStep
            ? $"Session full ({EvidenceSession.MaxSteps} steps)"
            : canAddMore
                ? $"Add to Evidence — Step {stepNum} (Ctrl+Enter)"
                : $"Max {EvidenceSession.MaxSteps} steps — use Finish below";

        FinishEvidenceButton.IsEnabled = canRecordStep;
        string totalLabel = stepNum == 1 ? "1 step" : $"{stepNum} steps";
        FinishEvidenceText.Text = canRecordStep
            ? $"Finish Evidence ({totalLabel}) (Ctrl+Shift+Enter)"
            : "Export existing 20 steps from tray menu";

        if (_evidenceModeHighlighted)
        {
            HintBannerText.Text = canRecordStep
                ? $"Evidence Mode (Step {stepNum})  •  Drag to select region  •  Enter — full screen  •  Esc / Right-click — cancel"
                : $"Evidence session full ({EvidenceSession.MaxSteps} steps)  •  Export or discard from tray first";
            HintBanner.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248));
        }
    }

    private void ConfigureQueueUi()
    {
        if (_queueTotal <= 1 || _queueIndex <= 0)
        {
            QueueBadge.Visibility = Visibility.Collapsed;
            return;
        }

        QueueBadgeText.Text = $"{_queueIndex}/{_queueTotal}";
        QueueBadge.Visibility = Visibility.Visible;
        string sourceName = string.IsNullOrWhiteSpace(_context.AppDisplayName) ? "image" : _context.AppDisplayName;
        SetHintText(
            QueueBadge,
            $"Queue {_queueIndex} of {_queueTotal} ({sourceName}) — Save/Copy/Add step opens next · Esc cancels remaining");
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var b = _capturedScreen.PhysicalBounds;

        SetWindowPos(hwnd, HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, SWP_SHOWWINDOW);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateDimCutout(Rect.Empty);
        PositionHintBanner();
        Activate();
        Focus();

        if (_startPreSelected && ActualWidth > 0 && ActualHeight > 0)
        {
            Rect initialUiRect;
            if (_initialSelectionPhysicalRect is { Width: > 0, Height: > 0 } initPhys
                && _capturedScreen.Image.Width > 0
                && _capturedScreen.Image.Height > 0)
            {
                double invScaleX = ActualWidth / _capturedScreen.Image.Width;
                double invScaleY = ActualHeight / _capturedScreen.Image.Height;
                initialUiRect = new Rect(
                    initPhys.X * invScaleX,
                    initPhys.Y * invScaleY,
                    initPhys.Width * invScaleX,
                    initPhys.Height * invScaleY);
            }
            else
            {
                initialUiRect = new Rect(0, 0, ActualWidth, ActualHeight);
            }

            EnterAnnotationMode(initialUiRect);
        }
    }

    private void PositionHintBanner()
    {
        if (HintBanner.Visibility != Visibility.Visible)
        {
            return;
        }

        DrawingRectangle workArea;
        if (GetPhysicalCursorPos(out var cursorPt))
        {
            ApplyChromeDpiScaleForPhysicalPoint(cursorPt.x, cursorPt.y);
            (_, workArea) = GetMonitorAreasPhysicalRect(cursorPt.x, cursorPt.y);
        }
        else
        {
            ApplyChromeDpiScaleForPhysicalPoint(0, 0);
            (_, workArea) = GetMonitorAreasPhysicalRect(0, 0);
        }

        HintBanner.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        double bannerWidth = HintBanner.DesiredSize.Width > 0 ? HintBanner.DesiredSize.Width : HintBanner.ActualWidth * _chromeDpiScale;
        double bannerHeight = HintBanner.DesiredSize.Height > 0 ? HintBanner.DesiredSize.Height : HintBanner.ActualHeight * _chromeDpiScale;
        if (bannerWidth <= 0)
        {
            bannerWidth = 460 * _chromeDpiScale;
        }
        if (bannerHeight <= 0)
        {
            bannerHeight = 36 * _chromeDpiScale;
        }

        var monitorUiRect = MapPhysicalScreenBoundsToUi(workArea);
        var pos = ComputeHintBannerPosition(monitorUiRect, bannerWidth, bannerHeight);
        Canvas.SetLeft(HintBanner, pos.X);
        Canvas.SetTop(HintBanner, pos.Y);
    }

    internal static WpfPoint ComputeHintBannerPosition(
        Rect monitorUiRect,
        double bannerWidth,
        double bannerHeight)
    {
        const double margin = 12;
        const double topOffset = 18;

        double maxLeft = Math.Max(monitorUiRect.Left + margin, monitorUiRect.Right - bannerWidth - margin);
        double left = Math.Clamp(
            monitorUiRect.Left + (monitorUiRect.Width - bannerWidth) * 0.5,
            monitorUiRect.Left + margin,
            maxLeft);

        double maxTop = Math.Max(monitorUiRect.Top + margin, monitorUiRect.Bottom - bannerHeight - margin);
        double top = Math.Clamp(monitorUiRect.Top + topOffset, monitorUiRect.Top + margin, maxTop);

        return new WpfPoint(left, top);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        InvalidateOcrCache();
        _mdFeedbackTimer?.Stop();
        _mdFeedbackTimer = null;
        _baseCroppedBitmap?.Dispose();
        _baseCroppedBitmap = null;
    }

    private void InvalidateOcrCache()
    {
        _ocrCacheGeneration++;
        _cachedOcrLines = null;
        _autoBlurCts?.Cancel();
        _autoBlurCts?.Dispose();
        _autoBlurCts = null;
        _isScanningPii = false;
        _ocrTextCts?.Cancel();
        _ocrTextCts?.Dispose();
        _ocrTextCts = null;
        _isExtractingOcrText = false;
        _ocrTextFeedbackTimer?.Stop();
        _ocrTextFeedbackTimer = null;
        CopyTextOcrButton.IsEnabled = true;
        CopyTextOcrText.Text = "Copy Text — OCR (E)";
        CopyTextOcrButton.BorderBrush = WpfBrushes.Transparent;
        CopyTextOcrButton.Foreground = new SolidColorBrush(WpfColor.FromRgb(226, 232, 240));
        CopySplitGroup.BorderBrush = WpfBrushes.Transparent;
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!IsTypingInTextControl && e.Key == Key.Escape && HasOpenToolbarPopup())
        {
            CloseAllToolbarPopups();
            e.Handled = true;
            return;
        }

        if (_isAnnotating && !IsTypingInTextControl && !e.IsRepeat && (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl))
        {
            SetToolbarHiddenByCtrl(true);
        }
    }

    private void Window_PreviewKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_isToolbarHiddenByCtrl && (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl))
        {
            SetToolbarHiddenByCtrl(false);
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_isToolbarHiddenByCtrl)
        {
            SetToolbarHiddenByCtrl(false);
        }
    }

    private void SetToolbarHiddenByCtrl(bool hidden)
    {
        if (_isToolbarHiddenByCtrl == hidden)
        {
            return;
        }

        _isToolbarHiddenByCtrl = hidden;
        EditorToolbar.BeginAnimation(OpacityProperty, null);
        if (hidden)
        {
            HideToolbarTooltip();
            CloseAllToolbarPopups();
            EditorToolbar.Opacity = 0.0;
            EditorToolbar.IsHitTestVisible = false;
        }
        else
        {
            EditorToolbar.Opacity = _isToolbarFaded ? 0.15 : 1.0;
            EditorToolbar.IsHitTestVisible = !_isToolbarFaded;
        }
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (IsTypingInTextControl)
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;

        if (e.Key == Key.Escape)
        {
            Cancel();
            e.Handled = true;
            return;
        }

        if (!_isAnnotating)
        {
            if (e.Key == Key.Enter && modifiers == ModifierKeys.None)
            {
                EnterAnnotationMode(new Rect(0, 0, ActualWidth, ActualHeight));
                e.Handled = true;
            }
            return;
        }

        // Annotation mode shortcuts
        if ((e.Key == Key.Delete || e.Key == Key.Back) && !HasOpenToolbarPopup())
        {
            if (RemoveAnnotationUnderPointerOrDragging())
            {
                e.Handled = true;
            }

            return;
        }

        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.C)
        {
            _ = CopyOcrTextToClipboardAsync();
            e.Handled = true;
            return;
        }

        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Enter)
        {
            if (CanRecordCurrentEvidenceStep)
            {
                CompleteWithAction(OverlayAction.FinishEvidence);
            }
            e.Handled = true;
            return;
        }

        if (modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.Enter:
                    if (CanRecordCurrentEvidenceStep)
                    {
                        CompleteWithAction(CanKeepAddingEvidenceSteps
                            ? OverlayAction.AddEvidenceStep
                            : OverlayAction.FinishEvidence);
                    }
                    e.Handled = true;
                    break;
                case Key.Z:
                    PerformUndo();
                    e.Handled = true;
                    break;
                case Key.C:
                    CompleteWithAction(OverlayAction.Copy);
                    e.Handled = true;
                    break;
                case Key.S:
                    CompleteWithAction(OverlayAction.Save);
                    e.Handled = true;
                    break;
            }
            return;
        }

        if (modifiers == ModifierKeys.None)
        {
            switch (e.Key)
            {
                case Key.Enter:
                    CompleteWithAction(OverlayAction.Copy);
                    e.Handled = true;
                    break;
                case Key.D1:
                case Key.R:
                    SelectTool(AnnotationTool.Rectangle);
                    e.Handled = true;
                    break;
                case Key.D7:
                case Key.O:
                    SelectTool(AnnotationTool.Ellipse);
                    e.Handled = true;
                    break;
                case Key.D8:
                case Key.I:
                    SelectTool(AnnotationTool.Line);
                    e.Handled = true;
                    break;
                case Key.D2:
                case Key.A:
                    SelectTool(AnnotationTool.Arrow);
                    e.Handled = true;
                    break;
                case Key.D3:
                case Key.N:
                    SelectTool(AnnotationTool.StepBadge);
                    e.Handled = true;
                    break;
                case Key.D4:
                case Key.B:
                    SelectTool(AnnotationTool.Blur);
                    e.Handled = true;
                    break;
                case Key.D5:
                case Key.L:
                    SelectTool(AnnotationTool.Highlighter);
                    e.Handled = true;
                    break;
                case Key.D6:
                case Key.T:
                    SelectTool(AnnotationTool.Text);
                    e.Handled = true;
                    break;
                case Key.H:
                    ToggleAllBlur();
                    e.Handled = true;
                    break;
                case Key.F:
                    ToggleFooter();
                    e.Handled = true;
                    break;
                case Key.M:
                    CopyMarkdownToClipboard();
                    e.Handled = true;
                    break;
                case Key.E:
                    _ = CopyOcrTextToClipboardAsync();
                    e.Handled = true;
                    break;
                case Key.P:
                    HandleAutoBlurAction();
                    e.Handled = true;
                    break;
                case Key.X:
                    ToggleRedactionStyle();
                    e.Handled = true;
                    break;
                case Key.S:
                    CycleAnnotationSize();
                    e.Handled = true;
                    break;
            }
        }
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_isAnnotating || IsTypingInTextControl || e.Delta == 0)
        {
            return;
        }

        int next = Math.Clamp(_sizePercent + (e.Delta > 0 ? 10 : -10), 50, 200);
        if (next != _sizePercent)
        {
            _sizePercent = next;
            UpdateToolbarState();
        }

        e.Handled = true;
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isAnnotating)
        {
            Cancel();
            return;
        }

        if (_activeResizeHandle is not null)
        {
            CancelActiveResize();
            return;
        }

        if (_draggingItemId is not null)
        {
            if (_draggingOriginalSnapshot is not null)
            {
                _annotations.ReplaceItem(_draggingOriginalSnapshot, recordUndo: false);
                RefreshPreview();
            }

            _draggingItemId = null;
            _draggingOriginalSnapshot = null;
            _dragDidMove = false;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }
            Cursor = System.Windows.Input.Cursors.Cross;
            SetToolbarFaded(false);
            return;
        }

        if (_isDrawing)
        {
            _isDrawing = false;
            LiveDrawCanvas.Children.Clear();
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }
            SetToolbarFaded(false);
        }
    }

    private void EditorToolbar_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void EditorToolbar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        HideToolbarTooltip();
        CloseAllToolbarPopups();
        _isDraggingToolbar = true;
        _toolbarManuallyPositioned = true;
        var pos = e.GetPosition(RootGrid);
        double currentLeft = Canvas.GetLeft(EditorToolbar);
        double currentTop = Canvas.GetTop(EditorToolbar);
        if (double.IsNaN(currentLeft)) currentLeft = 0;
        if (double.IsNaN(currentTop)) currentTop = 0;

        _toolbarDragOffset = new WpfPoint(pos.X - currentLeft, pos.Y - currentTop);
        EditorToolbar.CaptureMouse();
        e.Handled = true;
    }

    private void EditorToolbar_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDraggingToolbar)
        {
            UpdateToolbarTooltip(e.GetPosition(EditorToolbar));
            return;
        }

        var pos = e.GetPosition(RootGrid);
        var (toolbarWidth, toolbarHeight) = GetRenderedChromeSize(EditorToolbar);

        var monitorBounds = GetMonitorWorkAreaUiRectAtUiPoint(pos);
        const double margin = 6;

        double maxLeft = Math.Max(monitorBounds.Left + margin, monitorBounds.Right - toolbarWidth - margin);
        double maxTop = Math.Max(monitorBounds.Top + margin, monitorBounds.Bottom - toolbarHeight - margin);

        double newLeft = Math.Clamp(pos.X - _toolbarDragOffset.X, monitorBounds.Left + margin, maxLeft);
        double newTop = Math.Clamp(pos.Y - _toolbarDragOffset.Y, monitorBounds.Top + margin, maxTop);

        Canvas.SetLeft(EditorToolbar, newLeft);
        Canvas.SetTop(EditorToolbar, newTop);
        e.Handled = true;
    }

    private void EditorToolbar_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        HideToolbarTooltip();
    }

    private void ToolbarPopup_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        UpdateToolbarTooltip(e.GetPosition(EditorToolbar));
    }

    private void UpdateToolbarTooltip(WpfPoint toolbarLocalPos)
    {
        FrameworkElement[] targets =
        [
            ToolbarDragHandle,
            QueueBadge,
            ShapesMenuButton,
            StepToolButton,
            BlurToolButton,
            HighlighterToolButton,
            TextToolButton,
            StyleMenuButton,
            PiiQuickActionButton,
            PiiDropdownButton,
            QaFooterQuickButton,
            UndoButton,
            CopyButton,
            CopyDropdownButton,
            SaveButton,
            SaveDropdownButton,
            CancelButton,
            RectToolButton,
            EllipseToolButton,
            LineToolButton,
            ArrowToolButton,
            ColorRedButton,
            ColorAmberButton,
            ColorGreenButton,
            ColorBlueButton,
            ColorPurpleButton,
            ColorPinkButton,
            ColorWhiteButton,
            ColorBlackButton,
            AutoBlurButton,
            RedactionStyleButton,
            ToggleBlurButton,
            CopyImageMenuButton,
            CopyTextOcrButton,
            CopyMarkdownButton,
            SaveImageMenuButton,
            AddEvidenceStepButton,
            FinishEvidenceButton
        ];

        FrameworkElement? hovered = null;
        Rect hoveredRect = Rect.Empty;

        foreach (var target in targets)
        {
            if (!target.IsVisible || target.ActualWidth <= 0 || target.ActualHeight <= 0)
            {
                continue;
            }

            var origin = target.TranslatePoint(new WpfPoint(0, 0), EditorToolbar);
            var rect = new Rect(origin.X, origin.Y, target.ActualWidth, target.ActualHeight);
            if (rect.Contains(toolbarLocalPos))
            {
                hovered = target;
                hoveredRect = rect;
                break;
            }
        }

        if (hovered is null)
        {
            HideToolbarTooltip();
            return;
        }

        string? rawTip = hovered == UndoButton && !UndoButton.IsEnabled
            ? "Undo (Ctrl+Z) — Nothing to undo yet"
            : GetHintText(hovered);

        if (string.IsNullOrWhiteSpace(rawTip))
        {
            HideToolbarTooltip();
            return;
        }

        string[] parts = rawTip.Split("\n\n", 2, StringSplitOptions.None);
        ToolbarTooltipTitle.Text = parts[0];
        if (parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]))
        {
            ToolbarTooltipDetail.Text = parts[1];
            ToolbarTooltipDetail.Visibility = Visibility.Visible;
        }
        else
        {
            ToolbarTooltipDetail.Text = string.Empty;
            ToolbarTooltipDetail.Visibility = Visibility.Collapsed;
        }

        ToolbarTooltipPill.Visibility = Visibility.Visible;
        var (pillWidth, pillHeight) = GetRenderedChromeSize(ToolbarTooltipPill);

        double toolbarLeft = Canvas.GetLeft(EditorToolbar);
        double toolbarTop = Canvas.GetTop(EditorToolbar);
        if (double.IsNaN(toolbarLeft)) toolbarLeft = 0;
        if (double.IsNaN(toolbarTop)) toolbarTop = 0;

        var (_, toolbarHeight) = GetRenderedChromeSize(EditorToolbar);
        var hoveredCenterInCanvas = hovered.TranslatePoint(new WpfPoint(hovered.ActualWidth * 0.5, 0), ToolbarCanvas);
        double targetCenterX = hoveredCenterInCanvas.X;
        var monitor = GetMonitorWorkAreaUiRectAtUiPoint(new WpfPoint(targetCenterX, toolbarTop + toolbarHeight * 0.5));
        const double margin = 6;

        double maxLeft = Math.Max(monitor.Left + margin, monitor.Right - pillWidth - margin);
        double left = Math.Clamp(targetCenterX - pillWidth * 0.5, monitor.Left + margin, maxLeft);

        double preferredTop = toolbarTop - pillHeight - 8;
        double top = preferredTop >= monitor.Top + margin
            ? preferredTop
            : Math.Min(monitor.Bottom - pillHeight - margin, toolbarTop + toolbarHeight + 8);

        Canvas.SetLeft(ToolbarTooltipPill, left);
        Canvas.SetTop(ToolbarTooltipPill, Math.Max(monitor.Top + margin, top));
    }

    private void HideToolbarTooltip()
    {
        if (ToolbarTooltipPill.Visibility != Visibility.Collapsed)
        {
            ToolbarTooltipPill.Visibility = Visibility.Collapsed;
        }
    }

    private void ToggleToolbarPopup(Border popup, FrameworkElement anchor)
    {
        bool willOpen = popup.Visibility != Visibility.Visible;
        CloseAllToolbarPopups();
        if (!willOpen)
        {
            return;
        }

        HideToolbarTooltip();
        popup.Visibility = Visibility.Visible;
        popup.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        PositionToolbarPopup(popup, anchor);
    }

    private void CloseAllToolbarPopups()
    {
        bool hadCaptionFocus = EvidenceCaptionBox is not null && EvidenceCaptionBox.IsKeyboardFocusWithin;
        ShapesPopup.Visibility = Visibility.Collapsed;
        StylePopup.Visibility = Visibility.Collapsed;
        PiiPopup.Visibility = Visibility.Collapsed;
        CopyPopup.Visibility = Visibility.Collapsed;
        SavePopup.Visibility = Visibility.Collapsed;

        if (hadCaptionFocus)
        {
            Keyboard.ClearFocus();
            Focus();
        }
    }

    private bool HasOpenToolbarPopup() =>
        ShapesPopup.Visibility == Visibility.Visible
        || StylePopup.Visibility == Visibility.Visible
        || PiiPopup.Visibility == Visibility.Visible
        || CopyPopup.Visibility == Visibility.Visible
        || SavePopup.Visibility == Visibility.Visible;

    private void PositionToolbarPopup(Border popup, FrameworkElement anchor)
    {
        double popupWidth = popup.DesiredSize.Width > 0 ? popup.DesiredSize.Width : popup.ActualWidth * _chromeDpiScale;
        double popupHeight = popup.DesiredSize.Height > 0 ? popup.DesiredSize.Height : popup.ActualHeight * _chromeDpiScale;

        double toolbarLeft = Canvas.GetLeft(EditorToolbar);
        double toolbarTop = Canvas.GetTop(EditorToolbar);
        if (double.IsNaN(toolbarLeft)) toolbarLeft = 0;
        if (double.IsNaN(toolbarTop)) toolbarTop = 0;

        var (toolbarWidth, toolbarHeight) = GetRenderedChromeSize(EditorToolbar);

        double anchorCenterX = toolbarLeft + toolbarWidth * 0.5;
        if (anchor.IsVisible && anchor.ActualWidth > 0)
        {
            var centerInCanvas = anchor.TranslatePoint(new WpfPoint(anchor.ActualWidth * 0.5, 0), ToolbarCanvas);
            anchorCenterX = centerInCanvas.X;
        }

        var monitor = IntersectWithWindowRect(
            GetMonitorWorkAreaUiRectAtUiPoint(new WpfPoint(anchorCenterX, toolbarTop + toolbarHeight * 0.5)));
        const double margin = 8;
        const double gap = 6;

        double maxLeft = Math.Max(monitor.Left + margin, monitor.Right - popupWidth - margin);
        double left = Math.Clamp(anchorCenterX - popupWidth * 0.5, monitor.Left + margin, maxLeft);

        double maxTop = Math.Max(monitor.Top + margin, monitor.Bottom - popupHeight - margin);
        double below = toolbarTop + toolbarHeight + gap;
        double above = toolbarTop - gap - popupHeight;

        double top;
        if (below <= maxTop)
        {
            top = below;
        }
        else if (above >= monitor.Top + margin)
        {
            top = above;
        }
        else
        {
            top = maxTop;
        }

        top = Math.Clamp(top, monitor.Top + margin, maxTop);

        Canvas.SetLeft(popup, left);
        Canvas.SetTop(popup, top);
    }

    private void EditorToolbar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingToolbar)
        {
            return;
        }

        _isDraggingToolbar = false;
        if (EditorToolbar.IsMouseCaptured)
        {
            EditorToolbar.ReleaseMouseCapture();
        }
        UpdateChromeDpiScaleForUiPoint(e.GetPosition(RootGrid));
        ClampToolbarToMonitor();
        e.Handled = true;
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (EditorToolbar.IsMouseOver
            || InlineTextEditor.IsMouseOver
            || ShapesPopup.IsMouseOver
            || StylePopup.IsMouseOver
            || PiiPopup.IsMouseOver
            || CopyPopup.IsMouseOver
            || SavePopup.IsMouseOver)
        {
            return;
        }

        CloseAllToolbarPopups();

        if (_isEditingText)
        {
            CommitInlineText();
        }

        var pos = e.GetPosition(RootGrid);

        if (!_isAnnotating)
        {
            _startPoint = pos;
            _isSelecting = true;
            HintBanner.Visibility = Visibility.Collapsed;
            CaptureMouse();
            UpdateSelection(_startPoint);
            return;
        }

        // Annotation mode: only start drawing inside selection rect
        if (!_selectionUiRect.Contains(pos))
        {
            return;
        }

        var localPoint = ClampToSelectionLocal(pos);

        // Hover-to-move: dragging an existing annotation's edge/body moves it without switching tools
        var physicalPoint = MapLocalUiToPhysicalPoint(localPoint);
        int hitTolerance = Math.Max(6, (int)Math.Round(8.0 * GetDpiScale()));
        var hit = _annotations.FindTopmostItemAt(physicalPoint, hitTolerance);
        if (hit is not null)
        {
            _draggingItemId = hit.Id;
            _draggingOriginalSnapshot = hit;
            _dragLastPhysicalPoint = physicalPoint;
            _dragDidMove = false;
            SetToolbarFaded(true);
            Cursor = System.Windows.Input.Cursors.SizeAll;
            CaptureMouse();
            return;
        }

        if (_activeTool == AnnotationTool.StepBadge)
        {
            float radius = GetStepBadgeRadius(GetDpiScale());
            _annotations.AddStepBadge(physicalPoint, _activeColor, radius);
            RefreshPreview();
            return;
        }

        if (_activeTool == AnnotationTool.Text)
        {
            BeginInlineTextEdit(pos, localPoint);
            return;
        }

        _drawStartLocal = localPoint;
        _isDrawing = true;
        SetToolbarFaded(true);
        CaptureMouse();
        RenderLiveDraft(localPoint);
    }

    private void ResizeHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isAnnotating || sender is not FrameworkElement { Tag: string handle })
        {
            return;
        }

        CloseAllToolbarPopups();
        _activeResizeHandle = handle;
        _resizeStartUiRect = _selectionUiRect;
        PreviewImage.Visibility = Visibility.Collapsed;
        BlurIndicatorCanvas.Visibility = Visibility.Collapsed;
        LiveDrawCanvas.Visibility = Visibility.Collapsed;
        SetToolbarFaded(true);
        CaptureMouse();
        e.Handled = true;
    }

    private void Window_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var pos = e.GetPosition(RootGrid);

        if (_isSelecting)
        {
            UpdateSelection(pos);
            return;
        }

        if (_activeResizeHandle is not null)
        {
            ApplyLiveSelectionResize(pos);
            return;
        }

        if (_draggingItemId is { } dragId)
        {
            var currentPhysical = MapLocalUiToPhysicalPoint(ClampToSelectionLocal(pos));
            int dx = currentPhysical.X - _dragLastPhysicalPoint.X;
            int dy = currentPhysical.Y - _dragLastPhysicalPoint.Y;
            if (dx != 0 || dy != 0)
            {
                _annotations.MoveItem(dragId, dx, dy, recordUndo: false);
                _dragLastPhysicalPoint = currentPhysical;
                _dragDidMove = true;
                RefreshPreview();
            }
            return;
        }

        if (_isDrawing)
        {
            RenderLiveDraft(ClampToSelectionLocal(pos));
            return;
        }

        if (_isAnnotating && !_isEditingText)
        {
            if (_selectionUiRect.Contains(pos))
            {
                var physicalHover = MapLocalUiToPhysicalPoint(ClampToSelectionLocal(pos));
                int hitTolerance = Math.Max(6, (int)Math.Round(8.0 * GetDpiScale()));
                bool overItem = _annotations.FindTopmostItemAt(physicalHover, hitTolerance) is not null;
                Cursor = overItem ? System.Windows.Input.Cursors.SizeAll : System.Windows.Input.Cursors.Cross;
            }
            else
            {
                Cursor = System.Windows.Input.Cursors.Cross;
            }
        }
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isSelecting)
        {
            _isSelecting = false;
            ReleaseMouseCapture();

            var endPoint = e.GetPosition(RootGrid);
            var uiRect = MakeRect(_startPoint, endPoint);
            if (ActualWidth > 0 && ActualHeight > 0)
            {
                uiRect = Rect.Intersect(uiRect, new Rect(0, 0, ActualWidth, ActualHeight));
                if (uiRect.IsEmpty)
                {
                    Cancel();
                    return;
                }
            }

            var physicalRect = MapToPhysicalRect(uiRect);

            if (physicalRect.Width < 5 || physicalRect.Height < 5)
            {
                Cancel();
                return;
            }

            EnterAnnotationMode(uiRect);
            return;
        }

        if (_activeResizeHandle is not null)
        {
            _activeResizeHandle = null;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }
            SetToolbarFaded(false);
            CommitSelectionResize();
            return;
        }

        if (_draggingItemId is not null)
        {
            if (_dragDidMove && _draggingOriginalSnapshot is not null)
            {
                _annotations.RecordUndoSnapshot(_draggingOriginalSnapshot);
            }
            else if (!_dragDidMove && _activeTool == AnnotationTool.Blur && _draggingOriginalSnapshot is BlurRegionAnnotation blurHit)
            {
                _annotations.ToggleBlurRegion(blurHit.Id);
                RefreshPreview();
            }

            _draggingItemId = null;
            _draggingOriginalSnapshot = null;
            _dragDidMove = false;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }
            Cursor = System.Windows.Input.Cursors.Cross;
            SetToolbarFaded(false);
            UpdateToolbarState();
            return;
        }

        if (_isDrawing)
        {
            _isDrawing = false;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }
            SetToolbarFaded(false);
            LiveDrawCanvas.Children.Clear();

            var endLocal = ClampToSelectionLocal(e.GetPosition(RootGrid));
            CommitDraft(_drawStartLocal, endLocal);
        }
    }

    private void ApplyLiveSelectionResize(WpfPoint pos)
    {
        const double minSize = 20;
        double left = _selectionUiRect.Left;
        double top = _selectionUiRect.Top;
        double right = _selectionUiRect.Right;
        double bottom = _selectionUiRect.Bottom;

        double clampedX = Math.Clamp(pos.X, 0, ActualWidth);
        double clampedY = Math.Clamp(pos.Y, 0, ActualHeight);

        switch (_activeResizeHandle)
        {
            case "NW":
                left = Math.Min(clampedX, right - minSize);
                top = Math.Min(clampedY, bottom - minSize);
                break;
            case "N":
                top = Math.Min(clampedY, bottom - minSize);
                break;
            case "NE":
                right = Math.Max(clampedX, left + minSize);
                top = Math.Min(clampedY, bottom - minSize);
                break;
            case "E":
                right = Math.Max(clampedX, left + minSize);
                break;
            case "SE":
                right = Math.Max(clampedX, left + minSize);
                bottom = Math.Max(clampedY, top + minSize);
                break;
            case "S":
                bottom = Math.Max(clampedY, top + minSize);
                break;
            case "SW":
                left = Math.Min(clampedX, right - minSize);
                bottom = Math.Max(clampedY, top + minSize);
                break;
            case "W":
                left = Math.Min(clampedX, right - minSize);
                break;
        }

        _selectionUiRect = new Rect(left, top, Math.Max(minSize, right - left), Math.Max(minSize, bottom - top));
        var phys = MapToPhysicalRect(_selectionUiRect);
        UpdateSelectionVisuals(_selectionUiRect, phys);
        UpdateResizeHandles(_selectionUiRect);
        UpdateFooterPreview();
    }

    private void CancelActiveResize()
    {
        _activeResizeHandle = null;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
        SetToolbarFaded(false);

        _selectionUiRect = _resizeStartUiRect;
        UpdateSelectionVisuals(_selectionUiRect, _selectionPhysicalRect);
        UpdateResizeHandles(_selectionUiRect);
        PreviewImage.Visibility = Visibility.Visible;
        PositionLocalCanvas(BlurIndicatorCanvas, _selectionUiRect);
        PositionLocalCanvas(LiveDrawCanvas, _selectionUiRect);
        RefreshPreview();
        UpdateFooterPreview();
    }

    protected override void OnLostMouseCapture(System.Windows.Input.MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);

        if (_draggingItemId is not null)
        {
            if (_draggingOriginalSnapshot is not null)
            {
                _annotations.ReplaceItem(_draggingOriginalSnapshot, recordUndo: false);
                RefreshPreview();
            }

            _draggingItemId = null;
            _draggingOriginalSnapshot = null;
            _dragDidMove = false;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }
            Cursor = System.Windows.Input.Cursors.Cross;
            SetToolbarFaded(false);
            return;
        }

        if (_isDrawing)
        {
            _isDrawing = false;
            LiveDrawCanvas.Children.Clear();
            SetToolbarFaded(false);
        }

        if (_activeResizeHandle is not null)
        {
            CancelActiveResize();
        }
    }

    private void CommitSelectionResize()
    {
        var newPhysicalRect = MapToPhysicalRect(_selectionUiRect);
        if (newPhysicalRect.Width < 5 || newPhysicalRect.Height < 5)
        {
            return;
        }

        int dx = _selectionPhysicalRect.Left - newPhysicalRect.Left;
        int dy = _selectionPhysicalRect.Top - newPhysicalRect.Top;
        _annotations.OffsetAll(dx, dy);

        _selectionPhysicalRect = newPhysicalRect;
        if (_hasScannedPii || _isScanningPii)
        {
            _needsPiiRescan = true;
        }
        _baseCroppedBitmap?.Dispose();
        InvalidateOcrCache();
        _baseCroppedBitmap = _capturedScreen.Image.Clone(_selectionPhysicalRect, _capturedScreen.Image.PixelFormat);
        _context = _context.WithSelectionSize(_selectionPhysicalRect.Width, _selectionPhysicalRect.Height);

        Canvas.SetLeft(PreviewImage, _selectionUiRect.Left);
        Canvas.SetTop(PreviewImage, _selectionUiRect.Top);
        PreviewImage.Width = _selectionUiRect.Width;
        PreviewImage.Height = _selectionUiRect.Height;
        PreviewImage.Visibility = Visibility.Visible;

        PositionLocalCanvas(BlurIndicatorCanvas, _selectionUiRect);
        PositionLocalCanvas(LiveDrawCanvas, _selectionUiRect);
        UpdateResizeHandles(_selectionUiRect);
        RefreshPreview();
        UpdateFooterPreview();

        if (!_toolbarManuallyPositioned)
        {
            PositionToolbar(_selectionUiRect);
        }
        else
        {
            ClampToolbarToMonitor();
        }

        if (_autoBlurOnSelect && _needsPiiRescan && _selectionPhysicalRect.Width >= 20 && _selectionPhysicalRect.Height >= 20)
        {
            _ = RunAutoBlurAsync();
        }
    }

    private void UpdateResizeHandles(Rect uiRect)
    {
        ResizeHandlesCanvas.Visibility = Visibility.Visible;
        const double half = 5.0;

        double midX = uiRect.Left + uiRect.Width * 0.5;
        double midY = uiRect.Top + uiRect.Height * 0.5;

        PositionHandle(HandleNW, uiRect.Left - half, uiRect.Top - half);
        PositionHandle(HandleN, midX - half, uiRect.Top - half);
        PositionHandle(HandleNE, uiRect.Right - half, uiRect.Top - half);
        PositionHandle(HandleE, uiRect.Right - half, midY - half);
        PositionHandle(HandleSE, uiRect.Right - half, uiRect.Bottom - half);
        PositionHandle(HandleS, midX - half, uiRect.Bottom - half);
        PositionHandle(HandleSW, uiRect.Left - half, uiRect.Bottom - half);
        PositionHandle(HandleW, uiRect.Left - half, midY - half);
    }

    private static void PositionHandle(FrameworkElement handle, double left, double top)
    {
        Canvas.SetLeft(handle, left);
        Canvas.SetTop(handle, top);
    }

    private void EnterAnnotationMode(Rect uiRect)
    {
        _selectionUiRect = uiRect;
        _selectionPhysicalRect = MapToPhysicalRect(uiRect);

        if (_selectionPhysicalRect.Width < 1 || _selectionPhysicalRect.Height < 1)
        {
            Cancel();
            return;
        }

        HintBanner.Visibility = Visibility.Collapsed;
        UpdateSelectionVisuals(uiRect, _selectionPhysicalRect);

        _baseCroppedBitmap?.Dispose();
        InvalidateOcrCache();
        _baseCroppedBitmap = _capturedScreen.Image.Clone(_selectionPhysicalRect, _capturedScreen.Image.PixelFormat);
        _context = _context.WithSelectionSize(_selectionPhysicalRect.Width, _selectionPhysicalRect.Height);

        Canvas.SetLeft(PreviewImage, uiRect.Left);
        Canvas.SetTop(PreviewImage, uiRect.Top);
        PreviewImage.Width = uiRect.Width;
        PreviewImage.Height = uiRect.Height;
        PreviewImage.Visibility = Visibility.Visible;

        PositionLocalCanvas(BlurIndicatorCanvas, uiRect);
        PositionLocalCanvas(LiveDrawCanvas, uiRect);
        UpdateResizeHandles(uiRect);

        _isAnnotating = true;
        RefreshPreview();
        UpdateFooterPreview();
        ResetToolbarFadeImmediate();
        EditorToolbar.Visibility = Visibility.Visible;
        UpdateToolbarState();
        EditorToolbar.UpdateLayout();
        PositionToolbar(uiRect);

        if (_autoBlurOnSelect && !_hasScannedPii && _selectionPhysicalRect.Width >= 20 && _selectionPhysicalRect.Height >= 20)
        {
            _ = RunAutoBlurAsync();
        }
    }

    private void UpdateFooterPreview()
    {
        if (!_isAnnotating || !_includeContextFooter)
        {
            FooterPreviewBar.Visibility = Visibility.Collapsed;
            return;
        }

        var (primaryLine, secondaryLine) = ContextFormatter.FormatFooterLines(_context);
        FooterPreviewPrimaryText.Text = primaryLine;
        FooterPreviewSecondaryText.Text = secondaryLine ?? string.Empty;
        FooterPreviewSecondaryText.Visibility = string.IsNullOrWhiteSpace(secondaryLine)
            ? Visibility.Collapsed
            : Visibility.Visible;

        var monitor = GetActiveMonitorWorkAreaUiRect(_selectionPhysicalRect);
        var windowRect = new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight));
        double maxAvailWidth = Math.Max(1, Math.Min(monitor.Width, windowRect.Width));
        double measureWidth = Math.Clamp(_selectionUiRect.Width, 1, maxAvailWidth);

        FooterPreviewBar.Width = measureWidth;
        FooterPreviewBar.Visibility = Visibility.Visible;
        FooterPreviewBar.Measure(new System.Windows.Size(measureWidth, double.PositiveInfinity));
        FooterPreviewBar.UpdateLayout();

        double footerHeight = FooterPreviewBar.DesiredSize.Height > 0
            ? FooterPreviewBar.DesiredSize.Height
            : (FooterPreviewBar.ActualHeight > 0 ? FooterPreviewBar.ActualHeight : 42);

        var footerRect = ComputeFooterPreviewRect(_selectionUiRect, monitor, windowRect, footerHeight);
        FooterPreviewBar.Width = footerRect.Width;
        Canvas.SetLeft(FooterPreviewBar, footerRect.Left);
        Canvas.SetTop(FooterPreviewBar, footerRect.Top);
        OverlayCanvas.InvalidateArrange();
    }

    internal static Rect ComputeFooterPreviewRect(
        Rect selectionUiRect,
        Rect monitorUiRect,
        Rect windowUiRect,
        double footerHeight)
    {
        double clampedHeight = Math.Max(1, footerHeight);
        double maxAvailWidth = Math.Max(1, Math.Min(monitorUiRect.Width, windowUiRect.Width));
        double width = Math.Clamp(selectionUiRect.Width, 1, maxAvailWidth);

        double minLeft = Math.Max(monitorUiRect.Left, windowUiRect.Left);
        double maxRight = Math.Min(monitorUiRect.Right, windowUiRect.Right);
        double maxLeft = Math.Max(minLeft, maxRight - width);
        double left = Math.Clamp(selectionUiRect.Left, minLeft, maxLeft);

        double minTop = Math.Max(monitorUiRect.Top, windowUiRect.Top);
        double maxBottom = Math.Min(monitorUiRect.Bottom, windowUiRect.Bottom);
        double maxTop = Math.Max(minTop, maxBottom - clampedHeight);
        double preferredTop = selectionUiRect.Bottom + clampedHeight <= maxBottom
            ? selectionUiRect.Bottom
            : selectionUiRect.Bottom - clampedHeight;
        double top = Math.Clamp(preferredTop, minTop, maxTop);

        return new Rect(left, top, width, clampedHeight);
    }

    private static void PositionLocalCanvas(Canvas canvas, Rect uiRect)
    {
        Canvas.SetLeft(canvas, uiRect.Left);
        Canvas.SetTop(canvas, uiRect.Top);
        canvas.Width = uiRect.Width;
        canvas.Height = uiRect.Height;
        canvas.Visibility = Visibility.Visible;
    }

    private void PositionToolbar(Rect uiRect)
    {
        var (monitor, targetPhysX, targetPhysY) = GetActiveMonitorWorkAreaUiRectWithPoint(_selectionPhysicalRect);
        ApplyChromeDpiScaleForPhysicalPoint(targetPhysX, targetPhysY);

        var (toolbarWidth, toolbarHeight) = GetRenderedChromeSize(EditorToolbar);
        var bounds = IntersectWithWindowRect(monitor);
        Rect? footerRect = null;
        if (FooterPreviewBar.Visibility == Visibility.Visible)
        {
            double footerTop = Canvas.GetTop(FooterPreviewBar);
            double footerHeight = Math.Max(FooterPreviewBar.ActualHeight, FooterPreviewBar.DesiredSize.Height);
            if (footerHeight <= 0)
            {
                footerHeight = 42;
            }

            if (!double.IsNaN(footerTop))
            {
                double footerLeft = Canvas.GetLeft(FooterPreviewBar);
                if (double.IsNaN(footerLeft))
                {
                    footerLeft = uiRect.Left;
                }

                double footerWidth = Math.Max(FooterPreviewBar.ActualWidth, FooterPreviewBar.Width);
                if (double.IsNaN(footerWidth) || footerWidth <= 0)
                {
                    footerWidth = uiRect.Width;
                }

                footerRect = new Rect(footerLeft, footerTop, footerWidth, footerHeight);
            }
        }

        var toolbarPos = _startPreSelected && !_toolbarManuallyPositioned
            ? ComputeTopCenteredToolbarPosition(bounds, toolbarWidth, toolbarHeight)
            : ComputeToolbarPosition(uiRect, bounds, toolbarWidth, toolbarHeight, footerRect);
        Canvas.SetLeft(EditorToolbar, toolbarPos.X);
        Canvas.SetTop(EditorToolbar, toolbarPos.Y);
    }

    private Rect IntersectWithWindowRect(Rect monitorUiRect)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return monitorUiRect;
        }

        var windowRect = new Rect(0, 0, ActualWidth, ActualHeight);
        var clipped = Rect.Intersect(monitorUiRect, windowRect);
        return clipped.IsEmpty || clipped.Width < 1 || clipped.Height < 1
            ? windowRect
            : clipped;
    }

    internal static WpfPoint ComputeToolbarPosition(
        Rect selectionUiRect,
        Rect monitorUiRect,
        double toolbarWidth,
        double toolbarHeight,
        Rect? footerUiRect)
    {
        const double margin = 10;

        double maxLeft = Math.Max(monitorUiRect.Left + margin, monitorUiRect.Right - toolbarWidth - margin);
        double maxTop = Math.Max(monitorUiRect.Top + margin, monitorUiRect.Bottom - toolbarHeight - margin);

        double left = Math.Clamp(selectionUiRect.Right - toolbarWidth, monitorUiRect.Left + margin, maxLeft);

        double selectionBottom = footerUiRect.HasValue
            ? Math.Max(selectionUiRect.Bottom, footerUiRect.Value.Bottom)
            : selectionUiRect.Bottom;

        double top;
        if (selectionBottom + margin + toolbarHeight <= monitorUiRect.Bottom - margin)
        {
            // Preferred: below selection (and footer preview if visible)
            top = selectionBottom + margin;
        }
        else if (selectionUiRect.Top - margin - toolbarHeight >= monitorUiRect.Top + margin)
        {
            // Fallback 1: above selection
            top = selectionUiRect.Top - margin - toolbarHeight;
        }
        else
        {
            // Fallback 2 (full-screen / tall selection): dock cleanly at top-center of active monitor
            left = Math.Clamp(monitorUiRect.Left + (monitorUiRect.Width - toolbarWidth) * 0.5, monitorUiRect.Left + margin, maxLeft);
            top = monitorUiRect.Top + 14;
        }

        top = Math.Clamp(top, monitorUiRect.Top + margin, maxTop);
        return new WpfPoint(left, top);
    }

    internal static WpfPoint ComputeTopCenteredToolbarPosition(
        Rect monitorUiRect,
        double toolbarWidth,
        double toolbarHeight)
    {
        const double margin = 10;
        const double topOffset = 14;

        double maxLeft = Math.Max(monitorUiRect.Left + margin, monitorUiRect.Right - toolbarWidth - margin);
        double left = Math.Clamp(
            monitorUiRect.Left + (monitorUiRect.Width - toolbarWidth) * 0.5,
            monitorUiRect.Left + margin,
            maxLeft);

        double maxTop = Math.Max(monitorUiRect.Top + margin, monitorUiRect.Bottom - toolbarHeight - margin);
        double top = Math.Clamp(monitorUiRect.Top + topOffset, monitorUiRect.Top + margin, maxTop);

        return new WpfPoint(left, top);
    }

    private void ClampToolbarToMonitor()
    {
        if (EditorToolbar.Visibility != Visibility.Visible)
        {
            return;
        }

        double currentLeft = Canvas.GetLeft(EditorToolbar);
        double currentTop = Canvas.GetTop(EditorToolbar);
        if (double.IsNaN(currentLeft) || double.IsNaN(currentTop))
        {
            PositionToolbar(_selectionUiRect);
            return;
        }

        var (initialWidth, initialHeight) = GetRenderedChromeSize(EditorToolbar);
        var centerUi = new WpfPoint(currentLeft + initialWidth * 0.5, currentTop + initialHeight * 0.5);
        UpdateChromeDpiScaleForUiPoint(centerUi);
        var (toolbarWidth, toolbarHeight) = GetRenderedChromeSize(EditorToolbar);

        var monitor = IntersectWithWindowRect(GetMonitorWorkAreaUiRectAtUiPoint(centerUi));
        const double margin = 6;
        double maxLeft = Math.Max(monitor.Left + margin, monitor.Right - toolbarWidth - margin);
        double maxTop = Math.Max(monitor.Top + margin, monitor.Bottom - toolbarHeight - margin);

        Canvas.SetLeft(EditorToolbar, Math.Clamp(currentLeft, monitor.Left + margin, maxLeft));
        Canvas.SetTop(EditorToolbar, Math.Clamp(currentTop, monitor.Top + margin, maxTop));
    }

    internal static double ComputeChromeDpiCompensationScale(double monitorDpi, double windowDpi)
    {
        if (monitorDpi <= 0 || windowDpi <= 0 || double.IsNaN(monitorDpi) || double.IsNaN(windowDpi))
        {
            return 1.0;
        }

        double ratio = monitorDpi / windowDpi;
        if (Math.Abs(ratio - 1.0) < 0.01)
        {
            return 1.0;
        }

        return Math.Clamp(ratio, 0.4, 2.5);
    }

    private (double Width, double Height) GetRenderedChromeSize(FrameworkElement element)
    {
        element.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        double width = element.DesiredSize.Width > 0 ? element.DesiredSize.Width : element.ActualWidth * _chromeDpiScale;
        double height = element.DesiredSize.Height > 0 ? element.DesiredSize.Height : element.ActualHeight * _chromeDpiScale;
        return (width, height);
    }

    private void UpdateChromeDpiScaleForUiPoint(WpfPoint uiPoint)
    {
        double scaleX = ActualWidth > 0 ? _capturedScreen.PhysicalBounds.Width / ActualWidth : 1.0;
        double scaleY = ActualHeight > 0 ? _capturedScreen.PhysicalBounds.Height / ActualHeight : 1.0;
        int physX = _capturedScreen.PhysicalBounds.Left + (int)Math.Round(uiPoint.X * scaleX);
        int physY = _capturedScreen.PhysicalBounds.Top + (int)Math.Round(uiPoint.Y * scaleY);
        ApplyChromeDpiScaleForPhysicalPoint(physX, physY);
    }

    private void ApplyChromeDpiScaleForPhysicalPoint(int physX, int physY)
    {
        double windowDpi = VisualTreeHelper.GetDpi(this).PixelsPerInchX;
        double monitorDpi = GetMonitorEffectiveDpiAtPhysicalPoint(physX, physY, windowDpi);
        double targetScale = ComputeChromeDpiCompensationScale(monitorDpi, windowDpi);

        if (Math.Abs(targetScale - _chromeDpiScale) < 0.005)
        {
            return;
        }

        _chromeDpiScale = targetScale;
        Transform transform = Math.Abs(targetScale - 1.0) < 0.005
            ? Transform.Identity
            : new ScaleTransform(targetScale, targetScale);
        if (transform.CanFreeze)
        {
            transform.Freeze();
        }

        EditorToolbar.LayoutTransform = transform;
        ShapesPopup.LayoutTransform = transform;
        StylePopup.LayoutTransform = transform;
        PiiPopup.LayoutTransform = transform;
        CopyPopup.LayoutTransform = transform;
        SavePopup.LayoutTransform = transform;
        ToolbarTooltipPill.LayoutTransform = transform;
        HintBanner.LayoutTransform = transform;
        SizeBadge.LayoutTransform = transform;
    }

    private static double GetMonitorEffectiveDpiAtPhysicalPoint(int physX, int physY, double fallbackDpi)
    {
        try
        {
            IntPtr hMonitor = MonitorFromPoint(new POINT { x = physX, y = physY }, MONITOR_DEFAULTTONEAREST);
            if (hMonitor != IntPtr.Zero && GetDpiForMonitor(hMonitor, 0, out uint dpiX, out _) == 0 && dpiX > 0)
            {
                return dpiX;
            }
        }
        catch
        {
            // Fallback to window DPI on older environments where shcore.dll is unavailable.
        }

        return fallbackDpi;
    }

    private Rect GetActiveMonitorWorkAreaUiRect(DrawingRectangle selectionPhysicalRect) =>
        GetActiveMonitorWorkAreaUiRectWithPoint(selectionPhysicalRect).WorkArea;

    private (Rect WorkArea, int TargetPhysX, int TargetPhysY) GetActiveMonitorWorkAreaUiRectWithPoint(DrawingRectangle selectionPhysicalRect)
    {
        int targetPhysX = _capturedScreen.PhysicalBounds.Left + selectionPhysicalRect.Left + selectionPhysicalRect.Width / 2;
        int targetPhysY = _capturedScreen.PhysicalBounds.Top + selectionPhysicalRect.Top + selectionPhysicalRect.Height / 2;
        var (monitorBounds, workArea) = GetMonitorAreasPhysicalRect(targetPhysX, targetPhysY);

        if ((selectionPhysicalRect.Width > monitorBounds.Width || selectionPhysicalRect.Height > monitorBounds.Height)
            && GetPhysicalCursorPos(out var cursorPt))
        {
            targetPhysX = cursorPt.x;
            targetPhysY = cursorPt.y;
            (_, workArea) = GetMonitorAreasPhysicalRect(cursorPt.x, cursorPt.y);
        }

        return (MapPhysicalScreenBoundsToUi(workArea), targetPhysX, targetPhysY);
    }

    private Rect GetMonitorWorkAreaUiRectAtUiPoint(WpfPoint uiPoint)
    {
        double scaleX = ActualWidth > 0 ? _capturedScreen.PhysicalBounds.Width / ActualWidth : 1.0;
        double scaleY = ActualHeight > 0 ? _capturedScreen.PhysicalBounds.Height / ActualHeight : 1.0;
        int physX = _capturedScreen.PhysicalBounds.Left + (int)Math.Round(uiPoint.X * scaleX);
        int physY = _capturedScreen.PhysicalBounds.Top + (int)Math.Round(uiPoint.Y * scaleY);
        var (_, workArea) = GetMonitorAreasPhysicalRect(physX, physY);
        return MapPhysicalScreenBoundsToUi(workArea);
    }

    private static (DrawingRectangle MonitorBounds, DrawingRectangle WorkArea) GetMonitorAreasPhysicalRect(int physX, int physY)
    {
        var pt = new POINT { x = physX, y = physY };
        IntPtr hMonitor = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
        if (hMonitor != IntPtr.Zero)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(hMonitor, ref info))
            {
                var mon = DrawingRectangle.FromLTRB(
                    info.rcMonitor.Left,
                    info.rcMonitor.Top,
                    info.rcMonitor.Right,
                    info.rcMonitor.Bottom);
                var work = DrawingRectangle.FromLTRB(
                    info.rcWork.Left,
                    info.rcWork.Top,
                    info.rcWork.Right,
                    info.rcWork.Bottom);
                return (mon, work);
            }
        }

        var screen = System.Windows.Forms.Screen.FromPoint(new DrawingPoint(physX, physY));
        return (screen.Bounds, screen.WorkingArea);
    }

    private Rect MapPhysicalScreenBoundsToUi(DrawingRectangle physicalArea)
    {
        double scaleX = ActualWidth > 0 ? _capturedScreen.PhysicalBounds.Width / ActualWidth : 1.0;
        double scaleY = ActualHeight > 0 ? _capturedScreen.PhysicalBounds.Height / ActualHeight : 1.0;

        double left = (physicalArea.Left - _capturedScreen.PhysicalBounds.Left) / scaleX;
        double top = (physicalArea.Top - _capturedScreen.PhysicalBounds.Top) / scaleY;
        double width = physicalArea.Width / scaleX;
        double height = physicalArea.Height / scaleY;

        return new Rect(left, top, Math.Max(1, width), Math.Max(1, height));
    }

    private void CommitDraft(WpfPoint startLocal, WpfPoint endLocal)
    {
        var pStart = MapLocalUiToPhysicalPoint(startLocal);
        var pEnd = MapLocalUiToPhysicalPoint(endLocal);
        double uiDistance = double.Hypot(endLocal.X - startLocal.X, endLocal.Y - startLocal.Y);
        double scale = GetDpiScale();

        switch (_activeTool)
        {
            case AnnotationTool.Rectangle:
            {
                var rect = MakeDrawingRect(pStart, pEnd);
                if (rect.Width >= 4 && rect.Height >= 4)
                {
                    _annotations.AddRectangle(rect, _activeColor, GetRectangleThickness(scale));
                    RefreshPreview();
                }
                break;
            }
            case AnnotationTool.Ellipse:
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                {
                    endLocal = SnapSquareEndpoint(startLocal, endLocal);
                    pEnd = MapLocalUiToPhysicalPoint(endLocal);
                }

                var rect = MakeDrawingRect(pStart, pEnd);
                if (rect.Width >= 4 && rect.Height >= 4)
                {
                    _annotations.AddEllipse(rect, _activeColor, GetRectangleThickness(scale));
                    RefreshPreview();
                }
                break;
            }
            case AnnotationTool.Line:
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                {
                    endLocal = SnapArrowEndpoint(startLocal, endLocal);
                    pEnd = MapLocalUiToPhysicalPoint(endLocal);
                    uiDistance = double.Hypot(endLocal.X - startLocal.X, endLocal.Y - startLocal.Y);
                }

                if (uiDistance >= 6)
                {
                    _annotations.AddLine(pStart, pEnd, _activeColor, GetArrowThickness(scale));
                    RefreshPreview();
                }
                break;
            }
            case AnnotationTool.Arrow:
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                {
                    endLocal = SnapArrowEndpoint(startLocal, endLocal);
                    pEnd = MapLocalUiToPhysicalPoint(endLocal);
                    uiDistance = double.Hypot(endLocal.X - startLocal.X, endLocal.Y - startLocal.Y);
                }

                if (uiDistance >= 6)
                {
                    _annotations.AddArrow(pStart, pEnd, _activeColor, GetArrowThickness(scale));
                    RefreshPreview();
                }
                break;
            }
            case AnnotationTool.Blur:
            {
                if (uiDistance < 5)
                {
                    // Clicking an existing blur region toggles that individual region on/off
                    var hit = _annotations.FindTopmostBlurRegionAt(pStart);
                    if (hit is not null)
                    {
                        _annotations.ToggleBlurRegion(hit.Id);
                        RefreshPreview();
                    }
                    return;
                }

                var rect = MakeDrawingRect(pStart, pEnd);
                if (rect.Width >= 4 && rect.Height >= 4)
                {
                    int strength = Math.Max(8, (int)Math.Round(12.0 * scale));
                    _annotations.AddBlurRegion(rect, strength);
                    RefreshPreview();
                }
                break;
            }
            case AnnotationTool.Highlighter:
            {
                var rect = MakeDrawingRect(pStart, pEnd);
                if (rect.Width >= 4 && rect.Height >= 4)
                {
                    _annotations.AddHighlight(rect, _activeColor);
                    RefreshPreview();
                }
                break;
            }
        }
    }

    private void RenderLiveDraft(WpfPoint currentLocal)
    {
        LiveDrawCanvas.Children.Clear();
        var strokeBrush = new SolidColorBrush(ToWpfColor(_activeColor));

        switch (_activeTool)
        {
            case AnnotationTool.Rectangle:
            {
                var r = MakeRect(_drawStartLocal, currentLocal);
                var rectShape = new WpfRectangle
                {
                    Width = r.Width,
                    Height = r.Height,
                    Stroke = strokeBrush,
                    StrokeThickness = GetRectangleThickness(1.0)
                };
                Canvas.SetLeft(rectShape, r.Left);
                Canvas.SetTop(rectShape, r.Top);
                LiveDrawCanvas.Children.Add(rectShape);
                break;
            }
            case AnnotationTool.Ellipse:
            {
                var effectiveEnd = (Keyboard.Modifiers & ModifierKeys.Shift) != 0
                    ? SnapSquareEndpoint(_drawStartLocal, currentLocal)
                    : currentLocal;
                var r = MakeRect(_drawStartLocal, effectiveEnd);
                var ellipseShape = new System.Windows.Shapes.Ellipse
                {
                    Width = r.Width,
                    Height = r.Height,
                    Stroke = strokeBrush,
                    StrokeThickness = GetRectangleThickness(1.0)
                };
                Canvas.SetLeft(ellipseShape, r.Left);
                Canvas.SetTop(ellipseShape, r.Top);
                LiveDrawCanvas.Children.Add(ellipseShape);
                break;
            }
            case AnnotationTool.Line:
            {
                var effectiveEnd = (Keyboard.Modifiers & ModifierKeys.Shift) != 0
                    ? SnapArrowEndpoint(_drawStartLocal, currentLocal)
                    : currentLocal;
                var line = new Line
                {
                    X1 = _drawStartLocal.X,
                    Y1 = _drawStartLocal.Y,
                    X2 = effectiveEnd.X,
                    Y2 = effectiveEnd.Y,
                    Stroke = strokeBrush,
                    StrokeThickness = GetArrowThickness(1.0),
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                LiveDrawCanvas.Children.Add(line);
                break;
            }
            case AnnotationTool.Blur:
            {
                var r = MakeRect(_drawStartLocal, currentLocal);
                var rectShape = new WpfRectangle
                {
                    Width = r.Width,
                    Height = r.Height,
                    Stroke = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248)),
                    StrokeThickness = 1.5,
                    StrokeDashArray = [4, 3],
                    Fill = new SolidColorBrush(WpfColor.FromArgb(65, 56, 189, 248))
                };
                Canvas.SetLeft(rectShape, r.Left);
                Canvas.SetTop(rectShape, r.Top);
                LiveDrawCanvas.Children.Add(rectShape);
                break;
            }
            case AnnotationTool.Arrow:
            {
                var effectiveEnd = (Keyboard.Modifiers & ModifierKeys.Shift) != 0
                    ? SnapArrowEndpoint(_drawStartLocal, currentLocal)
                    : currentLocal;
                var line = new Line
                {
                    X1 = _drawStartLocal.X,
                    Y1 = _drawStartLocal.Y,
                    X2 = effectiveEnd.X,
                    Y2 = effectiveEnd.Y,
                    Stroke = strokeBrush,
                    StrokeThickness = GetArrowThickness(1.0),
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Triangle
                };
                LiveDrawCanvas.Children.Add(line);
                break;
            }
            case AnnotationTool.Highlighter:
            {
                var r = MakeRect(_drawStartLocal, currentLocal);
                var rectShape = new WpfRectangle
                {
                    Width = r.Width,
                    Height = r.Height,
                    Fill = new SolidColorBrush(WpfColor.FromArgb(105, _activeColor.R, _activeColor.G, _activeColor.B))
                };
                Canvas.SetLeft(rectShape, r.Left);
                Canvas.SetTop(rectShape, r.Top);
                LiveDrawCanvas.Children.Add(rectShape);
                break;
            }
        }
    }

    private void RefreshPreview()
    {
        if (_baseCroppedBitmap is null)
        {
            return;
        }

        using var rendered = AnnotationRenderer.Render(_baseCroppedBitmap, _annotations);
        PreviewImage.Source = ScreenshotExporter.ToBitmapSource(rendered);

        RefreshBlurIndicators();
        UpdateToolbarState();
    }

    internal static bool ShouldShowDisabledBlurIndicators(AnnotationTool activeTool) =>
        activeTool == AnnotationTool.Blur;

    private void RefreshBlurIndicators()
    {
        BlurIndicatorCanvas.Children.Clear();

        if (!ShouldShowDisabledBlurIndicators(_activeTool))
        {
            return;
        }

        if (_selectionPhysicalRect.Width <= 0 || _selectionPhysicalRect.Height <= 0)
        {
            return;
        }

        double invScaleX = _selectionUiRect.Width / _selectionPhysicalRect.Width;
        double invScaleY = _selectionUiRect.Height / _selectionPhysicalRect.Height;

        foreach (var blur in _annotations.BlurRegions)
        {
            bool effectiveEnabled = _annotations.IsBlurEnabled && blur.IsEnabled;
            if (effectiveEnabled)
            {
                continue;
            }

            var outline = new WpfRectangle
            {
                Width = Math.Max(2, blur.Bounds.Width * invScaleX),
                Height = Math.Max(2, blur.Bounds.Height * invScaleY),
                Stroke = new SolidColorBrush(WpfColor.FromRgb(245, 158, 11)),
                StrokeThickness = 1.5,
                StrokeDashArray = [4, 3],
                Fill = new SolidColorBrush(WpfColor.FromArgb(35, 245, 158, 11))
            };
            Canvas.SetLeft(outline, blur.Bounds.X * invScaleX);
            Canvas.SetTop(outline, blur.Bounds.Y * invScaleY);
            BlurIndicatorCanvas.Children.Add(outline);
        }
    }

    private void UpdateToolbarState()
    {
        var activeBg = new SolidColorBrush(WpfColor.FromRgb(51, 65, 85));
        var activeBorder = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248));

        SetToolButtonActive(ShapesMenuButton, IsShapeTool(_activeTool), activeBg, activeBorder);
        SetToolButtonActive(RectToolButton, _activeTool == AnnotationTool.Rectangle, activeBg, activeBorder);
        SetToolButtonActive(EllipseToolButton, _activeTool == AnnotationTool.Ellipse, activeBg, activeBorder);
        SetToolButtonActive(LineToolButton, _activeTool == AnnotationTool.Line, activeBg, activeBorder);
        SetToolButtonActive(ArrowToolButton, _activeTool == AnnotationTool.Arrow, activeBg, activeBorder);
        SetToolButtonActive(StepToolButton, _activeTool == AnnotationTool.StepBadge, activeBg, activeBorder);
        SetToolButtonActive(BlurToolButton, _activeTool == AnnotationTool.Blur, activeBg, activeBorder);
        SetToolButtonActive(HighlighterToolButton, _activeTool == AnnotationTool.Highlighter, activeBg, activeBorder);
        SetToolButtonActive(TextToolButton, _activeTool == AnnotationTool.Text, activeBg, activeBorder);

        UpdateShapesMenuIcon();
        StyleColorDot.Fill = new SolidColorBrush(ToWpfColor(_activeColor));

        StepToolNumberText.Text = _annotations.NextStepNumber.ToString();
        UndoButton.IsEnabled = _annotations.CanUndo;
        string sizeText = $"{_sizePercent}%";
        SizeToggleText.Text = sizeText;
        StyleSizeBadgeText.Text = sizeText;
        UpdateSizePreviewDot();
        SyncStyleThicknessSlider();

        if (_annotations.RedactionStyle == RedactionStyle.Solid)
        {
            RedactionStyleText.Text = "Style: Solid";
            RedactionStyleButton.Background = activeBg;
            RedactionStyleButton.BorderBrush = activeBorder;
            RedactionStyleButton.Foreground = new SolidColorBrush(WpfColor.FromRgb(248, 250, 252));
        }
        else
        {
            RedactionStyleText.Text = "Style: Mosaic";
            RedactionStyleButton.Background = WpfBrushes.Transparent;
            RedactionStyleButton.BorderBrush = WpfBrushes.Transparent;
            RedactionStyleButton.Foreground = new SolidColorBrush(WpfColor.FromRgb(226, 232, 240));
        }

        int blurTotal = _annotations.BlurRegionCount;
        if (_annotations.IsBlurEnabled)
        {
            ToggleBlurText.Text = "Blur: ON";
            ToggleBlurButton.BorderBrush = blurTotal > 0 ? activeBorder : WpfBrushes.Transparent;
            ToggleBlurButton.Foreground = new SolidColorBrush(WpfColor.FromRgb(226, 232, 240));
        }
        else
        {
            ToggleBlurText.Text = "Blur: OFF";
            ToggleBlurButton.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(245, 158, 11));
            ToggleBlurButton.Foreground = new SolidColorBrush(WpfColor.FromRgb(251, 191, 36));
        }

        var defaultFg = new SolidColorBrush(WpfColor.FromRgb(226, 232, 240));
        if (_isScanningPii)
        {
            AutoBlurText.Text = FormatAutoBlurButtonText(
                isScanning: true,
                _needsPiiRescan,
                _hasScannedPii,
                _annotations.AutoBlurRegionCount,
                _annotations.EnabledAutoBlurRegionCount);
            AutoBlurButton.IsEnabled = false;
            PiiQuickActionButton.IsEnabled = false;
            PiiSplitGroup.BorderBrush = activeBorder;
            PiiMenuButtonText.Foreground = defaultFg;
            PiiShieldIcon.Stroke = defaultFg;
        }
        else
        {
            AutoBlurButton.IsEnabled = true;
            PiiQuickActionButton.IsEnabled = true;
            int piiTotal = _annotations.AutoBlurRegionCount;
            int piiEnabled = _annotations.EnabledAutoBlurRegionCount;
            AutoBlurText.Text = FormatAutoBlurButtonText(
                isScanning: false,
                _needsPiiRescan,
                _hasScannedPii,
                piiTotal,
                piiEnabled);

            if (_needsPiiRescan)
            {
                var rescanFg = new SolidColorBrush(WpfColor.FromRgb(125, 211, 252));
                const string rescanHint = "PII Auto-Blur (P) — Selection resized; click to re-scan";
                AutoBlurButton.BorderBrush = activeBorder;
                AutoBlurButton.Foreground = rescanFg;
                PiiSplitGroup.BorderBrush = activeBorder;
                PiiMenuButtonText.Foreground = rescanFg;
                PiiShieldIcon.Stroke = rescanFg;
                SetHintText(AutoBlurButton, rescanHint);
                SetHintText(PiiQuickActionButton, rescanHint);
            }
            else if (piiTotal > 0)
            {
                if (piiEnabled > 0)
                {
                    var foundBorder = new SolidColorBrush(WpfColor.FromRgb(34, 197, 94));
                    var foundFg = new SolidColorBrush(WpfColor.FromRgb(74, 222, 128));
                    const string foundHint = "PII Auto-Blur (P) — Hide auto-detected PII blur regions";
                    AutoBlurButton.BorderBrush = foundBorder;
                    AutoBlurButton.Foreground = foundFg;
                    PiiSplitGroup.BorderBrush = foundBorder;
                    PiiMenuButtonText.Foreground = foundFg;
                    PiiShieldIcon.Stroke = foundFg;
                    SetHintText(AutoBlurButton, foundHint);
                    SetHintText(PiiQuickActionButton, foundHint);
                }
                else
                {
                    var pausedBorder = new SolidColorBrush(WpfColor.FromRgb(245, 158, 11));
                    var pausedFg = new SolidColorBrush(WpfColor.FromRgb(251, 191, 36));
                    const string pausedHint = "PII Auto-Blur (P) — Show auto-detected PII blur regions";
                    AutoBlurButton.BorderBrush = pausedBorder;
                    AutoBlurButton.Foreground = pausedFg;
                    PiiSplitGroup.BorderBrush = pausedBorder;
                    PiiMenuButtonText.Foreground = pausedFg;
                    PiiShieldIcon.Stroke = pausedFg;
                    SetHintText(AutoBlurButton, pausedHint);
                    SetHintText(PiiQuickActionButton, pausedHint);
                }
            }
            else if (_hasScannedPii)
            {
                const string emptyHint = "PII Auto-Blur (P) — Nothing found; click to re-scan";
                AutoBlurButton.BorderBrush = WpfBrushes.Transparent;
                AutoBlurButton.Foreground = defaultFg;
                PiiSplitGroup.BorderBrush = WpfBrushes.Transparent;
                PiiMenuButtonText.Foreground = defaultFg;
                PiiShieldIcon.Stroke = defaultFg;
                SetHintText(AutoBlurButton, emptyHint);
                SetHintText(PiiQuickActionButton, emptyHint);
            }
            else
            {
                const string idleHint = "PII Auto-Blur (P) — Detect & blur sensitive data locally via OCR";
                AutoBlurButton.BorderBrush = WpfBrushes.Transparent;
                AutoBlurButton.Foreground = defaultFg;
                PiiSplitGroup.BorderBrush = WpfBrushes.Transparent;
                PiiMenuButtonText.Foreground = defaultFg;
                PiiShieldIcon.Stroke = defaultFg;
                SetHintText(AutoBlurButton, idleHint);
                SetHintText(PiiQuickActionButton, idleHint);
            }
        }

        PiiMenuButtonText.Text = AutoBlurText.Text;

        string contextSummary = ContextFormatter.FormatTooltipSummary(_context);
        SetToolButtonActive(QaFooterQuickButton, _includeContextFooter, activeBg, activeBorder);
        QaFooterIconFrame.Stroke = _includeContextFooter
            ? new SolidColorBrush(WpfColor.FromRgb(248, 250, 252))
            : defaultFg;
        QaFooterIconBar.Background = _includeContextFooter
            ? activeBorder
            : new SolidColorBrush(WpfColor.FromRgb(148, 163, 184));

        string footerState = _includeContextFooter ? "ON" : "OFF";
        SetHintText(QaFooterQuickButton, $"QA Footer: {footerState} (F) — Append OS, app & sanitized URL bar\n\n{contextSummary}");
        SetHintText(CopyMarkdownButton, $"Copy QA Markdown (M) — Copy environment block for bug reports\n\n{contextSummary}");

        UpdateColorSwatchSelection(ColorRedButton, "#EF4444");
        UpdateColorSwatchSelection(ColorAmberButton, "#F59E0B");
        UpdateColorSwatchSelection(ColorGreenButton, "#22C55E");
        UpdateColorSwatchSelection(ColorBlueButton, "#38BDF8");
        UpdateColorSwatchSelection(ColorPurpleButton, "#A855F7");
        UpdateColorSwatchSelection(ColorPinkButton, "#EC4899");
        UpdateColorSwatchSelection(ColorWhiteButton, "#F8FAFC");
        UpdateColorSwatchSelection(ColorBlackButton, "#0F172A");
    }

    internal static string FormatAutoBlurButtonText(
        bool isScanning,
        bool needsRescan,
        bool hasScanned,
        int piiTotal,
        int piiEnabled)
    {
        if (isScanning)
        {
            return "Scan...";
        }

        if (needsRescan)
        {
            return piiTotal > 0 ? $"PII: {piiTotal}*" : "PII*";
        }

        if (piiTotal > 0)
        {
            if (piiEnabled > 0)
            {
                return piiEnabled == piiTotal
                    ? $"PII: {piiTotal}"
                    : $"PII: {piiEnabled}/{piiTotal}";
            }

            return $"PII OFF ({piiTotal})";
        }

        return hasScanned ? "PII: 0" : "PII";
    }

    private static void SetToolButtonActive(
        System.Windows.Controls.Button button,
        bool isActive,
        WpfBrush activeBg,
        WpfBrush activeBorder)
    {
        button.Background = isActive ? activeBg : WpfBrushes.Transparent;
        button.BorderBrush = isActive ? activeBorder : WpfBrushes.Transparent;
    }

    internal static bool IsShapeTool(AnnotationTool tool) =>
        tool is AnnotationTool.Rectangle or AnnotationTool.Ellipse or AnnotationTool.Line or AnnotationTool.Arrow;

    private void UpdateShapesMenuIcon()
    {
        ShapesRectIcon.Visibility = _lastShapeTool == AnnotationTool.Rectangle ? Visibility.Visible : Visibility.Collapsed;
        ShapesEllipseIcon.Visibility = _lastShapeTool == AnnotationTool.Ellipse ? Visibility.Visible : Visibility.Collapsed;
        ShapesLineIcon.Visibility = _lastShapeTool == AnnotationTool.Line ? Visibility.Visible : Visibility.Collapsed;
        ShapesArrowIcon.Visibility = _lastShapeTool == AnnotationTool.Arrow ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SyncStyleThicknessSlider()
    {
        double value = _sizePercent;
        if (Math.Abs(StyleThicknessSlider.Value - value) < 0.001)
        {
            return;
        }

        _suppressSizeSliderSync = true;
        try
        {
            StyleThicknessSlider.Value = value;
        }
        finally
        {
            _suppressSizeSliderSync = false;
        }
    }

    private void StyleThicknessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSizeSliderSync || SizePreviewDot is null || SizeToggleText is null)
        {
            return;
        }

        int percent = Math.Clamp((int)Math.Round(StyleThicknessSlider.Value), 50, 200);
        if (percent == _sizePercent)
        {
            return;
        }

        _sizePercent = percent;
        UpdateToolbarState();
    }

    private void UpdateColorSwatchSelection(System.Windows.Controls.Button button, string hex)
    {
        var c = ColorTranslator.FromHtml(hex);
        bool isSelected = c.R == _activeColor.R && c.G == _activeColor.G && c.B == _activeColor.B;
        if (isSelected)
        {
            button.BorderBrush = WpfBrushes.White;
        }
        else if (ReferenceEquals(button, ColorBlackButton))
        {
            button.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(100, 116, 139));
        }
        else
        {
            button.BorderBrush = WpfBrushes.Transparent;
        }
    }

    private void UpdateSizePreviewDot()
    {
        double diameter = 4.0 + Math.Clamp(_sizePercent - 50, 0, 150) / 150.0 * 10.0;
        SizePreviewDot.Width = diameter;
        SizePreviewDot.Height = diameter;
        SizePreviewDot.Fill = new SolidColorBrush(ToWpfColor(_activeColor));
    }

    private void SelectTool(AnnotationTool tool)
    {
        if (_isEditingText)
        {
            CommitInlineText();
        }

        if (IsShapeTool(tool))
        {
            _lastShapeTool = tool;
        }

        _activeTool = tool;
        CloseAllToolbarPopups();
        UpdateToolbarState();
        RefreshBlurIndicators();
    }

    private void BeginInlineTextEdit(WpfPoint globalPos, WpfPoint localPoint)
    {
        HideToolbarTooltip();
        _pendingTextPhysicalPoint = MapLocalUiToPhysicalPoint(localPoint);
        _isEditingText = true;

        InlineTextEditor.Text = string.Empty;
        InlineTextEditor.Foreground = new SolidColorBrush(ToWpfColor(_activeColor));
        InlineTextEditor.BorderBrush = new SolidColorBrush(ToWpfColor(_activeColor));
        InlineTextEditor.FontSize = GetTextFontSize(1.0);

        double left = Math.Clamp(globalPos.X, _selectionUiRect.Left + 2, Math.Max(_selectionUiRect.Left + 2, _selectionUiRect.Right - 130));
        double top = Math.Clamp(globalPos.Y, _selectionUiRect.Top + 2, Math.Max(_selectionUiRect.Top + 2, _selectionUiRect.Bottom - 36));
        Canvas.SetLeft(InlineTextEditor, left);
        Canvas.SetTop(InlineTextEditor, top);

        InlineTextEditor.Visibility = Visibility.Visible;
        InlineTextEditor.Focus();
    }

    private void CommitInlineText()
    {
        if (!_isEditingText)
        {
            return;
        }

        string text = InlineTextEditor.Text.Trim();
        _isEditingText = false;
        InlineTextEditor.Visibility = Visibility.Collapsed;
        InlineTextEditor.Text = string.Empty;
        Focus();

        if (!string.IsNullOrWhiteSpace(text))
        {
            _annotations.AddText(_pendingTextPhysicalPoint, text, _activeColor, GetTextFontSize(GetDpiScale()));
            RefreshPreview();
        }
    }

    private void CancelInlineText()
    {
        if (!_isEditingText)
        {
            return;
        }

        _isEditingText = false;
        InlineTextEditor.Visibility = Visibility.Collapsed;
        InlineTextEditor.Text = string.Empty;
        Focus();
    }

    private void InlineTextEditor_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            {
                // Shift+Enter inserts a newline inside InlineTextEditor
                return;
            }

            CommitInlineText();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelInlineText();
            e.Handled = true;
        }
    }

    private void HandleAutoBlurAction()
    {
        if (_isScanningPii)
        {
            return;
        }

        if (_needsPiiRescan)
        {
            _needsPiiRescan = false;
            _ = RunAutoBlurAsync();
            return;
        }

        if (_annotations.AutoBlurRegionCount > 0)
        {
            if (_annotations.EnabledAutoBlurRegionCount > 0)
            {
                _annotations.SetAutoBlurRegionsEnabled(false);
            }
            else
            {
                if (!_annotations.IsBlurEnabled)
                {
                    _annotations.IsBlurEnabled = true;
                }

                _annotations.SetAutoBlurRegionsEnabled(true);
            }

            RefreshPreview();
            return;
        }

        _ = RunAutoBlurAsync();
    }

    private async Task RunAutoBlurAsync()
    {
        if (_baseCroppedBitmap is null)
        {
            return;
        }

        _autoBlurCts?.Cancel();
        _autoBlurCts?.Dispose();
        var cts = new CancellationTokenSource();
        _autoBlurCts = cts;
        var token = cts.Token;
        int generation = _ocrCacheGeneration;

        _isScanningPii = true;
        UpdateToolbarState();

        try
        {
            IReadOnlyList<OcrLineBox> lines;
            int width;
            int height;

            if (_cachedOcrLines is not null)
            {
                lines = _cachedOcrLines;
                width = _baseCroppedBitmap.Width;
                height = _baseCroppedBitmap.Height;
            }
            else
            {
                using var scanBitmap = (Bitmap)_baseCroppedBitmap.Clone();
                width = scanBitmap.Width;
                height = scanBitmap.Height;
                lines = await Task.Run(() => _ocrService.RecognizeAsync(scanBitmap), token);
                if (token.IsCancellationRequested || !IsLoaded || generation != _ocrCacheGeneration)
                {
                    return;
                }

                _cachedOcrLines = lines;
            }

            var matches = PiiDetector.Detect(lines, new System.Drawing.Size(width, height), customRules: _customPiiRules);

            if (token.IsCancellationRequested || !IsLoaded || generation != _ocrCacheGeneration)
            {
                return;
            }

            int strength = Math.Max(8, (int)Math.Round(12.0 * GetDpiScale()));
            MergeDetectedPiiRegions(_annotations, matches, strength);

            _hasScannedPii = true;
            _needsPiiRescan = false;
            RefreshPreview();
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer selection/resize or window close
        }
        catch
        {
            _hasScannedPii = true;
        }
        finally
        {
            if (ReferenceEquals(_autoBlurCts, cts))
            {
                _isScanningPii = false;
                if (IsLoaded)
                {
                    UpdateToolbarState();
                    EditorToolbar.UpdateLayout();
                    ClampToolbarToMonitor();
                }
            }
        }
    }

    internal static int MergeDetectedPiiRegions(
        AnnotationDocument document,
        IEnumerable<PiiMatch> matches,
        int strength)
    {
        int added = 0;

        foreach (var match in matches)
        {
            if (HasOverlappingBlurRegion(document.BlurRegions, match.Bounds))
            {
                continue;
            }

            document.AddBlurRegion(match.Bounds, strength, label: match.Category);
            added++;
        }

        if (added > 0 && !document.IsBlurEnabled)
        {
            document.ToggleAllBlur();
        }

        return added;
    }

    internal static bool HasOverlappingBlurRegion(
        IEnumerable<BlurRegionAnnotation> existingRegions,
        DrawingRectangle candidate,
        double overlapThreshold = 0.7)
    {
        foreach (var existing in existingRegions)
        {
            var intersection = DrawingRectangle.Intersect(existing.Bounds, candidate);
            if (intersection.IsEmpty)
            {
                continue;
            }

            double overlapArea = (double)intersection.Width * intersection.Height;
            double candidateArea = Math.Max(1.0, (double)candidate.Width * candidate.Height);
            if (overlapArea / candidateArea >= overlapThreshold)
            {
                return true;
            }
        }

        return false;
    }

    private void ToggleAllBlur()
    {
        _annotations.ToggleAllBlur();
        RefreshPreview();
        ClampToolbarToMonitor();
    }

    private void ToggleRedactionStyle()
    {
        _annotations.RedactionStyle = _annotations.RedactionStyle == RedactionStyle.Mosaic
            ? RedactionStyle.Solid
            : RedactionStyle.Mosaic;
        RefreshPreview();
        ClampToolbarToMonitor();
    }

    private void CycleAnnotationSize()
    {
        _sizePercent = _sizePercent switch
        {
            < 100 => 100,
            < 150 => 150,
            _ => 70
        };
        UpdateToolbarState();
    }

    internal static WpfPoint SnapSquareEndpoint(WpfPoint start, WpfPoint end)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double side = Math.Max(Math.Abs(dx), Math.Abs(dy));
        return new WpfPoint(
            start.X + (dx < 0 ? -side : side),
            start.Y + (dy < 0 ? -side : side));
    }

    internal static WpfPoint SnapArrowEndpoint(WpfPoint start, WpfPoint end)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double distance = double.Hypot(dx, dy);
        if (distance < 1e-6)
        {
            return end;
        }

        double angle = Math.Atan2(dy, dx);
        const double step = Math.PI / 4.0;
        double snappedAngle = Math.Round(angle / step) * step;

        return new WpfPoint(
            start.X + Math.Cos(snappedAngle) * distance,
            start.Y + Math.Sin(snappedAngle) * distance);
    }

    internal static int ParseAnnotationSizePercent(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return 100;
        }

        string trimmed = raw.Trim();
        switch (trimmed.ToUpperInvariant())
        {
            case "S":
                return 70;
            case "M":
                return 100;
            case "L":
                return 150;
        }

        string numeric = trimmed.EndsWith('%') ? trimmed[..^1].Trim() : trimmed;
        if (int.TryParse(numeric, NumberStyles.Integer, CultureInfo.InvariantCulture, out int percent))
        {
            return Math.Clamp(percent, 50, 200);
        }

        return 100;
    }

    internal static StrokeSize StepStrokeSize(StrokeSize current, int wheelDelta)
    {
        if (wheelDelta > 0)
        {
            return current switch
            {
                StrokeSize.Small => StrokeSize.Medium,
                StrokeSize.Medium => StrokeSize.Large,
                _ => StrokeSize.Large
            };
        }

        if (wheelDelta < 0)
        {
            return current switch
            {
                StrokeSize.Large => StrokeSize.Medium,
                StrokeSize.Medium => StrokeSize.Small,
                _ => StrokeSize.Small
            };
        }

        return current;
    }

    private double GetSizeFactor() => _sizePercent / 100.0;

    private float GetRectangleThickness(double scale) => (float)(3.0 * GetSizeFactor() * scale);

    private float GetArrowThickness(double scale) => (float)(3.5 * GetSizeFactor() * scale);

    private float GetStepBadgeRadius(double scale) => (float)Math.Max(6.0, 14.0 * GetSizeFactor() * scale);

    private float GetTextFontSize(double scale) => (float)Math.Max(8.0, 18.0 * GetSizeFactor() * scale);

    private void ToggleFooter()
    {
        _includeContextFooter = !_includeContextFooter;
        UpdateFooterPreview();
        UpdateToolbarState();
        EditorToolbar.UpdateLayout();
        if (!_toolbarManuallyPositioned)
        {
            PositionToolbar(_selectionUiRect);
        }
        else
        {
            ClampToolbarToMonitor();
        }

        if (_autoBlurOnSelect && _needsPiiRescan && _selectionPhysicalRect.Width >= 20 && _selectionPhysicalRect.Height >= 20)
        {
            _ = RunAutoBlurAsync();
        }
    }

    private void CopyMarkdownToClipboard()
    {
        string markdown = ContextFormatter.FormatMarkdown(_context);
        System.Windows.Clipboard.SetText(markdown);

        CopyMarkdownText.Text = "Copy QA Markdown ✓";
        CopyMarkdownButton.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(34, 197, 94));
        CopyMarkdownButton.Foreground = new SolidColorBrush(WpfColor.FromRgb(74, 222, 128));

        _mdFeedbackTimer?.Stop();
        _mdFeedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _mdFeedbackTimer.Tick += (_, _) =>
        {
            _mdFeedbackTimer?.Stop();
            CopyMarkdownText.Text = "Copy QA Markdown (M)";
            CopyMarkdownButton.BorderBrush = WpfBrushes.Transparent;
            CopyMarkdownButton.Foreground = new SolidColorBrush(WpfColor.FromRgb(226, 232, 240));
        };
        _mdFeedbackTimer.Start();
    }

    private async Task CopyOcrTextToClipboardAsync()
    {
        if (_baseCroppedBitmap is null || _isExtractingOcrText)
        {
            return;
        }

        _ocrTextCts?.Cancel();
        _ocrTextCts?.Dispose();
        var cts = new CancellationTokenSource();
        _ocrTextCts = cts;
        var token = cts.Token;
        int generation = _ocrCacheGeneration;

        _ocrTextFeedbackTimer?.Stop();
        _isExtractingOcrText = true;
        CopyTextOcrButton.IsEnabled = false;
        CopyTextOcrText.Text = "Extracting OCR...";
        CopySplitGroup.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(125, 211, 252));

        try
        {
            IReadOnlyList<OcrLineBox> lines;
            if (_cachedOcrLines is not null)
            {
                lines = _cachedOcrLines;
            }
            else
            {
                using var scanBitmap = (Bitmap)_baseCroppedBitmap.Clone();
                lines = await Task.Run(() => _ocrService.RecognizeAsync(scanBitmap), token);
                if (token.IsCancellationRequested || !IsLoaded || generation != _ocrCacheGeneration)
                {
                    return;
                }

                _cachedOcrLines = lines;
            }

            IReadOnlyList<DrawingRectangle>? activeBlurRegions = _annotations.IsBlurEnabled
                ? _annotations.BlurRegions.Where(static r => r.IsEnabled).Select(static r => r.Bounds).ToList()
                : null;

            string text = await Task.Run(() => OcrTextExtractor.ExtractReadableText(lines, activeBlurRegions), token);
            if (token.IsCancellationRequested || !IsLoaded || generation != _ocrCacheGeneration)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(text))
            {
                try
                {
                    System.Windows.Clipboard.SetText(text);
                    ShowOcrTextFeedback(
                        "Copied text ✓",
                        new SolidColorBrush(WpfColor.FromRgb(34, 197, 94)),
                        new SolidColorBrush(WpfColor.FromRgb(74, 222, 128)));
                }
                catch
                {
                    ShowOcrTextFeedback(
                        "Clipboard busy",
                        new SolidColorBrush(WpfColor.FromRgb(239, 68, 68)),
                        new SolidColorBrush(WpfColor.FromRgb(248, 113, 113)));
                }
            }
            else
            {
                ShowOcrTextFeedback(
                    "No text found",
                    new SolidColorBrush(WpfColor.FromRgb(245, 158, 11)),
                    new SolidColorBrush(WpfColor.FromRgb(251, 191, 36)));
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer selection/resize or window close
        }
        catch
        {
            if (IsLoaded && ReferenceEquals(_ocrTextCts, cts))
            {
                ShowOcrTextFeedback(
                    "OCR failed",
                    new SolidColorBrush(WpfColor.FromRgb(239, 68, 68)),
                    new SolidColorBrush(WpfColor.FromRgb(248, 113, 113)));
            }
        }
        finally
        {
            if (ReferenceEquals(_ocrTextCts, cts))
            {
                _isExtractingOcrText = false;
                if (IsLoaded)
                {
                    CopyTextOcrButton.IsEnabled = true;
                }
            }
        }
    }

    private void ShowOcrTextFeedback(string label, SolidColorBrush borderBrush, SolidColorBrush textBrush)
    {
        CopyTextOcrText.Text = label;
        CopyTextOcrButton.BorderBrush = borderBrush;
        CopyTextOcrButton.Foreground = textBrush;
        CopySplitGroup.BorderBrush = borderBrush;

        _ocrTextFeedbackTimer?.Stop();
        _ocrTextFeedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _ocrTextFeedbackTimer.Tick += (_, _) =>
        {
            _ocrTextFeedbackTimer?.Stop();
            CopyTextOcrText.Text = "Copy Text — OCR (E)";
            CopyTextOcrButton.BorderBrush = WpfBrushes.Transparent;
            CopyTextOcrButton.Foreground = new SolidColorBrush(WpfColor.FromRgb(226, 232, 240));
            CopySplitGroup.BorderBrush = WpfBrushes.Transparent;
        };
        _ocrTextFeedbackTimer.Start();
    }

    private bool RemoveAnnotationUnderPointerOrDragging()
    {
        if (_draggingItemId is Guid dragId)
        {
            // Restore the pre-drag position first so Undo brings the item back where it started.
            if (_draggingOriginalSnapshot is not null)
            {
                _annotations.ReplaceItem(_draggingOriginalSnapshot, recordUndo: false);
            }

            _draggingItemId = null;
            _draggingOriginalSnapshot = null;
            _dragDidMove = false;
            if (IsMouseCaptured)
            {
                ReleaseMouseCapture();
            }

            SetToolbarFaded(false);
            Cursor = System.Windows.Input.Cursors.Cross;

            if (!_annotations.RemoveItem(dragId))
            {
                RefreshPreview();
                return false;
            }

            RefreshPreview();
            return true;
        }

        var pos = System.Windows.Input.Mouse.GetPosition(RootGrid);
        if (!_selectionUiRect.Contains(pos))
        {
            return false;
        }

        var physicalPoint = MapLocalUiToPhysicalPoint(ClampToSelectionLocal(pos));
        var hit = _annotations.FindTopmostItemAt(physicalPoint, 10);
        if (hit is null)
        {
            return false;
        }

        if (!_annotations.RemoveItem(hit.Id))
        {
            return false;
        }

        RefreshPreview();

        int hitTolerance = Math.Max(6, (int)Math.Round(8.0 * GetDpiScale()));
        bool stillOverItem = _annotations.FindTopmostItemAt(physicalPoint, hitTolerance) is not null;
        Cursor = stillOverItem ? System.Windows.Input.Cursors.SizeAll : System.Windows.Input.Cursors.Cross;
        return true;
    }

    private void PerformUndo()
    {
        if (_annotations.Undo())
        {
            RefreshPreview();
        }
    }

    private void CompleteWithAction(OverlayAction action)
    {
        EvidenceStepCaption = EvidenceSession.NormalizeCaption(EvidenceCaptionBox?.Text);
        CloseAllToolbarPopups();

        if (_isEditingText)
        {
            CommitInlineText();
        }

        if (_baseCroppedBitmap is null)
        {
            Cancel();
            return;
        }

        var annotated = AnnotationRenderer.Render(_baseCroppedBitmap, _annotations);
        if (_includeContextFooter)
        {
            try
            {
                CroppedResult = ContextFooterRenderer.AppendFooter(annotated, _context);
            }
            finally
            {
                annotated.Dispose();
            }
        }
        else
        {
            CroppedResult = annotated;
        }

        Action = action;
        DialogResult = true;
        Close();
    }

    // Toolbar button handlers
    private void ShapesMenuButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsShapeTool(_activeTool))
        {
            CloseAllToolbarPopups();
            SelectTool(_lastShapeTool);
            return;
        }

        ToggleToolbarPopup(ShapesPopup, ShapesMenuButton);
    }

    private void StyleMenuButton_Click(object sender, RoutedEventArgs e) => ToggleToolbarPopup(StylePopup, StyleMenuButton);
    private void PiiMenuButton_Click(object sender, RoutedEventArgs e) => ToggleToolbarPopup(PiiPopup, PiiSplitGroup);
    private void CopyDropdownButton_Click(object sender, RoutedEventArgs e) => ToggleToolbarPopup(CopyPopup, CopySplitGroup);
    private void SaveDropdownButton_Click(object sender, RoutedEventArgs e) => ToggleToolbarPopup(SavePopup, SaveSplitGroup);
    private void CopyTextOcrButton_Click(object sender, RoutedEventArgs e) => _ = CopyOcrTextToClipboardAsync();

    private void RectToolButton_Click(object sender, RoutedEventArgs e) => SelectTool(AnnotationTool.Rectangle);
    private void EllipseToolButton_Click(object sender, RoutedEventArgs e) => SelectTool(AnnotationTool.Ellipse);
    private void LineToolButton_Click(object sender, RoutedEventArgs e) => SelectTool(AnnotationTool.Line);
    private void ArrowToolButton_Click(object sender, RoutedEventArgs e) => SelectTool(AnnotationTool.Arrow);
    private void StepToolButton_Click(object sender, RoutedEventArgs e) => SelectTool(AnnotationTool.StepBadge);
    private void BlurToolButton_Click(object sender, RoutedEventArgs e) => SelectTool(AnnotationTool.Blur);
    private void HighlighterToolButton_Click(object sender, RoutedEventArgs e) => SelectTool(AnnotationTool.Highlighter);
    private void TextToolButton_Click(object sender, RoutedEventArgs e) => SelectTool(AnnotationTool.Text);
    private void AutoBlurButton_Click(object sender, RoutedEventArgs e) => HandleAutoBlurAction();
    private void RedactionStyleButton_Click(object sender, RoutedEventArgs e) => ToggleRedactionStyle();
    private void ToggleBlurButton_Click(object sender, RoutedEventArgs e) => ToggleAllBlur();
    private void ToggleFooterButton_Click(object sender, RoutedEventArgs e) => ToggleFooter();
    private void CopyMarkdownButton_Click(object sender, RoutedEventArgs e) => CopyMarkdownToClipboard();
    private void UndoButton_Click(object sender, RoutedEventArgs e) => PerformUndo();
    private void CopyButton_Click(object sender, RoutedEventArgs e) => CompleteWithAction(OverlayAction.Copy);
    private void SaveButton_Click(object sender, RoutedEventArgs e) => CompleteWithAction(OverlayAction.Save);
    private void AddEvidenceStepButton_Click(object sender, RoutedEventArgs e)
    {
        if (!CanRecordCurrentEvidenceStep)
        {
            return;
        }

        CompleteWithAction(CanKeepAddingEvidenceSteps
            ? OverlayAction.AddEvidenceStep
            : OverlayAction.FinishEvidence);
    }
    private void FinishEvidenceButton_Click(object sender, RoutedEventArgs e)
    {
        if (CanRecordCurrentEvidenceStep)
        {
            CompleteWithAction(OverlayAction.FinishEvidence);
        }
    }
    private void CancelButton_Click(object sender, RoutedEventArgs e) => Cancel();

    private void EvidenceCaptionBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (EvidenceCaptionPlaceholder is not null && EvidenceCaptionBox is not null)
        {
            EvidenceCaptionPlaceholder.Visibility = string.IsNullOrEmpty(EvidenceCaptionBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void EvidenceCaptionBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseAllToolbarPopups();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (CanRecordCurrentEvidenceStep)
            {
                bool finish = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 || !CanKeepAddingEvidenceSteps;
                CompleteWithAction(finish ? OverlayAction.FinishEvidence : OverlayAction.AddEvidenceStep);
            }
            e.Handled = true;
        }
    }

    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string hex })
        {
            _activeColor = ColorTranslator.FromHtml(hex);
            UpdateToolbarState();
        }
    }

    private void UpdateSelection(WpfPoint currentPoint)
    {
        var uiRect = MakeRect(_startPoint, currentPoint);
        var physicalRect = MapToPhysicalRect(uiRect);
        UpdateSelectionVisuals(uiRect, physicalRect);
    }

    private void UpdateSelectionVisuals(Rect uiRect, DrawingRectangle physicalRect)
    {
        UpdateDimCutout(uiRect);

        SelectionBorder.Visibility = Visibility.Visible;
        Canvas.SetLeft(SelectionBorder, uiRect.Left);
        Canvas.SetTop(SelectionBorder, uiRect.Top);
        SelectionBorder.Width = uiRect.Width;
        SelectionBorder.Height = uiRect.Height;

        SizeBadgeText.Text = $"{physicalRect.Width} × {physicalRect.Height} px";
        SizeBadge.Visibility = Visibility.Visible;

        int selCenterX = _capturedScreen.PhysicalBounds.Left + physicalRect.Left + physicalRect.Width / 2;
        int selCenterY = _capturedScreen.PhysicalBounds.Top + physicalRect.Top + physicalRect.Height / 2;
        ApplyChromeDpiScaleForPhysicalPoint(selCenterX, selCenterY);

        var (badgeW, badgeH) = GetRenderedChromeSize(SizeBadge);
        double badgeX = Math.Clamp(uiRect.Left, 8, Math.Max(8, ActualWidth - Math.Max(80, badgeW)));
        double badgeY = uiRect.Top >= badgeH + 6 ? uiRect.Top - badgeH - 4 : uiRect.Top + 6;
        Canvas.SetLeft(SizeBadge, badgeX);
        Canvas.SetTop(SizeBadge, badgeY);
    }

    private void UpdateDimCutout(Rect selectionRect)
    {
        var fullGeometry = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight));

        if (selectionRect.IsEmpty || selectionRect.Width < 1 || selectionRect.Height < 1)
        {
            DimPath.Data = fullGeometry;
            return;
        }

        var cutout = new RectangleGeometry(selectionRect);
        DimPath.Data = new CombinedGeometry(GeometryCombineMode.Exclude, fullGeometry, cutout);
    }

    private WpfPoint ClampToSelectionLocal(WpfPoint globalPoint)
    {
        double localX = Math.Clamp(globalPoint.X - _selectionUiRect.Left, 0, _selectionUiRect.Width);
        double localY = Math.Clamp(globalPoint.Y - _selectionUiRect.Top, 0, _selectionUiRect.Height);
        return new WpfPoint(localX, localY);
    }

    private DrawingPoint MapLocalUiToPhysicalPoint(WpfPoint localPoint)
    {
        double scaleX = _selectionUiRect.Width > 0 ? _selectionPhysicalRect.Width / _selectionUiRect.Width : 1.0;
        double scaleY = _selectionUiRect.Height > 0 ? _selectionPhysicalRect.Height / _selectionUiRect.Height : 1.0;

        int x = Math.Clamp((int)Math.Round(localPoint.X * scaleX), 0, Math.Max(0, _selectionPhysicalRect.Width - 1));
        int y = Math.Clamp((int)Math.Round(localPoint.Y * scaleY), 0, Math.Max(0, _selectionPhysicalRect.Height - 1));
        return new DrawingPoint(x, y);
    }

    private double GetDpiScale()
    {
        return ActualWidth > 0 ? _capturedScreen.Image.Width / ActualWidth : 1.0;
    }

    private DrawingRectangle MapToPhysicalRect(Rect uiRect)
    {
        double scaleX = ActualWidth > 0 ? _capturedScreen.Image.Width / ActualWidth : 1.0;
        double scaleY = ActualHeight > 0 ? _capturedScreen.Image.Height / ActualHeight : 1.0;

        int x = (int)Math.Round(uiRect.Left * scaleX);
        int y = (int)Math.Round(uiRect.Top * scaleY);
        int width = (int)Math.Round(uiRect.Width * scaleX);
        int height = (int)Math.Round(uiRect.Height * scaleY);

        x = Math.Clamp(x, 0, _capturedScreen.Image.Width - 1);
        y = Math.Clamp(y, 0, _capturedScreen.Image.Height - 1);
        width = Math.Clamp(width, 0, _capturedScreen.Image.Width - x);
        height = Math.Clamp(height, 0, _capturedScreen.Image.Height - y);

        return new DrawingRectangle(x, y, width, height);
    }

    private static Rect MakeRect(WpfPoint a, WpfPoint b)
    {
        double x = Math.Min(a.X, b.X);
        double y = Math.Min(a.Y, b.Y);
        double width = Math.Abs(a.X - b.X);
        double height = Math.Abs(a.Y - b.Y);
        return new Rect(x, y, width, height);
    }

    private static DrawingRectangle MakeDrawingRect(DrawingPoint a, DrawingPoint b)
    {
        int x = Math.Min(a.X, b.X);
        int y = Math.Min(a.Y, b.Y);
        int width = Math.Abs(a.X - b.X);
        int height = Math.Abs(a.Y - b.Y);
        return new DrawingRectangle(x, y, width, height);
    }

    private static WpfColor ToWpfColor(DrawingColor c) => WpfColor.FromArgb(c.A, c.R, c.G, c.B);

    private void SetToolbarFaded(bool faded)
    {
        if (_isToolbarFaded == faded)
        {
            return;
        }

        _isToolbarFaded = faded;
        if (faded)
        {
            HideToolbarTooltip();
        }

        if (_isToolbarHiddenByCtrl)
        {
            EditorToolbar.IsHitTestVisible = false;
            EditorToolbar.Opacity = 0.0;
            return;
        }

        EditorToolbar.IsHitTestVisible = !faded;
        var animation = new DoubleAnimation(
            faded ? 0.15 : 1.0,
            TimeSpan.FromMilliseconds(faded ? 110 : 140))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        EditorToolbar.BeginAnimation(OpacityProperty, animation);
    }

    private void ResetToolbarFadeImmediate()
    {
        _isToolbarFaded = false;
        EditorToolbar.BeginAnimation(OpacityProperty, null);
        EditorToolbar.Opacity = 1.0;
        EditorToolbar.IsHitTestVisible = true;
    }

    private void Cancel()
    {
        HideToolbarTooltip();
        CloseAllToolbarPopups();
        ResetToolbarFadeImmediate();
        CancelInlineText();
        _isSelecting = false;
        _isDrawing = false;
        _isDraggingToolbar = false;
        _activeResizeHandle = null;
        if (EditorToolbar.IsMouseCaptured)
        {
            EditorToolbar.ReleaseMouseCapture();
        }
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        Action = OverlayAction.Cancel;
        CroppedResult = null;
        DialogResult = false;
        Close();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetPhysicalCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);
}
