using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using MuteSnip.Cli;
using MuteSnip.Configuration;
using MuteSnip.Export;
using MuteSnip.Privacy;
using MuteSnip.SystemIntegration;
using WpfBorder = System.Windows.Controls.Border;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfColumnDefinition = System.Windows.Controls.ColumnDefinition;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfGrid = System.Windows.Controls.Grid;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfKey = System.Windows.Input.Key;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfModifierKeys = System.Windows.Input.ModifierKeys;
using WpfStackPanel = System.Windows.Controls.StackPanel;
using WpfStyle = System.Windows.Style;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfVerticalAlignment = System.Windows.VerticalAlignment;

namespace MuteSnip.Settings;

public partial class SettingsWindow : Window
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    private const int DwmCaptionColorValue = 0x00202020;
    private const int DwmBorderColorValue = 0x003A3A3A;
    private const int DwmTextColorValue = 0x00FFFFFF;

    private static readonly System.Windows.Media.Brush ErrorStatusBrush =
        new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x99, 0xA4));

    private static readonly System.Windows.Media.Brush InfoStatusBrush =
        new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x9D, 0x9D, 0x9D));

    private readonly List<RegexRow> _regexRows = [];
    private readonly List<FieldLabelRow> _fieldLabelRows = [];
    private AppSettings _originalSettings;

    private bool _isLoading = true;
    private bool _isDirty;
    private bool _isRecordingHotkey;
    private string _captureHotkey = "Ctrl+Shift+S";
    private string? _hotkeyBeforeRecording;
    private string _annotationSizeBaseline = "M";
    private bool _annotationSizeEdited;

    public AppSettings? ResultSettings { get; private set; }
    public bool ResultStartWithWindows { get; private set; }
    public event Action<AppSettings, bool>? SettingsApplied;

    public sealed record SettingsValidationResult(bool IsValid, string? ErrorMessage);

    public SettingsWindow(AppSettings currentSettings, bool startWithWindows)
    {
        InitializeComponent();
        AppVersionText.Text = $"MuteSnip v{CliRunner.GetVersionString()}";

        _originalSettings = CloneSettings(currentSettings ?? new AppSettings());
        LoadSettingsIntoUi(_originalSettings, startWithWindows);
        _isLoading = false;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            const int size = sizeof(int);

            int useDarkMode = 1;
            if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDarkMode, size) != 0)
            {
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeLegacy, ref useDarkMode, size);
            }

            int cornerPreference = 2;
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPreference, size);

            int captionColor = DwmCaptionColorValue;
            DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref captionColor, size);

            int borderColor = DwmBorderColorValue;
            DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderColor, size);

            int textColor = DwmTextColorValue;
            DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref textColor, size);
        }
        catch
        {
            // DWM attributes are best-effort on older Windows builds.
        }
    }

    internal static SettingsValidationResult ValidateDraft(AppSettings draft)
    {
        if (draft is null)
        {
            return new SettingsValidationResult(false, "Settings are missing.");
        }

        if (string.IsNullOrWhiteSpace(draft.OutputDirectory))
        {
            return new SettingsValidationResult(false, "Save folder cannot be empty.");
        }

        if (string.IsNullOrWhiteSpace(draft.FileNameMask))
        {
            return new SettingsValidationResult(false, "Filename mask cannot be empty.");
        }

        if (!GlobalHotkeyManager.TryParseHotkey(draft.CaptureHotkey, out _, out _, out _))
        {
            return new SettingsValidationResult(false, "Capture shortcut is not valid.");
        }

        var customRules = draft.CustomPiiRules;
        if (customRules?.RegexPatterns is not null)
        {
            foreach (var rule in customRules.RegexPatterns)
            {
                if (rule is null || string.IsNullOrWhiteSpace(rule.Name))
                {
                    return new SettingsValidationResult(false, "Every regex rule needs a name.");
                }

                if (string.IsNullOrWhiteSpace(rule.Pattern))
                {
                    return new SettingsValidationResult(false, "Every regex rule needs a pattern.");
                }
            }
        }

        if (customRules?.FieldLabels is not null)
        {
            foreach (var fieldLabel in customRules.FieldLabels)
            {
                if (fieldLabel is null || string.IsNullOrWhiteSpace(fieldLabel.Label))
                {
                    return new SettingsValidationResult(false, "Every field label needs a label.");
                }
            }
        }

        var compiled = CompiledCustomPiiRules.Compile(customRules);
        var fatalWarnings = compiled.Warnings
            .Where(warning => !IsInformationalNonBacktrackingFallback(warning))
            .ToList();
        if (fatalWarnings.Count > 0)
        {
            return new SettingsValidationResult(
                false,
                string.Join(" ", fatalWarnings));
        }

        return new SettingsValidationResult(true, null);
    }

    // A valid pattern that uses lookarounds/backreferences cannot run on the NonBacktracking
    // engine and falls back to the standard engine with a strict match timeout. That is an
    // informational warning, not a validation error; only Skipped/fatal rule warnings block save.
    private static bool IsInformationalNonBacktrackingFallback(string warning) =>
        warning.Contains("unsupported by NonBacktracking", StringComparison.OrdinalIgnoreCase);

    private void LoadSettingsIntoUi(AppSettings settings, bool startWithWindows)
    {
        _isLoading = true;

        OutputDirectoryTextBox.Text = settings.OutputDirectory ?? string.Empty;
        FileNameMaskTextBox.Text = settings.FileNameMask ?? string.Empty;

        bool isJpeg = ScreenshotExporter.ParseFormat(settings.ExportFormat) == ExportImageFormat.Jpeg;
        ImageFormatComboBox.SelectedIndex = isJpeg ? 1 : 0;

        int jpegQuality = Math.Clamp(settings.JpegQuality, 50, 100);
        JpegQualitySlider.Value = jpegQuality;
        JpegQualityValueText.Text = $"{jpegQuality}%";
        ExportUpscale2xToggle.IsChecked = settings.ExportUpscale2x;

        _captureHotkey = string.IsNullOrWhiteSpace(settings.CaptureHotkey)
            ? "Ctrl+Shift+S"
            : settings.CaptureHotkey;
        if (GlobalHotkeyManager.TryParseHotkey(_captureHotkey, out _, out _, out string normalizedHotkey))
        {
            _captureHotkey = normalizedHotkey;
        }

        CaptureHotkeyButton.Content = _captureHotkey;
        EnablePrintScreenToggle.IsChecked = settings.EnablePrintScreen;
        IncludeCursorToggle.IsChecked = settings.IncludeCursor;
        StartWithWindowsToggle.IsChecked = startWithWindows;

        AutoBlurToggle.IsChecked = settings.AutoBlurOnSelect;
        RedactionStyleComboBox.SelectedIndex = settings.UseSolidRedaction ? 1 : 0;
        IncludeContextFooterToggle.IsChecked = settings.IncludeContextFooter;
        SanitizeUrlToggle.IsChecked = settings.SanitizeContextUrl;
        SanitizeUrlToggle.IsEnabled = true;
        _annotationSizeBaseline = string.IsNullOrWhiteSpace(settings.AnnotationSize) ? "M" : settings.AnnotationSize;
        _annotationSizeEdited = false;
        AnnotationSizeComboBox.SelectedIndex = _annotationSizeBaseline switch
        {
            "S" => 0,
            "L" => 2,
            _ => 1
        };

        bool allowUnredacted = settings.Mcp?.AllowUnredacted ?? false;
        McpAllowUnredactedToggle.IsChecked = allowUnredacted;
        McpDefaultAutoBlurToggle.IsChecked = settings.Mcp?.DefaultAutoBlur ?? true;
        McpRedactionStyleComboBox.SelectedIndex =
            string.Equals(settings.Mcp?.DefaultRedactionStyle, "mosaic", StringComparison.OrdinalIgnoreCase)
                ? 1
                : 0;
        UpdateMcpState();

        RegexRulesPanel.Children.Clear();
        _regexRows.Clear();
        if (settings.CustomPiiRules?.RegexPatterns is not null)
        {
            foreach (var rule in settings.CustomPiiRules.RegexPatterns)
            {
                AddRegexRow(rule);
            }
        }

        FieldLabelsPanel.Children.Clear();
        _fieldLabelRows.Clear();
        if (settings.CustomPiiRules?.FieldLabels is not null)
        {
            foreach (var fieldLabel in settings.CustomPiiRules.FieldLabels)
            {
                AddFieldLabelRow(fieldLabel);
            }
        }

        AllowlistTextBox.Text = string.Join(
            Environment.NewLine,
            settings.CustomPiiRules?.AllowlistPatterns ?? []);
        IgnoreLabelsTextBox.Text = string.Join(
            Environment.NewLine,
            settings.CustomPiiRules?.IgnoreLabels ?? []);

        UpdateJpegQualityState();
        UpdateFileNamePreview();
        ShowPage("General");
        ShowCustomPiiTab("Regex");
        ClearFooterError();
    }

    private void NavRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }

        if (sender is System.Windows.Controls.RadioButton { Tag: string tag })
        {
            ShowPage(tag);
        }
    }

    private void ShowPage(string tag)
    {
        GeneralPage.Visibility = tag == "General" ? Visibility.Visible : Visibility.Collapsed;
        PrivacyQaPage.Visibility = tag == "PrivacyQa" ? Visibility.Visible : Visibility.Collapsed;
        McpPage.Visibility = tag == "Mcp" ? Visibility.Visible : Visibility.Collapsed;
        CustomPiiPage.Visibility = tag == "CustomPii" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CustomPiiSubTab_Checked(object sender, RoutedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }

        if (sender is System.Windows.Controls.RadioButton { Tag: string tag })
        {
            ShowCustomPiiTab(tag);
        }
    }

    private void ShowCustomPiiTab(string tag)
    {
        RegexTabPanel.Visibility = tag == "Regex" ? Visibility.Visible : Visibility.Collapsed;
        FieldLabelsTabPanel.Visibility = tag == "FieldLabels" ? Visibility.Visible : Visibility.Collapsed;
        AllowlistTabPanel.Visibility = tag == "Allowlist" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BrowseOutputDirectory_Click(object sender, RoutedEventArgs e)
    {
        string current = OutputDirectoryTextBox.Text?.Trim() ?? string.Empty;
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose save folder",
            Multiselect = false,
            InitialDirectory = Directory.Exists(current)
                ? current
                : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            OutputDirectoryTextBox.Text = dialog.FolderName;
            MarkDirty();
        }
    }

    private void FileNameMaskTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_isLoading || FileNamePreviewText is null)
        {
            return;
        }

        MarkDirty();
        UpdateFileNamePreview();
    }

    private void UpdateFileNamePreview()
    {
        var format = ImageFormatComboBox.SelectedIndex == 1
            ? ExportImageFormat.Jpeg
            : ExportImageFormat.Png;
        string mask = FileNameMaskTextBox.Text;
        if (string.IsNullOrWhiteSpace(mask))
        {
            mask = ScreenshotExporter.DefaultMask;
        }

        string preview = ScreenshotExporter.FormatFileName(DateTime.Now, mask, format);
        FileNamePreviewText.Text = $"Preview: {preview}";
    }

    private void ImageFormatComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }

        MarkDirty();
        UpdateJpegQualityState();
        UpdateFileNamePreview();
    }

    private void UpdateJpegQualityState()
    {
        bool isJpeg = ImageFormatComboBox.SelectedIndex == 1;
        JpegQualityRow.IsEnabled = isJpeg;
        JpegQualityRow.Opacity = isJpeg ? 1.0 : 0.45;
        JpegQualitySlider.IsEnabled = isJpeg;
    }

    private void JpegQualitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (JpegQualityValueText is null)
        {
            return;
        }

        int value = (int)Math.Round(JpegQualitySlider.Value);
        JpegQualityValueText.Text = $"{value}%";

        if (_isLoading)
        {
            return;
        }

        MarkDirty();
    }

    private void CaptureHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isRecordingHotkey)
        {
            CancelHotkeyRecording();
            return;
        }

        _hotkeyBeforeRecording = _captureHotkey;
        _isRecordingHotkey = true;
        CaptureHotkeyButton.Content = "Press shortcut… (Esc to cancel)";
        CaptureHotkeyButton.Focus();
    }

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (!_isRecordingHotkey)
        {
            return;
        }

        e.Handled = true;

        WpfKey key = e.Key == WpfKey.System ? e.SystemKey : e.Key;
        if (key == WpfKey.Escape)
        {
            CancelHotkeyRecording();
            return;
        }

        if (!TryBuildHotkeySpec(key, System.Windows.Input.Keyboard.Modifiers, out string spec))
        {
            return;
        }

        if (!GlobalHotkeyManager.TryParseHotkey(spec, out _, out _, out string normalized))
        {
            return;
        }

        _captureHotkey = normalized;
        _isRecordingHotkey = false;
        _hotkeyBeforeRecording = null;
        CaptureHotkeyButton.Content = _captureHotkey;
        MarkDirty();
    }

    private void CancelHotkeyRecording()
    {
        if (!_isRecordingHotkey)
        {
            return;
        }

        _isRecordingHotkey = false;
        if (_hotkeyBeforeRecording is not null)
        {
            _captureHotkey = _hotkeyBeforeRecording;
        }

        _hotkeyBeforeRecording = null;
        CaptureHotkeyButton.Content = _captureHotkey;
    }

    private static bool TryBuildHotkeySpec(WpfKey key, WpfModifierKeys modifiers, out string spec)
    {
        spec = string.Empty;

        if (key is WpfKey.LeftCtrl or WpfKey.RightCtrl
            or WpfKey.LeftAlt or WpfKey.RightAlt
            or WpfKey.LeftShift or WpfKey.RightShift
            or WpfKey.LWin or WpfKey.RWin
            or WpfKey.System or WpfKey.None)
        {
            return false;
        }

        string? keyToken = null;
        int keyValue = (int)key;
        if (keyValue >= (int)WpfKey.A && keyValue <= (int)WpfKey.Z)
        {
            keyToken = key.ToString();
        }
        else if (keyValue >= (int)WpfKey.D0 && keyValue <= (int)WpfKey.D9)
        {
            keyToken = (keyValue - (int)WpfKey.D0).ToString();
        }
        else if (keyValue >= (int)WpfKey.F1 && keyValue <= (int)WpfKey.F12)
        {
            keyToken = key.ToString();
        }
        else
        {
            keyToken = key switch
            {
                WpfKey.PrintScreen => "PrintScreen",
                WpfKey.Insert => "Insert",
                WpfKey.Delete => "Delete",
                WpfKey.Home => "Home",
                WpfKey.End => "End",
                WpfKey.Space => "Space",
                _ => null
            };
        }

        if (keyToken is null)
        {
            return false;
        }

        var parts = new List<string>(5);
        if ((modifiers & WpfModifierKeys.Control) != 0)
        {
            parts.Add("Ctrl");
        }

        if ((modifiers & WpfModifierKeys.Alt) != 0)
        {
            parts.Add("Alt");
        }

        if ((modifiers & WpfModifierKeys.Shift) != 0)
        {
            parts.Add("Shift");
        }

        if ((modifiers & WpfModifierKeys.Windows) != 0)
        {
            parts.Add("Win");
        }

        parts.Add(keyToken);
        spec = string.Join("+", parts);
        return true;
    }

    private void McpAllowUnredactedToggle_Click(object sender, RoutedEventArgs e)
    {
        UpdateMcpState();
        MarkDirty();
    }

    private void UpdateMcpState()
    {
        bool allowUnredacted = McpAllowUnredactedToggle.IsChecked == true;
        McpUnredactedInfoBar.Visibility = allowUnredacted
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (!allowUnredacted)
        {
            McpDefaultAutoBlurToggle.IsChecked = true;
            McpDefaultAutoBlurToggle.IsEnabled = false;
            McpDefaultAutoBlurSubtitle.Text = "Locked on while Allow unredacted capture is off.";
        }
        else
        {
            McpDefaultAutoBlurToggle.IsEnabled = true;
            McpDefaultAutoBlurSubtitle.Text = "Apply auto-blur to MCP captures by default.";
        }
    }

    private void AddRegexRule_Click(object sender, RoutedEventArgs e)
    {
        AddRegexRow(null);
        MarkDirty();
    }

    private void AddFieldLabel_Click(object sender, RoutedEventArgs e)
    {
        AddFieldLabelRow(null);
        MarkDirty();
    }

    private void AddRegexRow(CustomPiiRegexRule? source)
    {
        string category = source is null
            ? "Custom PII"
            : source.Category ?? "Custom PII";
        string? groupName = source?.GroupName;

        var nameBox = new WpfTextBox
        {
            Style = GetStyle("DarkTextBoxStyle"),
            Text = source?.Name ?? string.Empty,
            Margin = new Thickness(0, 0, 8, 0)
        };

        var patternBox = new WpfTextBox
        {
            Style = GetStyle("DarkTextBoxStyle"),
            FontFamily = new WpfFontFamily("Consolas"),
            Text = source?.Pattern ?? string.Empty,
            Margin = new Thickness(0, 0, 8, 0)
        };

        var ignoreCaseBox = new WpfCheckBox
        {
            Style = GetStyle("DarkCheckBoxStyle"),
            Content = "IgnoreCase",
            IsChecked = source?.IgnoreCase ?? true,
            VerticalAlignment = WpfVerticalAlignment.Center
        };

        var removeButton = new WpfButton
        {
            Style = GetStyle("SecondaryButtonStyle"),
            Content = "×",
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            FontSize = 15,
            ToolTip = "Remove rule"
        };

        var rowGrid = new WpfGrid
        {
            Margin = new Thickness(0, 0, 0, 6)
        };
        rowGrid.ColumnDefinitions.Add(new WpfColumnDefinition { Width = new GridLength(130) });
        rowGrid.ColumnDefinitions.Add(new WpfColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new WpfColumnDefinition { Width = new GridLength(94) });
        rowGrid.ColumnDefinitions.Add(new WpfColumnDefinition { Width = new GridLength(30) });

        WpfGrid.SetColumn(nameBox, 0);
        WpfGrid.SetColumn(patternBox, 1);
        WpfGrid.SetColumn(ignoreCaseBox, 2);
        WpfGrid.SetColumn(removeButton, 3);
        ignoreCaseBox.Margin = new Thickness(0, 0, 4, 0);

        rowGrid.Children.Add(nameBox);
        rowGrid.Children.Add(patternBox);
        rowGrid.Children.Add(ignoreCaseBox);
        rowGrid.Children.Add(removeButton);

        nameBox.TextChanged += (_, _) => MarkDirty();
        patternBox.TextChanged += (_, _) => MarkDirty();
        ignoreCaseBox.Checked += (_, _) => MarkDirty();
        ignoreCaseBox.Unchecked += (_, _) => MarkDirty();

        var row = new RegexRow(category, groupName, rowGrid, nameBox, patternBox, ignoreCaseBox);
        removeButton.Click += (_, _) =>
        {
            RegexRulesPanel.Children.Remove(row.Container);
            _regexRows.Remove(row);
            MarkDirty();
        };

        _regexRows.Add(row);
        RegexRulesPanel.Children.Add(rowGrid);
    }

    private void AddFieldLabelRow(CustomPiiFieldLabelRule? source)
    {
        string category = source is null
            ? "Custom PII"
            : source.Category ?? "Custom PII";

        var labelBox = new WpfTextBox
        {
            Style = GetStyle("DarkTextBoxStyle"),
            Text = source?.Label ?? string.Empty,
            Margin = new Thickness(0, 0, 8, 0)
        };

        var isTableColumnBox = new WpfCheckBox
        {
            Style = GetStyle("DarkCheckBoxStyle"),
            Content = "IsTableColumn",
            IsChecked = source?.IsTableColumn ?? false,
            VerticalAlignment = WpfVerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0)
        };

        var removeButton = new WpfButton
        {
            Style = GetStyle("SecondaryButtonStyle"),
            Content = "×",
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            FontSize = 15,
            ToolTip = "Remove label"
        };

        var rowGrid = new WpfGrid
        {
            Margin = new Thickness(0, 0, 0, 6)
        };
        rowGrid.ColumnDefinitions.Add(new WpfColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new WpfColumnDefinition { Width = new GridLength(124) });
        rowGrid.ColumnDefinitions.Add(new WpfColumnDefinition { Width = new GridLength(30) });

        WpfGrid.SetColumn(labelBox, 0);
        WpfGrid.SetColumn(isTableColumnBox, 1);
        WpfGrid.SetColumn(removeButton, 2);

        rowGrid.Children.Add(labelBox);
        rowGrid.Children.Add(isTableColumnBox);
        rowGrid.Children.Add(removeButton);

        labelBox.TextChanged += (_, _) => MarkDirty();
        isTableColumnBox.Checked += (_, _) => MarkDirty();
        isTableColumnBox.Unchecked += (_, _) => MarkDirty();

        var row = new FieldLabelRow(category, rowGrid, labelBox, isTableColumnBox);
        removeButton.Click += (_, _) =>
        {
            FieldLabelsPanel.Children.Remove(row.Container);
            _fieldLabelRows.Remove(row);
            MarkDirty();
        };

        _fieldLabelRows.Add(row);
        FieldLabelsPanel.Children.Add(rowGrid);
    }

    private WpfStyle GetStyle(string key) => (WpfStyle)FindResource(key);

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isDirty)
        {
            if (_isRecordingHotkey)
            {
                CancelHotkeyRecording();
            }

            ResultSettings = null;
            Close();
            return;
        }

        if (!TryValidateAndBuild(out var draft, out bool startWithWindows))
        {
            return;
        }

        ClearFooterError();
        ResultSettings = draft;
        ResultStartWithWindows = startWithWindows;

        try
        {
            DialogResult = true;
        }
        catch (InvalidOperationException)
        {
            Close();
        }
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryValidateAndBuild(out var draft, out bool startWithWindows))
        {
            return;
        }

        SettingsApplied?.Invoke(draft, startWithWindows);
        _originalSettings = CloneSettings(draft);
        _annotationSizeBaseline = draft.AnnotationSize;
        _annotationSizeEdited = false;
        _isDirty = false;
        ApplyButton.IsEnabled = false;
        ShowFooterStatus("Saved", isError: false);
    }

    private bool TryValidateAndBuild(out AppSettings draft, out bool startWithWindows)
    {
        if (_isRecordingHotkey)
        {
            CancelHotkeyRecording();
        }

        draft = BuildDraft();
        var validation = ValidateDraft(draft);
        if (!validation.IsValid)
        {
            startWithWindows = false;
            ShowFooterStatus(validation.ErrorMessage ?? "Invalid settings.", isError: true);
            return false;
        }

        startWithWindows = StartWithWindowsToggle.IsChecked == true;
        return true;
    }

    private void MarkDirty()
    {
        if (_isLoading)
        {
            return;
        }

        _isDirty = true;
        ApplyButton.IsEnabled = true;
        ClearFooterError();
    }

    private void SettingChanged(object sender, RoutedEventArgs e)
    {
        MarkDirty();
    }

    private void SettingSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        MarkDirty();
    }

    private void SettingTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        MarkDirty();
    }

    private void AnnotationSizeComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }

        _annotationSizeEdited = true;
        MarkDirty();
    }

    private void ShowFooterStatus(string message, bool isError)
    {
        FooterErrorText.Foreground = isError ? ErrorStatusBrush : InfoStatusBrush;
        FooterErrorText.Text = message;
        FooterErrorText.Visibility = Visibility.Visible;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isRecordingHotkey)
        {
            CancelHotkeyRecording();
        }

        Close();
    }

    private void ClearFooterError()
    {
        FooterErrorText.Text = string.Empty;
        FooterErrorText.Visibility = Visibility.Collapsed;
    }

    private AppSettings BuildDraft()
    {
        var draft = CloneSettings(_originalSettings);
        draft.OutputDirectory = OutputDirectoryTextBox.Text?.Trim() ?? string.Empty;
        draft.FileNameMask = FileNameMaskTextBox.Text?.Trim() ?? string.Empty;
        draft.ExportFormat = ImageFormatComboBox.SelectedIndex == 1 ? "jpeg" : "png";
        draft.JpegQuality = Math.Clamp((int)Math.Round(JpegQualitySlider.Value), 50, 100);
        draft.ExportUpscale2x = ExportUpscale2xToggle.IsChecked == true;
        draft.AutoBlurOnSelect = AutoBlurToggle.IsChecked == true;
        draft.UseSolidRedaction = RedactionStyleComboBox.SelectedIndex == 1;
        draft.IncludeContextFooter = IncludeContextFooterToggle.IsChecked == true;
        draft.SanitizeContextUrl = SanitizeUrlToggle.IsChecked == true;
        draft.AnnotationSize = ResolveAnnotationSize();
        draft.EnablePrintScreen = EnablePrintScreenToggle.IsChecked == true;
        draft.IncludeCursor = IncludeCursorToggle.IsChecked == true;
        draft.CaptureHotkey = _captureHotkey;

        bool allowUnredacted = McpAllowUnredactedToggle.IsChecked == true;
        draft.Mcp = new McpSettings
        {
            AllowUnredacted = allowUnredacted,
            DefaultAutoBlur = allowUnredacted
                ? McpDefaultAutoBlurToggle.IsChecked == true
                : true,
            DefaultRedactionStyle = McpRedactionStyleComboBox.SelectedIndex == 1 ? "mosaic" : "solid"
        };

        draft.CustomPiiRules = new CustomPiiRulesConfig
        {
            RegexPatterns = _regexRows.Select(row => new CustomPiiRegexRule
            {
                Name = row.NameBox.Text.Trim(),
                Pattern = row.PatternBox.Text,
                Category = row.Category,
                IgnoreCase = row.IgnoreCaseBox.IsChecked == true,
                GroupName = row.GroupName
            }).ToList(),
            FieldLabels = _fieldLabelRows.Select(row => new CustomPiiFieldLabelRule
            {
                Label = row.LabelBox.Text.Trim(),
                Category = row.Category,
                IsTableColumn = row.IsTableColumnBox.IsChecked == true
            }).ToList(),
            AllowlistPatterns = SplitLines(AllowlistTextBox.Text),
            IgnoreLabels = SplitLines(IgnoreLabelsTextBox.Text)
        };

        return draft;
    }

    private string ResolveAnnotationSize()
    {
        if (!_annotationSizeEdited && AppSettings.IsValidAnnotationSize(_annotationSizeBaseline))
        {
            return _annotationSizeBaseline;
        }

        return AnnotationSizeComboBox.SelectedIndex switch
        {
            0 => "S",
            2 => "L",
            _ => "M"
        };
    }

    private static List<string> SplitLines(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        return text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToList();
    }

    internal static AppSettings CloneSettings(AppSettings source)
    {
        var clone = new AppSettings
        {
            OutputDirectory = source.OutputDirectory,
            FileNameMask = source.FileNameMask,
            ExportFormat = source.ExportFormat,
            JpegQuality = source.JpegQuality,
            ExportUpscale2x = source.ExportUpscale2x,
            AutoBlurOnSelect = source.AutoBlurOnSelect,
            IncludeContextFooter = source.IncludeContextFooter,
            SanitizeContextUrl = source.SanitizeContextUrl,
            UseSolidRedaction = source.UseSolidRedaction,
            AnnotationSize = source.AnnotationSize,
            EnablePrintScreen = source.EnablePrintScreen,
            IncludeCursor = source.IncludeCursor,
            CaptureHotkey = source.CaptureHotkey,
            Mcp = new McpSettings
            {
                DefaultAutoBlur = source.Mcp?.DefaultAutoBlur ?? true,
                AllowUnredacted = source.Mcp?.AllowUnredacted ?? false,
                DefaultRedactionStyle = source.Mcp?.DefaultRedactionStyle ?? "solid"
            },
            CustomPiiRules = new CustomPiiRulesConfig
            {
                RegexPatterns = source.CustomPiiRules?.RegexPatterns?
                    .Where(rule => rule is not null)
                    .Select(rule => new CustomPiiRegexRule
                    {
                        Name = rule.Name,
                        Pattern = rule.Pattern,
                        Category = rule.Category,
                        IgnoreCase = rule.IgnoreCase,
                        GroupName = rule.GroupName
                    })
                    .ToList() ?? [],
                FieldLabels = source.CustomPiiRules?.FieldLabels?
                    .Where(fieldLabel => fieldLabel is not null)
                    .Select(fieldLabel => new CustomPiiFieldLabelRule
                    {
                        Label = fieldLabel.Label,
                        Category = fieldLabel.Category,
                        IsTableColumn = fieldLabel.IsTableColumn
                    })
                    .ToList() ?? [],
                AllowlistPatterns = source.CustomPiiRules?.AllowlistPatterns?.ToList() ?? [],
                IgnoreLabels = source.CustomPiiRules?.IgnoreLabels?.ToList() ?? []
            }
        };

        return clone;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int attributeValue, int attributeSize);

    private sealed class RegexRow
    {
        public RegexRow(
            string category,
            string? groupName,
            FrameworkElement container,
            WpfTextBox nameBox,
            WpfTextBox patternBox,
            WpfCheckBox ignoreCaseBox)
        {
            Category = category;
            GroupName = groupName;
            Container = container;
            NameBox = nameBox;
            PatternBox = patternBox;
            IgnoreCaseBox = ignoreCaseBox;
        }

        public string Category { get; }
        public string? GroupName { get; }
        public FrameworkElement Container { get; }
        public WpfTextBox NameBox { get; }
        public WpfTextBox PatternBox { get; }
        public WpfCheckBox IgnoreCaseBox { get; }
    }

    private sealed class FieldLabelRow
    {
        public FieldLabelRow(
            string category,
            FrameworkElement container,
            WpfTextBox labelBox,
            WpfCheckBox isTableColumnBox)
        {
            Category = category;
            Container = container;
            LabelBox = labelBox;
            IsTableColumnBox = isTableColumnBox;
        }

        public string Category { get; }
        public FrameworkElement Container { get; }
        public WpfTextBox LabelBox { get; }
        public WpfCheckBox IsTableColumnBox { get; }
    }
}
