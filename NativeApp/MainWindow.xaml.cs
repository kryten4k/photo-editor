using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Ellipse = System.Windows.Shapes.Ellipse;
using Line = System.Windows.Shapes.Line;
using Polyline = System.Windows.Shapes.Polyline;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace LocalPhotoEditor.Desktop;

public partial class MainWindow : Window
{
    private sealed class BrushMask(string id, string name, int width, int height)
    {
        public string Id { get; set; } = id;
        public string Name { get; set; } = name;
        public int Width { get; } = width;
        public int Height { get; } = height;
        public byte[] Alpha { get; set; } = new byte[width * height];
        public Dictionary<string, double> Adjustments { get; set; } = Defaults();
        private static Dictionary<string, double> Defaults() => MaskAdjustmentKeys.ToDictionary(k => k, _ => 0d);
    }

    private sealed class DustSpot(double x, double y, double radius, double score, double cloneX, double cloneY, DustConfidenceTier confidenceTier) : INotifyPropertyChanged
    {
        private bool _selected;
        public double X { get; } = x;
        public double Y { get; } = y;
        public double Radius { get; } = radius;
        public double Score { get; } = score;
        public double CloneX { get; } = cloneX;
        public double CloneY { get; } = cloneY;
        public DustConfidenceTier ConfidenceTier { get; } = confidenceTier;
        public string Label => $"Spot · {ConfidenceTier} · score {Score:0}";
        public bool Selected { get => _selected; set { _selected = value; PropertyChanged?.Invoke(this, new(nameof(Selected))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class PersonCandidate(int index, int width, int height, byte[] mask, double score) : INotifyPropertyChanged
    {
        private bool _selected = true;
        public int Index { get; } = index;
        public int Width { get; } = width;
        public int Height { get; } = height;
        public byte[] Mask { get; } = mask;
        public double Score { get; } = score;
        public string Label => $"Person {Index} · {Score:P0}";
        public bool Selected { get => _selected; set { _selected = value; PropertyChanged?.Invoke(this, new(nameof(Selected))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed record InpaintPatch(double X, double Y, double Width, double Height, int PixelWidth, int PixelHeight, byte[] Pixels, byte[] Alpha);
    private sealed record InpaintRecipe(double X, double Y, double Width, double Height, int PixelWidth, int PixelHeight, string PixelsPng, string AlphaPng);

    private sealed record Repair(double X, double Y, double Radius, double CloneX, double CloneY);
    private sealed record RecentFileEntry(string Name, string FullPath);
    private readonly record struct MixerAdjustment(double Hue, double Saturation, double Luminance)
    {
        public bool IsIdentity => Hue == 0 && Saturation == 0 && Luminance == 0;
    }

    private readonly record struct TuneSettings(double Exposure, double Contrast, double Highlights, double Shadows,
        double Whites, double Blacks, double Temperature, double Tint, double Saturation, double ExposureScale,
        double ContrastFactor, double SaturationFactor, double RedShift, double GreenShift, double BlueShift,
        double Vibrance, double ShadowTint, double RedPrimaryHue, double RedPrimarySaturation,
        double GreenPrimaryHue, double GreenPrimarySaturation, double BluePrimaryHue, double BluePrimarySaturation,
        double Texture, double Clarity, double Dehaze, double Vignette, double Grain, double Glow,
        double Sharpening, double LuminanceNoiseReduction, double ColorNoiseReduction, double DehazeFactor,
        MixerAdjustment[] ColorMixer, bool HasHslChanges)
    {
        public bool IsIdentity => Exposure == 0 && Contrast == 0 && Highlights == 0 && Shadows == 0 && Whites == 0 &&
            Blacks == 0 && Temperature == 0 && Tint == 0 && Saturation == 0 && Vibrance == 0 && ShadowTint == 0 &&
            RedPrimaryHue == 0 && RedPrimarySaturation == 0 && GreenPrimaryHue == 0 && GreenPrimarySaturation == 0 &&
            BluePrimaryHue == 0 && BluePrimarySaturation == 0 && Texture == 0 && Clarity == 0 && Dehaze == 0 &&
            Vignette == 0 && Grain == 0 && Glow == 0 && Sharpening == 0 && LuminanceNoiseReduction == 0 &&
            ColorNoiseReduction == 0 && ColorMixer.All(adjustment => adjustment.IsIdentity);

        public bool HasDetailAdjustments => Texture != 0 || Clarity != 0 || Sharpening != 0 ||
            LuminanceNoiseReduction != 0 || ColorNoiseReduction != 0;

        public static TuneSettings From(Dictionary<string, double> values)
        {
            double Get(string key) => values.GetValueOrDefault(key);
            var exposure = Get("exposure");
            var contrast = Get("contrast");
            var temperature = Get("temperature");
            var tint = Get("tint");
            var saturation = Get("saturation");
            var vibrance = Get("vibrance");
            var shadowTint = Get("calibration:shadows");
            var redHue = Get("calibration:red:hue");
            var redSaturation = Get("calibration:red:saturation");
            var greenHue = Get("calibration:green:hue");
            var greenSaturation = Get("calibration:green:saturation");
            var blueHue = Get("calibration:blue:hue");
            var blueSaturation = Get("calibration:blue:saturation");
            var colorMixer = ColorMixerChannels.Select(channel => new MixerAdjustment(
                Get($"mixer:{channel}:hue"), Get($"mixer:{channel}:saturation"), Get($"mixer:{channel}:luminance"))).ToArray();
            var hasHslChanges = vibrance != 0 || redHue != 0 || redSaturation != 0 || greenHue != 0 ||
                greenSaturation != 0 || blueHue != 0 || blueSaturation != 0 ||
                colorMixer.Any(adjustment => !adjustment.IsIdentity);
            var dehaze = Get("dehaze");
            return new TuneSettings(
                exposure, contrast, Get("highlights"), Get("shadows"), Get("whites"), Get("blacks"),
                temperature, tint, saturation,
                Math.Pow(2, exposure), 259 * (contrast + 255) / (255 * (259 - contrast)), 1 + saturation / 100,
                temperature * .55 + tint * .12, -tint * .35, -temperature * .55 + tint * .12,
                vibrance, shadowTint, redHue, redSaturation, greenHue, greenSaturation, blueHue, blueSaturation,
                Get("texture"), Get("clarity"), dehaze, Get("vignette"), Get("grain"), Get("glow"),
                Get("sharpening"), Get("noise:luminance"), Get("noise:color"),
                1 + dehaze / 100 * .7, colorMixer, hasHslChanges);
        }
    }
    private sealed record MaskRecipe(string Id, string Name, string Alpha, Dictionary<string, double> Adjustments);
    private sealed record Recipe(string Format, int Width, int Height, double Rotation, Rect? Crop,
        Dictionary<string, double> Adjustments, List<MaskRecipe> Masks, List<Repair> Repairs, List<InpaintRecipe>? Inpaint = null);
    private sealed record EditorSnapshot(double Rotation, Rect? Crop, Dictionary<string, double> Adjustments,
        List<(string Id, string Name, byte[] Alpha, Dictionary<string, double> Adjustments)> Masks, List<Repair> Repairs, List<InpaintPatch> Inpaint);

    private static readonly string[] MaskAdjustmentKeys = ["exposure", "contrast", "highlights", "shadows", "whites", "blacks", "temperature", "tint", "saturation"];
    private static readonly string[] ColorMixerChannels = ["red", "orange", "yellow", "green", "aqua", "blue", "purple", "magenta"];
    private static readonly double[] ColorMixerHueCenters = [0, 30, 60, 120, 180, 240, 270, 300];
    private static readonly double[] ColorMixerHueRadii = [36, 36, 45, 55, 55, 55, 45, 45];
    private static readonly string[] AdjustmentKeys = MaskAdjustmentKeys
        .Concat(ColorMixerChannels.SelectMany(channel => new[] { $"mixer:{channel}:hue", $"mixer:{channel}:saturation", $"mixer:{channel}:luminance" }))
        .Concat(new[]
        {
            "vibrance", "calibration:shadows",
            "calibration:red:hue", "calibration:red:saturation",
            "calibration:green:hue", "calibration:green:saturation",
            "calibration:blue:hue", "calibration:blue:saturation",
            "texture", "clarity", "dehaze", "vignette", "grain", "glow",
            "sharpening", "noise:luminance", "noise:color"
        }).ToArray();
    private readonly string _recentStore = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalPhotoEditor", "recent-files.json");
    private readonly List<string> _recentPaths = [];
    private readonly ObservableCollection<DustSpot> _dustSpots = [];
    private readonly ObservableCollection<PersonCandidate> _people = [];
    private readonly List<Repair> _repairs = [];
    private readonly List<InpaintPatch> _inpaintPatches = [];
    private readonly List<Line> _rotationGridLines = [];
    private readonly List<EditorSnapshot> _history = [];
    private readonly HashSet<Slider> _historySliders = [];
    private Dictionary<string, double> _adjustments = AdjustmentKeys.ToDictionary(k => k, _ => 0d);
    private readonly List<BrushMask> _masks = [];
    private BitmapSource? _source;
    private BitmapSource? _previewBase;
    private BitmapSource? _displayBitmap;
    private byte[]? _previewPixels;
    private byte[]? _skySelectionMask;
    private int _rotatedWidth;
    private int _rotatedHeight;
    private BrushMask? _activeMask;
    private string _selectedColorMixerChannel = "red";
    private string? _sourcePath;
    private Rect? _crop;
    private double _rotation;
    private double _sourceToPreview = 1;
    private bool _ready;
    private bool _isPainting;
    private bool _isPaintingSky;
    private bool _skyPaintOn;
    private bool _skyEraseOn;
    private bool _manualDustOn;
    private bool _isCropping;
    private bool _rotateToolOn;
    private bool _isRotating;
    private bool _isUpdatingColorMixer;
    private Point _lastPaintPoint;
    private Point _rotateStartPoint;
    private double _rotateStartDegrees;
    private Point _rotationGestureCenter;
    private double _rotateStartPointerAngle;
    private bool _rotateUsesAngularGesture;
    private Point _cropStart;
    private Rectangle? _cropOutline;
    private Polyline? _skyStrokePreview;
    private Ellipse? _brushCursorOutline;
    private Ellipse? _brushCursor;
    private Point _lastCursorPoint;
    private bool _hasCursorPoint;
    private bool _isOverPhoto;
    private int _historyIndex = -1;
    private readonly System.Windows.Threading.DispatcherTimer _previewRenderTimer;
    private CancellationTokenSource? _previewRenderCancellation;
    private int _previewRenderGeneration;

    public MainWindow()
    {
        InitializeComponent();
        _brushCursorOutline = new Ellipse
        {
            Stroke = Brushes.Black,
            StrokeThickness = 3,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        _brushCursor = new Ellipse
        {
            Stroke = Brushes.White,
            StrokeThickness = 1.25,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        InteractionCanvas.Children.Add(_brushCursorOutline);
        InteractionCanvas.Children.Add(_brushCursor);
        Panel.SetZIndex(_brushCursorOutline, int.MaxValue - 1);
        Panel.SetZIndex(_brushCursor, int.MaxValue);
        _previewRenderTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _previewRenderTimer.Tick += (_, _) =>
        {
            _previewRenderTimer.Stop();
            _ = RenderPreviewAsync();
        };
        DustCandidatesList.ItemsSource = _dustSpots;
        PeopleCandidatesList.ItemsSource = _people;
        PeopleCandidatesList.ItemTemplate = new DataTemplate(typeof(PersonCandidate)) { VisualTree = new FrameworkElementFactory(typeof(CheckBox)) };
        var personCheck = PeopleCandidatesList.ItemTemplate.VisualTree;
        personCheck.SetBinding(CheckBox.ContentProperty, new System.Windows.Data.Binding(nameof(PersonCandidate.Label)));
        personCheck.SetBinding(CheckBox.IsCheckedProperty, new System.Windows.Data.Binding(nameof(PersonCandidate.Selected)) { Mode = System.Windows.Data.BindingMode.TwoWay });
        personCheck.AddHandler(CheckBox.ClickEvent, new RoutedEventHandler((_, _) => RenderPersonOverlay()));
        DustCandidatesList.ItemTemplate = new DataTemplate(typeof(DustSpot))
        {
            VisualTree = new FrameworkElementFactory(typeof(CheckBox))
        };
        var check = DustCandidatesList.ItemTemplate.VisualTree;
        check.SetBinding(CheckBox.ContentProperty, new System.Windows.Data.Binding(nameof(DustSpot.Label)));
        check.SetBinding(CheckBox.IsCheckedProperty, new System.Windows.Data.Binding(nameof(DustSpot.Selected)) { Mode = System.Windows.Data.BindingMode.TwoWay });
        check.AddHandler(CheckBox.ClickEvent, new RoutedEventHandler(DustSpotCheck_Click));
        LoadRecentFiles();
        _ready = true;
        UpdateColorMixerControls(_selectedColorMixerChannel);
        SetEditingEnabled(false);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler(Control_Loaded), true);
        foreach (var slider in FindVisualChildren<Slider>(this))
            AttachSliderHistoryHandlers(slider);
        SetEditingEnabled(_source is not null);
    }

    private void Control_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Slider slider) AttachSliderHistoryHandlers(slider);
    }

    private void AttachSliderHistoryHandlers(Slider slider)
    {
        if (!_historySliders.Add(slider)) return;
        slider.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, _) => PushHistory()));
        slider.AddHandler(UIElement.PreviewKeyUpEvent, new KeyEventHandler((_, _) => PushHistory()));
    }

    private void EditorTab_Loaded(object sender, RoutedEventArgs e)
    {
        foreach (var slider in FindVisualChildren<Slider>(this)) AttachSliderHistoryHandlers(slider);
        SetEditingEnabled(_source is not null);
    }

    private void OpenPhoto_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open a photo",
            Filter = "Photos|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff|All files|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == true) OpenPhoto(dialog.FileName);
    }

    private void RecentFileButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: RecentFileEntry entry }) return;
        if (!File.Exists(entry.FullPath))
        {
            StatusText.Text = $"Can't find {entry.Name}. It may have been moved or renamed.";
            return;
        }
        OpenPhoto(entry.FullPath);
    }

    private void OpenPhoto(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            _source = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            TurnOffCanvasTools();
            var maxSide = Math.Max(_source.PixelWidth, _source.PixelHeight);
            _sourceToPreview = Math.Min(1d, 1400d / maxSide);
            _previewBase = _sourceToPreview < 1
                ? new TransformedBitmap(_source, new ScaleTransform(_sourceToPreview, _sourceToPreview))
                : _source;
            _previewPixels = new byte[_previewBase.PixelWidth * _previewBase.PixelHeight * 4];
            ToBgra(_previewBase).CopyPixels(_previewPixels, _previewBase.PixelWidth * 4, 0);
            _sourcePath = path;
            _adjustments = AdjustmentKeys.ToDictionary(k => k, _ => 0d);
        _ready = false;
        foreach (var slider in FindVisualChildren<Slider>(this)) if (slider.Tag is string key && AdjustmentKeys.Contains(key)) slider.Value = 0;
        _ready = true;
            _rotation = 0;
            _crop = null;
            _masks.Clear();
            _repairs.Clear();
            _inpaintPatches.Clear();
            _dustSpots.Clear();
            _skySelectionMask = null;
            _skyPaintOn = false;
            _skyEraseOn = false;
            _manualDustOn = false;
            SkyPaintButton.Content = "Paint sky: off";
            SkyEraseButton.Content = "Erase sky: off";
            ManualDustButton.Content = "Manual heal: off";
            SkySelectionOverlay.Source = null;
            _people.Clear();
            PersonOverlay.Source = null;
            _activeMask = NewMask("Mask 1");
            _history.Clear();
            _historyIndex = -1;
            RefreshMaskList();
            RefreshRecentFiles(path);
            EmptyMessage.Visibility = Visibility.Collapsed;
            Title = $"{Path.GetFileName(path)} — Local Photo Editor";
            SetEditingEnabled(true);
            RenderPreview();
            PushHistory();
            StatusText.Text = $"Opened {Path.GetFileName(path)}. Source file remains unchanged.";
        }
        catch (Exception ex) { StatusText.Text = $"Could not open photo: {ex.Message}"; }
    }

    private BrushMask NewMask(string name)
    {
        var m = new BrushMask(Guid.NewGuid().ToString("N"), name, _previewBase!.PixelWidth, _previewBase.PixelHeight);
        _masks.Add(m);
        return m;
    }

    private void GlobalSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready || sender is not Slider slider || slider.Tag is not string key) return;
        _adjustments[key] = slider.Value;
        UpdateSliderReadout(slider);
        if (_source is not null) QueuePreviewRender();
    }

    private void ColorMixerChannel_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || ColorMixerChannel.SelectedItem is not ComboBoxItem { Tag: string channel }) return;
        UpdateColorMixerControls(channel);
    }

    private void UpdateColorMixerControls(string channel)
    {
        _selectedColorMixerChannel = channel;
        _isUpdatingColorMixer = true;
        try
        {
            UpdateMixerControl(ColorMixerHueSlider, ColorMixerHueValue, "hue");
            UpdateMixerControl(ColorMixerSaturationSlider, ColorMixerSaturationValue, "saturation");
            UpdateMixerControl(ColorMixerLuminanceSlider, ColorMixerLuminanceValue, "luminance");
        }
        finally
        {
            _isUpdatingColorMixer = false;
        }
    }

    private void UpdateMixerControl(Slider slider, TextBox input, string adjustment)
    {
        var key = $"mixer:{_selectedColorMixerChannel}:{adjustment}";
        slider.Tag = key;
        input.Tag = key;
        slider.Value = _adjustments.GetValueOrDefault(key);
        UpdateSliderReadout(slider);
    }

    private void ColorMixerSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready || _isUpdatingColorMixer || _source is null || sender is not Slider slider || slider.Tag is not string key) return;
        _adjustments[key] = slider.Value;
        UpdateSliderReadout(slider);
        QueuePreviewRender();
    }

    private void RotationSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready || _source is null || sender is not Slider slider) return;
        _rotation = slider.Value;
        UpdateSliderReadout(slider);
        // While dragging on the photo, the WPF compositor rotates the existing
        // preview. Rebuilding the pixel buffer on every pointer event makes the
        // interaction feel laggy, especially on larger images.
        if (!_isRotating) QueuePreviewRender();
    }

    private void SliderValueTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox input) return;
        CommitSliderValue(input);
        e.Handled = true;
    }

    private void SliderValueTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox input) CommitSliderValue(input);
    }

    private void CommitSliderValue(TextBox input)
    {
        if (input.Tag is not string key)
        {
            StatusText.Text = "This value field is not linked to a slider.";
            return;
        }

        var slider = input.Parent is Panel parent
            ? parent.Children.OfType<Slider>().FirstOrDefault(candidate => Equals(candidate.Tag, key))
            : null;
        if (slider is null)
        {
            StatusText.Text = $"Couldn't find the slider for {key}.";
            return;
        }
        if (_source is null || !slider.IsEnabled)
        {
            input.Text = FormatSliderValue(slider);
            StatusText.Text = "Open a photo before changing slider values.";
            return;
        }
        if (key.StartsWith("mask:", StringComparison.Ordinal) && _activeMask is null)
        {
            input.Text = FormatSliderValue(slider);
            StatusText.Text = "Create or select a mask before changing mask adjustments.";
            return;
        }
        if (!double.TryParse(input.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var requested) ||
            double.IsNaN(requested) || double.IsInfinity(requested))
        {
            input.Text = FormatSliderValue(slider);
            StatusText.Text = $"Enter a valid number between {slider.Minimum:0.##} and {slider.Maximum:0.##}.";
            return;
        }

        var previous = slider.Value;
        slider.Value = Math.Clamp(requested, slider.Minimum, slider.Maximum);
        input.Text = FormatSliderValue(slider);
        if (slider.Value != requested)
            StatusText.Text = $"Value limited to the slider range ({slider.Minimum:0.##} to {slider.Maximum:0.##}).";
        else
            StatusText.Text = $"Set {key} to {input.Text}.";

        if (slider.Value != previous &&
            (AdjustmentKeys.Contains(key) || key.StartsWith("mask:", StringComparison.Ordinal) || key == "rotation"))
            PushHistory();
    }

    private void ResetAngle_Click(object sender, RoutedEventArgs e)
    {
        _rotation = 0; RotationSlider.Value = 0; _crop = null; RenderPreview(); PushHistory();
    }

    private void CropTool_Click(object sender, RoutedEventArgs e)
    {
        if (_source is null) return;
        var activate = !_isCropping;
        if (activate) TurnOffCanvasTools();
        _isCropping = activate;
        CropButton.Content = _isCropping ? "Drag a crop" : "Crop: off";
        InteractionCanvas.Cursor = _isCropping ? Cursors.Cross : Cursors.Arrow;
        StatusText.Text = _isCropping ? "Drag a rectangle over the photo to crop." : "Crop tool off.";
    }

    private void ResetCrop_Click(object sender, RoutedEventArgs e) { _crop = null; RenderPreview(); PushHistory(); }

    private void InteractionCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_source is null || _displayBitmap is null) return;
        var sourcePoint = ToPreviewPoint(e.GetPosition(InteractionCanvas));
        if (sourcePoint is null) return;
        InteractionCanvas.CaptureMouse();
        if (_rotateToolOn)
        {
            _isRotating = true;
            _rotateStartPoint = e.GetPosition(InteractionCanvas);
            _rotateStartDegrees = _rotation;
            _rotationGestureCenter = new Point(InteractionCanvas.ActualWidth / 2, InteractionCanvas.ActualHeight / 2);
            var startVector = _rotateStartPoint - _rotationGestureCenter;
            _rotateUsesAngularGesture = startVector.Length >= 36;
            _rotateStartPointerAngle = Math.Atan2(startVector.Y, startVector.X);
            ShowRotationGrid();
        }
        else if (_isCropping)
        {
            _cropStart = sourcePoint.Value;
            _cropOutline = new Rectangle { Stroke = Brushes.White, StrokeThickness = 2, StrokeDashArray = [5, 3], Fill = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)) };
            InteractionCanvas.Children.Add(_cropOutline);
            Canvas.SetLeft(_cropOutline, e.GetPosition(InteractionCanvas).X);
            Canvas.SetTop(_cropOutline, e.GetPosition(InteractionCanvas).Y);
        }
        else if (_manualDustOn)
        {
            ApplyManualDust(sourcePoint.Value);
        }
        else if (_skyPaintOn || _skyEraseOn)
        {
            _isPainting = true;
            _isPaintingSky = true;
            _lastPaintPoint = sourcePoint.Value;
            PaintSkyStroke(_lastPaintPoint, _lastPaintPoint, _skyEraseOn);
            BeginSkyStrokePreview(e.GetPosition(InteractionCanvas));
        }
        else if (_activeMask is not null && BrushButton.Content?.ToString()?.EndsWith("on", StringComparison.OrdinalIgnoreCase) == true)
        {
            _isPainting = true;
            _isPaintingSky = false;
            _lastPaintPoint = sourcePoint.Value;
            PaintStroke(_lastPaintPoint, _lastPaintPoint);
            RenderMaskOverlay();
        }
    }

    private void InteractionCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_source is null) return;
        var point = e.GetPosition(InteractionCanvas);
        var imagePoint = ToPreviewPoint(point);
        _lastCursorPoint = point;
        _hasCursorPoint = true;
        var wasOverPhoto = _isOverPhoto;
        _isOverPhoto = imagePoint is not null;
        if (wasOverPhoto != _isOverPhoto)
        {
            RenderMaskOverlay();
            if (_isOverPhoto) RenderSkyOverlay();
            else SkySelectionOverlay.Source = null;
        }
        if (_isRotating)
        {
            double gestureDegrees;
            if (_rotateUsesAngularGesture)
            {
                var vector = point - _rotationGestureCenter;
                var pointerAngle = Math.Atan2(vector.Y, vector.X);
                var deltaAngle = pointerAngle - _rotateStartPointerAngle;
                while (deltaAngle > Math.PI) deltaAngle -= Math.PI * 2;
                while (deltaAngle < -Math.PI) deltaAngle += Math.PI * 2;
                gestureDegrees = deltaAngle * 180 / Math.PI;
            }
            else
            {
                // At the exact center there is no meaningful cursor angle, so
                // use a small, predictable fallback for this rare gesture.
                var deltaX = point.X - _rotateStartPoint.X;
                var deltaY = point.Y - _rotateStartPoint.Y;
                gestureDegrees = (Math.Abs(deltaX) >= Math.Abs(deltaY) ? deltaX : -deltaY) * .04;
            }
            _rotation = Math.Clamp(_rotateStartDegrees + gestureDegrees, -15, 15);
            RotationSlider.Value = _rotation;
            var liveAngle = _rotation - _rotateStartDegrees;
            PhotoImage.RenderTransform = new RotateTransform(liveAngle);
            MaskOverlay.RenderTransform = new RotateTransform(liveAngle);
            SkySelectionOverlay.RenderTransform = new RotateTransform(liveAngle);
            UpdateRotationGridClip(liveAngle);
            return;
        }
        UpdateBrushCursor(point, imagePoint is not null);
        if (_isPaintingSky && imagePoint is not null)
        {
            PaintSkyStroke(_lastPaintPoint, imagePoint.Value, _skyEraseOn);
            _lastPaintPoint = imagePoint.Value;
            if (_skyStrokePreview is not null)
            {
                _skyStrokePreview.StrokeThickness = DustSkyBrushSizeSlider.Value;
                _skyStrokePreview.Points.Add(point);
            }
        }
        else if (_isPainting && imagePoint is not null && _activeMask is not null)
        {
            PaintStroke(_lastPaintPoint, imagePoint.Value);
            _lastPaintPoint = imagePoint.Value;
            RenderMaskOverlay();
        }
        if (_isCropping && _cropOutline is not null)
        {
            var x = Math.Min(_cropStart.X, imagePoint?.X ?? _cropStart.X);
            var y = Math.Min(_cropStart.Y, imagePoint?.Y ?? _cropStart.Y);
            var w = Math.Abs(_cropStart.X - (imagePoint?.X ?? _cropStart.X));
            var h = Math.Abs(_cropStart.Y - (imagePoint?.Y ?? _cropStart.Y));
            var rect = PreviewToStageRect(new Rect(x, y, w, h));
            Canvas.SetLeft(_cropOutline, rect.X); Canvas.SetTop(_cropOutline, rect.Y);
            _cropOutline.Width = rect.Width; _cropOutline.Height = rect.Height;
        }
    }

    private void InteractionCanvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_skyPaintOn || _skyEraseOn)
        {
            DustSkyBrushSizeSlider.Value = Math.Clamp(DustSkyBrushSizeSlider.Value + (e.Delta > 0 ? 5 : -5), DustSkyBrushSizeSlider.Minimum, DustSkyBrushSizeSlider.Maximum);
            UpdateSliderReadout(DustSkyBrushSizeSlider);
            e.Handled = true;
            return;
        }
        if (_manualDustOn)
        {
            ManualDustSizeSlider.Value = Math.Clamp(ManualDustSizeSlider.Value + (e.Delta > 0 ? 2 : -2), ManualDustSizeSlider.Minimum, ManualDustSizeSlider.Maximum);
            UpdateSliderReadout(ManualDustSizeSlider);
            e.Handled = true;
            return;
        }
        if (_activeMask is null || !BrushButton.Content!.ToString()!.EndsWith("on", StringComparison.OrdinalIgnoreCase)) return;
        var point = e.GetPosition(InteractionCanvas);
        if (ToPreviewPoint(point) is null) return;
        BrushSizeSlider.Value = Math.Clamp(BrushSizeSlider.Value + (e.Delta > 0 ? 5 : -5), BrushSizeSlider.Minimum, BrushSizeSlider.Maximum);
        UpdateSliderReadout(BrushSizeSlider);
        UpdateBrushCursor(point, true);
        StatusText.Text = $"Brush size: {BrushSizeSlider.Value:0}px. Scroll over the photo to resize.";
        e.Handled = true;
    }

    private void BrushSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is Slider slider) UpdateSliderReadout(slider);
        if (_hasCursorPoint) UpdateBrushCursor(_lastCursorPoint, ToPreviewPoint(_lastCursorPoint) is not null);
    }

    private void InteractionCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        InteractionCanvas.ReleaseMouseCapture();
        if (_isRotating)
        {
            _isRotating = false;
            ClearRotationGrid();
            PhotoImage.RenderTransform = Transform.Identity;
            MaskOverlay.RenderTransform = Transform.Identity;
            SkySelectionOverlay.RenderTransform = Transform.Identity;
            RenderPreview();
            PushHistory();
            StatusText.Text = $"Rotation set to {_rotation:0.00}°. Drag again to fine tune.";
        }
        if (_isPainting)
        {
            _isPainting = false;
            if (_isPaintingSky)
            {
                _isPaintingSky = false;
                ClearSkyStrokePreview();
                RenderSkyOverlay();
                StatusText.Text = "Sky selection updated. Scan again to use this area; use Erase sky to refine it.";
            }
            else PushHistory();
        }
        if (_isCropping && _cropOutline is not null && _displayBitmap is not null)
        {
            var end = ToPreviewPoint(e.GetPosition(InteractionCanvas));
            if (end is not null)
            {
                var left = Math.Min(_cropStart.X, end.Value.X); var top = Math.Min(_cropStart.Y, end.Value.Y);
                var width = Math.Abs(_cropStart.X - end.Value.X); var height = Math.Abs(_cropStart.Y - end.Value.Y);
                if (width > 12 && height > 12)
                {
                    var prior = _crop ?? new Rect(0, 0, 1, 1);
                    var displayWidth = _displayBitmap.PixelWidth; var displayHeight = _displayBitmap.PixelHeight;
                    _crop = new Rect(prior.X + left / displayWidth * prior.Width, prior.Y + top / displayHeight * prior.Height,
                        width / displayWidth * prior.Width, height / displayHeight * prior.Height);
                    RenderPreview(); PushHistory(); StatusText.Text = "Crop applied. Use Reset crop to restore the full frame.";
                }
            }
            InteractionCanvas.Children.Remove(_cropOutline); _cropOutline = null;
        }
    }

    private Point? ToPreviewPoint(Point stagePoint)
    {
        if (_displayBitmap is null) return null;
        var scale = Math.Min(InteractionCanvas.ActualWidth / _displayBitmap.PixelWidth, InteractionCanvas.ActualHeight / _displayBitmap.PixelHeight);
        if (scale <= 0) return null;
        var width = _displayBitmap.PixelWidth * scale; var height = _displayBitmap.PixelHeight * scale;
        var x = (stagePoint.X - (InteractionCanvas.ActualWidth - width) / 2) / scale;
        var y = (stagePoint.Y - (InteractionCanvas.ActualHeight - height) / 2) / scale;
        if (x < 0 || y < 0 || x >= _displayBitmap.PixelWidth || y >= _displayBitmap.PixelHeight) return null;
        return new Point(x, y);
    }

    private Rect PreviewToStageRect(Rect rect)
    {
        if (_displayBitmap is null) return Rect.Empty;
        var scale = Math.Min(InteractionCanvas.ActualWidth / _displayBitmap.PixelWidth, InteractionCanvas.ActualHeight / _displayBitmap.PixelHeight);
        return new Rect((InteractionCanvas.ActualWidth - _displayBitmap.PixelWidth * scale) / 2 + rect.X * scale,
            (InteractionCanvas.ActualHeight - _displayBitmap.PixelHeight * scale) / 2 + rect.Y * scale, rect.Width * scale, rect.Height * scale);
    }

    private void PaintStroke(Point a, Point b)
    {
        if (_activeMask is null || _previewBase is null) return;
        var distance = (b - a).Length;
        var steps = Math.Max(1, (int)(distance / Math.Max(1, BrushSizeSlider.Value / 4)));
        var radius = Math.Max(2, BrushSizeSlider.Value / 2 / Math.Min(InteractionCanvas.ActualWidth / _displayBitmap!.PixelWidth, InteractionCanvas.ActualHeight / _displayBitmap.PixelHeight));
        for (var step = 0; step <= steps; step++)
        {
            var p = a + (b - a) * (step / (double)steps);
            var src = DisplayToSourcePreview(p);
            StampMask(src.X, src.Y, radius);
        }
    }

    private Point DisplayToSourcePreview(Point p)
    {
        if (_displayBitmap is null || _previewBase is null) return p;
        var crop = _crop ?? new Rect(0, 0, 1, 1);
        var rx = p.X + crop.X * RotatedWidth(); var ry = p.Y + crop.Y * RotatedHeight();
        var cx = RotatedWidth() / 2d; var cy = RotatedHeight() / 2d; var a = -_rotation * Math.PI / 180;
        var dx = rx - cx; var dy = ry - cy;
        return new Point((dx * Math.Cos(a) - dy * Math.Sin(a)) + _previewBase.PixelWidth / 2d,
            (dx * Math.Sin(a) + dy * Math.Cos(a)) + _previewBase.PixelHeight / 2d);
    }

    private void StampMask(double x, double y, double radius)
    {
        if (_activeMask is null) return;
        var r = (int)Math.Ceiling(radius); var cx = (int)Math.Round(x); var cy = (int)Math.Round(y);
        for (var yy = Math.Max(0, cy - r); yy <= Math.Min(_activeMask.Height - 1, cy + r); yy++)
        for (var xx = Math.Max(0, cx - r); xx <= Math.Min(_activeMask.Width - 1, cx + r); xx++)
        {
            var d = Math.Sqrt((xx - x) * (xx - x) + (yy - y) * (yy - y));
            if (d <= radius) _activeMask.Alpha[yy * _activeMask.Width + xx] = 255;
        }
    }

    private void NewMask_Click(object sender, RoutedEventArgs e)
    {
        if (_previewBase is null) return;
        _activeMask = NewMask($"Mask {_masks.Count + 1}"); RefreshMaskList(); RenderMaskOverlay(); PushHistory();
    }

    private void DeleteMask_Click(object sender, RoutedEventArgs e)
    {
        if (_activeMask is null) return;
        _masks.Remove(_activeMask); _activeMask = _masks.LastOrDefault(); RefreshMaskList(); RenderPreview(); PushHistory();
    }

    private void TurnOffCanvasTools()
    {
        _isCropping = false;
        _rotateToolOn = false;
        _skyPaintOn = false;
        _skyEraseOn = false;
        _manualDustOn = false;
        _isPainting = false;
        _isPaintingSky = false;
        CropButton.Content = "Crop: off";
        RotateDragButton.Content = "Drag to rotate";
        BrushButton.Content = "Brush mask: off";
        SkyPaintButton.Content = "Paint sky: off";
        SkyEraseButton.Content = "Erase sky: off";
        ManualDustButton.Content = "Manual heal: off";
        InteractionCanvas.Cursor = Cursors.Arrow;
        ClearSkyStrokePreview();
        MaskOverlay.Source = null;
        HideBrushCursor();
    }

    private void SkyPaintButton_Click(object sender, RoutedEventArgs e)
    {
        if (_source is null) return;
        var activate = !_skyPaintOn;
        TurnOffCanvasTools();
        _skyPaintOn = activate;
        SkyPaintButton.Content = activate ? "Paint sky: on" : "Paint sky: off";
        InteractionCanvas.Cursor = activate ? Cursors.Cross : Cursors.Arrow;
        StatusText.Text = activate
            ? "Paint over the sky to restrict dust suggestions. Use the wheel to resize the brush."
            : "Sky painting off.";
        if (activate && _hasCursorPoint) UpdateBrushCursor(_lastCursorPoint, ToPreviewPoint(_lastCursorPoint) is not null);
    }

    private void SkyEraseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_source is null) return;
        var activate = !_skyEraseOn;
        TurnOffCanvasTools();
        _skyEraseOn = activate;
        SkyEraseButton.Content = activate ? "Erase sky: on" : "Erase sky: off";
        InteractionCanvas.Cursor = activate ? Cursors.Cross : Cursors.Arrow;
        StatusText.Text = activate
            ? "Erase from the sky selection to exclude objects. Use the wheel to resize the brush."
            : "Sky eraser off.";
        if (activate && _hasCursorPoint) UpdateBrushCursor(_lastCursorPoint, ToPreviewPoint(_lastCursorPoint) is not null);
    }

    private void ClearSkySelection_Click(object sender, RoutedEventArgs e)
    {
        _skySelectionMask = null;
        RenderSkyOverlay();
        StatusText.Text = "Sky selection cleared. The next scan will use the top-height setting.";
    }

    private void ManualDustButton_Click(object sender, RoutedEventArgs e)
    {
        if (_source is null) return;
        var activate = !_manualDustOn;
        TurnOffCanvasTools();
        _manualDustOn = activate;
        ManualDustButton.Content = activate ? "Manual heal: on" : "Manual heal: off";
        InteractionCanvas.Cursor = activate ? Cursors.Cross : Cursors.Arrow;
        StatusText.Text = activate
            ? "Click a dust spot to heal it. Use the wheel to change spot size; Undo will revert each repair."
            : "Manual spot healing off.";
        if (activate && _hasCursorPoint) UpdateBrushCursor(_lastCursorPoint, ToPreviewPoint(_lastCursorPoint) is not null);
        else HideBrushCursor();
    }

    private void MaskSelect_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || MaskSelect.SelectedItem is not BrushMask mask) return;
        _activeMask = mask; MaskName.Text = mask.Name;
        foreach (var slider in FindVisualChildren<Slider>(this))
            if (slider.Tag is string tag && tag.StartsWith("mask:", StringComparison.Ordinal) && mask.Adjustments.TryGetValue(tag[5..], out var value)) slider.Value = value;
        RenderPreview();
    }

    private void MaskSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready || _activeMask is null || sender is not Slider slider || slider.Tag is not string tag || !tag.StartsWith("mask:", StringComparison.Ordinal)) return;
        _activeMask.Adjustments[tag[5..]] = slider.Value;
        UpdateSliderReadout(slider);
        QueuePreviewRender();
    }

    private void DustStrengthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is Slider slider) UpdateSliderReadout(slider);
    }

    private void DustSkyAreaSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is Slider slider) UpdateSliderReadout(slider);
    }

    private void DustSkyBrushSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is Slider slider) UpdateSliderReadout(slider);
        if (_hasCursorPoint && (_skyPaintOn || _skyEraseOn))
            UpdateBrushCursor(_lastCursorPoint, ToPreviewPoint(_lastCursorPoint) is not null);
    }

    private void ManualDustSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is Slider slider) UpdateSliderReadout(slider);
        if (_hasCursorPoint && _manualDustOn)
            UpdateBrushCursor(_lastCursorPoint, ToPreviewPoint(_lastCursorPoint) is not null);
    }

    private void PaintSkyStroke(Point a, Point b, bool erase)
    {
        if (_previewBase is null || _displayBitmap is null || erase && _skySelectionMask is null) return;
        var scale = Math.Min(InteractionCanvas.ActualWidth / _displayBitmap.PixelWidth, InteractionCanvas.ActualHeight / _displayBitmap.PixelHeight);
        if (scale <= 0) return;
        var radius = Math.Max(2, DustSkyBrushSizeSlider.Value / 2 / scale);
        var distance = (b - a).Length;
        var steps = Math.Max(1, (int)Math.Ceiling(distance / Math.Max(1, radius / 2)));
        for (var step = 0; step <= steps; step++)
        {
            var point = a + (b - a) * (step / (double)steps);
            var sourcePoint = DisplayToSourcePreview(point);
            StampSkySelection(sourcePoint, radius, erase);
        }
    }

    private void BeginSkyStrokePreview(Point point)
    {
        ClearSkyStrokePreview();
        _skyStrokePreview = new Polyline
        {
            Stroke = new SolidColorBrush(_skyEraseOn
                ? Color.FromArgb(170, 255, 95, 78)
                : Color.FromArgb(135, 24, 220, 255)),
            StrokeThickness = DustSkyBrushSizeSlider.Value,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false,
            Tag = "sky-stroke-preview"
        };
        _skyStrokePreview.Points.Add(point);
        _skyStrokePreview.Points.Add(point);
        InteractionCanvas.Children.Add(_skyStrokePreview);
    }

    private void ClearSkyStrokePreview()
    {
        if (_skyStrokePreview is null) return;
        InteractionCanvas.Children.Remove(_skyStrokePreview);
        _skyStrokePreview = null;
    }

    private void StampSkySelection(Point point, double radius, bool erase)
    {
        if (_previewBase is null) return;
        _skySelectionMask ??= new byte[_previewBase.PixelWidth * _previewBase.PixelHeight];
        var x = Math.Clamp((int)Math.Round(point.X), 0, _previewBase.PixelWidth - 1);
        var y = Math.Clamp((int)Math.Round(point.Y), 0, _previewBase.PixelHeight - 1);
        var r = (int)Math.Ceiling(radius);
        for (var yy = Math.Max(0, y - r); yy <= Math.Min(_previewBase.PixelHeight - 1, y + r); yy++)
        for (var xx = Math.Max(0, x - r); xx <= Math.Min(_previewBase.PixelWidth - 1, x + r); xx++)
        {
            if ((xx - point.X) * (xx - point.X) + (yy - point.Y) * (yy - point.Y) > radius * radius) continue;
            _skySelectionMask[yy * _previewBase.PixelWidth + xx] = erase ? (byte)0 : (byte)255;
        }
    }

    private void ApplyManualDust(Point displayPoint)
    {
        if (_previewPixels is null || _previewBase is null || _displayBitmap is null) return;
        var point = DisplayToSourcePreview(displayPoint);
        if (point.X < 0 || point.Y < 0 || point.X >= _previewBase.PixelWidth || point.Y >= _previewBase.PixelHeight)
        {
            StatusText.Text = "That point is outside the unrotated photo. Click a visible photo detail.";
            return;
        }

        var scale = Math.Min(InteractionCanvas.ActualWidth / _displayBitmap.PixelWidth, InteractionCanvas.ActualHeight / _displayBitmap.PixelHeight);
        var radius = Math.Max(2, ManualDustSizeSlider.Value / 2 / Math.Max(scale, .001));
        var x = Math.Clamp((int)Math.Round(point.X), 0, _previewBase.PixelWidth - 1);
        var y = Math.Clamp((int)Math.Round(point.Y), 0, _previewBase.PixelHeight - 1);
        var clone = DustDetectionService.FindManualClonePoint(
            _previewPixels, _previewBase.PixelWidth, _previewBase.PixelHeight, x, y, (int)Math.Ceiling(radius));
        if (clone is null)
        {
            StatusText.Text = "Couldn't find a clean nearby patch. Try a smaller spot size or a point farther from the photo edge.";
            return;
        }

        _repairs.Add(new Repair(
            point.X / _sourceToPreview,
            point.Y / _sourceToPreview,
            radius / _sourceToPreview,
            clone.Value.X / _sourceToPreview,
            clone.Value.Y / _sourceToPreview));
        RenderPreview();
        PushHistory();
        StatusText.Text = "Applied a manual spot repair. Undo is available.";
    }

    private static void UpdateSliderReadout(Slider slider)
    {
        if (slider.Tag is not string key || slider.Parent is not Panel parent) return;
        var readout = parent.Children.OfType<TextBox>().FirstOrDefault(input => Equals(input.Tag, key));
        if (readout is null || readout.IsKeyboardFocusWithin) return;
        readout.Text = FormatSliderValue(slider);
    }

    private static string FormatSliderValue(Slider slider) => slider.Value.ToString("0.##", CultureInfo.CurrentCulture);

    private void MaskName_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_ready || _activeMask is null) return;
        _activeMask.Name = string.IsNullOrWhiteSpace(MaskName.Text) ? "Mask" : MaskName.Text;
        var selected = _activeMask;
        var index = MaskSelect.SelectedIndex;
        RefreshMaskList();
        if (index >= 0) MaskSelect.SelectedIndex = index;
        PushHistory();
    }

    private void RefreshMaskList()
    {
        if (!_ready) return;
        MaskSelect.ItemsSource = null; MaskSelect.ItemsSource = _masks.ToList();
        MaskSelect.DisplayMemberPath = nameof(BrushMask.Name); MaskSelect.SelectedItem = _activeMask;
        MaskName.Text = _activeMask?.Name ?? "";
    }

    private void BrushButton_Click(object sender, RoutedEventArgs e)
    {
        if (_activeMask is null) return;
        var isOn = !BrushButton.Content!.ToString()!.EndsWith("on", StringComparison.OrdinalIgnoreCase);
        if (isOn) TurnOffCanvasTools();
        BrushButton.Content = isOn ? "Brush mask: on" : "Brush mask: off";
        InteractionCanvas.Cursor = isOn ? Cursors.Cross : Cursors.Arrow;
        if (!isOn) MaskOverlay.Source = null; else RenderMaskOverlay();
        if (isOn && _hasCursorPoint) UpdateBrushCursor(_lastCursorPoint, ToPreviewPoint(_lastCursorPoint) is not null);
        else HideBrushCursor();
    }

    private void UpdateBrushCursor(Point point, bool overPhoto)
    {
        var brushIsOn = BrushButton.Content?.ToString()?.EndsWith("on", StringComparison.OrdinalIgnoreCase) == true;
        var skyBrushIsOn = _skyPaintOn || _skyEraseOn;
        if ((!brushIsOn && !skyBrushIsOn && !_manualDustOn) || !overPhoto || _isCropping || _rotateToolOn || _isRotating || _brushCursor is null || _brushCursorOutline is null)
        {
            HideBrushCursor();
            return;
        }

        var diameter = Math.Max(4, skyBrushIsOn
            ? DustSkyBrushSizeSlider.Value
            : _manualDustOn ? ManualDustSizeSlider.Value : BrushSizeSlider.Value);
        foreach (var cursor in new[] { _brushCursorOutline, _brushCursor })
        {
            cursor.Width = diameter;
            cursor.Height = diameter;
            Canvas.SetLeft(cursor, point.X - diameter / 2);
            Canvas.SetTop(cursor, point.Y - diameter / 2);
            cursor.Visibility = Visibility.Visible;
        }
    }

    private void HideBrushCursor()
    {
        if (_brushCursorOutline is not null) _brushCursorOutline.Visibility = Visibility.Collapsed;
        if (_brushCursor is not null) _brushCursor.Visibility = Visibility.Collapsed;
    }

    private void RotateDragButton_Click(object sender, RoutedEventArgs e)
    {
        var activate = !_rotateToolOn;
        if (activate) TurnOffCanvasTools();
        _rotateToolOn = activate;
        RotateDragButton.Content = _rotateToolOn ? "Drag to rotate: on" : "Drag to rotate";
        InteractionCanvas.Cursor = _rotateToolOn ? Cursors.SizeWE : (_isCropping ? Cursors.Cross : Cursors.Arrow);
        StatusText.Text = _rotateToolOn ? "Drag around any photo edge to rotate it clockwise or counterclockwise." : "Drag rotation tool off.";
    }

    private void ShowRotationGrid()
    {
        ClearRotationGrid();
        if (_displayBitmap is null) return;
        var scale = Math.Min(InteractionCanvas.ActualWidth / _displayBitmap.PixelWidth, InteractionCanvas.ActualHeight / _displayBitmap.PixelHeight);
        var width = _displayBitmap.PixelWidth * scale;
        var height = _displayBitmap.PixelHeight * scale;
        var left = (InteractionCanvas.ActualWidth - width) / 2;
        var top = (InteractionCanvas.ActualHeight - height) / 2;
        for (var part = 1; part < 3; part++)
        {
            var x = left + width * part / 3;
            var y = top + height * part / 3;
            var vertical = new Line { X1 = x, Y1 = top, X2 = x, Y2 = top + height, Stroke = Brushes.White, StrokeThickness = 1, Opacity = .72, IsHitTestVisible = false };
            var horizontal = new Line { X1 = left, Y1 = y, X2 = left + width, Y2 = y, Stroke = Brushes.White, StrokeThickness = 1, Opacity = .72, IsHitTestVisible = false };
            _rotationGridLines.Add(vertical);
            _rotationGridLines.Add(horizontal);
            RotationGridOverlay.Children.Add(vertical);
            RotationGridOverlay.Children.Add(horizontal);
        }
        RotationGridOverlay.Visibility = Visibility.Visible;
        UpdateRotationGridClip(0);
    }

    private void ClearRotationGrid()
    {
        RotationGridOverlay.Visibility = Visibility.Collapsed;
        RotationGridOverlay.Clip = null;
        foreach (var line in _rotationGridLines) RotationGridOverlay.Children.Remove(line);
        _rotationGridLines.Clear();
    }

    private void UpdateRotationGridClip(double angle)
    {
        if (_displayBitmap is null || RotationGridOverlay.ActualWidth <= 0 || RotationGridOverlay.ActualHeight <= 0) return;
        var scale = Math.Min(RotationGridOverlay.ActualWidth / _displayBitmap.PixelWidth, RotationGridOverlay.ActualHeight / _displayBitmap.PixelHeight);
        var width = _displayBitmap.PixelWidth * scale;
        var height = _displayBitmap.PixelHeight * scale;
        var left = (RotationGridOverlay.ActualWidth - width) / 2;
        var top = (RotationGridOverlay.ActualHeight - height) / 2;
        var clip = new RectangleGeometry(new Rect(left, top, width, height))
        {
            Transform = new RotateTransform(angle, left + width / 2, top + height / 2)
        };
        RotationGridOverlay.Clip = clip;
    }

    private void InteractionCanvas_MouseEnter(object sender, MouseEventArgs e)
    {
        var point = e.GetPosition(InteractionCanvas);
        _lastCursorPoint = point;
        _hasCursorPoint = true;
        _isOverPhoto = ToPreviewPoint(point) is not null;
        UpdateBrushCursor(point, _isOverPhoto);
        RenderMaskOverlay();
        if (_isOverPhoto) RenderSkyOverlay();
    }

    private void InteractionCanvas_MouseLeave(object sender, MouseEventArgs e)
    {
        _isOverPhoto = false;
        MaskOverlay.Source = null;
        SkySelectionOverlay.Source = null;
        HideBrushCursor();
    }

    private void ClearMask_Click(object sender, RoutedEventArgs e)
    {
        if (_activeMask is null) return;
        Array.Clear(_activeMask.Alpha); RenderMaskOverlay(); PushHistory();
    }

    private void RenderPreview()
    {
        _previewRenderTimer.Stop();
        _previewRenderGeneration++;
        _previewRenderCancellation?.Cancel();
        _previewRenderCancellation = null;
        if (_previewBase is null) return;
        PhotoImage.RenderTransform = Transform.Identity;
        MaskOverlay.RenderTransform = Transform.Identity;
        SkySelectionOverlay.RenderTransform = Transform.Identity;
        var bitmap = ApplyAdjustments(_previewBase, _adjustments, _masks, _repairs, _inpaintPatches, _sourceToPreview);
        DisplayAdjustedPreview(bitmap);
    }

    private void QueuePreviewRender()
    {
        if (_previewPixels is null) return;
        _previewRenderGeneration++;
        _previewRenderCancellation?.Cancel();
        _previewRenderTimer.Stop();
        _previewRenderTimer.Start();
    }

    private async Task RenderPreviewAsync()
    {
        if (_previewBase is null || _previewPixels is null) return;

        _previewRenderCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _previewRenderCancellation = cancellation;
        var token = cancellation.Token;
        var generation = ++_previewRenderGeneration;
        var width = _previewBase.PixelWidth;
        var height = _previewBase.PixelHeight;
        var sourcePixels = _previewPixels;
        var adjustments = new Dictionary<string, double>(_adjustments);
        var masks = _masks.Select(mask => new BrushMask(mask.Id, mask.Name, mask.Width, mask.Height)
        {
            Alpha = (byte[])mask.Alpha.Clone(),
            Adjustments = new Dictionary<string, double>(mask.Adjustments)
        }).ToList();
        var repairs = new List<Repair>(_repairs);
        var inpaint = _inpaintPatches.ToList();
        var sourceToPreview = _sourceToPreview;
        var rotation = _rotation;
        var crop = _crop;

        try
        {
            var pixels = await Task.Run(() =>
            {
                var copy = (byte[])sourcePixels.Clone();
                ApplyAdjustmentBytes(copy, width, height, adjustments, masks, repairs, inpaint, sourceToPreview, token);
                return copy;
            }, token);

            if (token.IsCancellationRequested || generation != _previewRenderGeneration || _previewBase is null) return;
            var bitmap = CreateBitmap(width, height, pixels);
            if (Math.Abs(rotation) > 0.001) bitmap = RotateBitmap(bitmap, rotation);
            _rotatedWidth = bitmap.PixelWidth;
            _rotatedHeight = bitmap.PixelHeight;
            if (crop is Rect cropRect) bitmap = ApplyCrop(bitmap, cropRect);
            _displayBitmap = bitmap;
            PhotoImage.Source = bitmap;
            RenderMaskOverlay();
            RenderSkyOverlay();
            RenderDustMarkers();
            RenderPersonOverlay();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (generation == _previewRenderGeneration) StatusText.Text = $"Preview update failed: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_previewRenderCancellation, cancellation)) _previewRenderCancellation = null;
            cancellation.Dispose();
        }
    }

    private void DisplayAdjustedPreview(BitmapSource bitmap)
    {
        BitmapSource rotated = bitmap;
        if (Math.Abs(_rotation) > 0.001)
        {
            rotated = RotateBitmap(bitmap, _rotation);
        }
        _rotatedWidth = rotated.PixelWidth;
        _rotatedHeight = rotated.PixelHeight;
        rotated = ApplyCrop(rotated);
        _displayBitmap = rotated;
        PhotoImage.Source = rotated;
        RenderMaskOverlay();
        RenderSkyOverlay();
        RenderDustMarkers();
        RenderPersonOverlay();
    }

    private BitmapSource ApplyCrop(BitmapSource bitmap)
    {
        if (_crop is not Rect crop) return bitmap;
        return ApplyCrop(bitmap, crop);
    }

    private static BitmapSource ApplyCrop(BitmapSource bitmap, Rect crop)
    {
        if (crop.Width <= 0 || crop.Height <= 0) return bitmap;
        var x = Math.Clamp((int)Math.Round(crop.X * bitmap.PixelWidth), 0, bitmap.PixelWidth - 1);
        var y = Math.Clamp((int)Math.Round(crop.Y * bitmap.PixelHeight), 0, bitmap.PixelHeight - 1);
        var w = Math.Clamp((int)Math.Round(crop.Width * bitmap.PixelWidth), 1, bitmap.PixelWidth - x);
        var h = Math.Clamp((int)Math.Round(crop.Height * bitmap.PixelHeight), 1, bitmap.PixelHeight - y);
        var result = new CroppedBitmap(bitmap, new Int32Rect(x, y, w, h)); result.Freeze(); return result;
    }

    private static BitmapSource RotateBitmap(BitmapSource source, double angleDegrees)
    {
        var radians = angleDegrees * Math.PI / 180d;
        var width = Math.Max(1, (int)Math.Ceiling(Math.Abs(source.PixelWidth * Math.Cos(radians)) + Math.Abs(source.PixelHeight * Math.Sin(radians))));
        var height = Math.Max(1, (int)Math.Ceiling(Math.Abs(source.PixelHeight * Math.Cos(radians)) + Math.Abs(source.PixelWidth * Math.Sin(radians))));
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var context = visual.RenderOpen())
        {
            context.PushTransform(new RotateTransform(angleDegrees, width / 2d, height / 2d));
            context.DrawImage(source, new Rect((width - source.PixelWidth) / 2d, (height - source.PixelHeight) / 2d, source.PixelWidth, source.PixelHeight));
            context.Pop();
        }
        var dpiX = source.DpiX > 0 ? source.DpiX : 96;
        var dpiY = source.DpiY > 0 ? source.DpiY : 96;
        var rendered = new RenderTargetBitmap(width, height, dpiX, dpiY, PixelFormats.Pbgra32);
        rendered.Render(visual);
        rendered.Freeze();
        return rendered;
    }

    private BitmapSource ApplyAdjustments(BitmapSource source, Dictionary<string, double> values, List<BrushMask> masks, List<Repair> repairs, List<InpaintPatch> inpaint, double sourceToPreview)
    {
        var bgra = ToBgra(source); var bytes = new byte[bgra.PixelWidth * bgra.PixelHeight * 4]; bgra.CopyPixels(bytes, bgra.PixelWidth * 4, 0);
        ApplyAdjustmentBytes(bytes, bgra.PixelWidth, bgra.PixelHeight, values, masks, repairs, inpaint, sourceToPreview, CancellationToken.None);
        return CreateBitmap(bgra.PixelWidth, bgra.PixelHeight, bytes);
    }

    private static void ApplyAdjustmentBytes(byte[] bytes, int width, int height, Dictionary<string, double> values, List<BrushMask> masks, List<Repair> repairs, List<InpaintPatch> inpaint, double sourceToPreview, CancellationToken cancellationToken)
    {
        ApplyInpaintPatches(bytes, width, height, inpaint);
        ApplyRepairs(bytes, width, height, repairs, sourceToPreview);
        var globalSettings = TuneSettings.From(values);
        var hasGlobalAdjustments = !globalSettings.IsIdentity;
        var activeMasks = masks.Select(mask => (Mask: mask, Settings: TuneSettings.From(mask.Adjustments),
                SameDimensions: mask.Width == width && mask.Height == height))
            .Where(item => !item.Settings.IsIdentity).ToArray();
        if (!hasGlobalAdjustments && activeMasks.Length == 0) return;

        var parallelOptions = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1)
        };
        Parallel.For(0, height, parallelOptions, y =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                var i = row + x * 4;
                var r = bytes[i + 2]; var g = bytes[i + 1]; var b = bytes[i];
                var p = hasGlobalAdjustments ? Tune(r, g, b, globalSettings, x, y, width, height) : (r, g, b);
                for (var maskIndex = 0; maskIndex < activeMasks.Length; maskIndex++)
                {
                    var item = activeMasks[maskIndex];
                    var mask = item.Mask;
                    var pixelIndex = item.SameDimensions
                        ? y * width + x
                        : Math.Clamp((int)(y * (double)mask.Height / height), 0, mask.Height - 1) * mask.Width
                            + Math.Clamp((int)(x * (double)mask.Width / width), 0, mask.Width - 1);
                    var alpha = mask.Alpha[pixelIndex] / 255d;
                    if (alpha <= 0) continue;
                    var local = Tune(p.Item1, p.Item2, p.Item3, item.Settings, x, y, width, height);
                    p = (Clamp(p.Item1 * (1 - alpha) + local.R * alpha), Clamp(p.Item2 * (1 - alpha) + local.G * alpha), Clamp(p.Item3 * (1 - alpha) + local.B * alpha));
                }
                bytes[i + 2] = p.Item1; bytes[i + 1] = p.Item2; bytes[i] = p.Item3;
            }
        });
        if (globalSettings.HasDetailAdjustments)
            ApplyDetailAdjustments(bytes, width, height, globalSettings, cancellationToken);
    }

    private static (byte R, byte G, byte B) Tune(byte r0, byte g0, byte b0, TuneSettings a, int x, int y, int width, int height)
    {
        double r = r0 * a.ExposureScale;
        double g = g0 * a.ExposureScale;
        double b = b0 * a.ExposureScale;
        var lum = (r * .2126 + g * .7152 + b * .0722) / 255;
        var sh = (1 - lum) * (1 - lum); var hi = lum * lum;
        var toneDelta = a.Shadows * sh - a.Highlights * hi * .95 + a.Whites * hi * .38 + a.Blacks * (1 - lum) * .22;
        r += toneDelta; g += toneDelta; b += toneDelta;
        r = a.ContrastFactor * (r - 128) + 128;
        g = a.ContrastFactor * (g - 128) + 128;
        b = a.ContrastFactor * (b - 128) + 128;
        r += a.RedShift; g += a.GreenShift; b += a.BlueShift;
        if (a.Dehaze != 0)
        {
            r = 128 + (r - 128) * a.DehazeFactor;
            g = 128 + (g - 128) * a.DehazeFactor;
            b = 128 + (b - 128) * a.DehazeFactor;
        }
        var l = .2126 * r + .7152 * g + .0722 * b;
        if (a.ShadowTint != 0)
        {
            var shadowWeight = (1 - Math.Clamp(l / 255, 0, 1));
            shadowWeight *= shadowWeight;
            var tint = a.ShadowTint * shadowWeight * .24;
            r += tint; g -= tint * 2; b += tint;
        }
        if (a.HasHslChanges)
            ApplyHslAdjustments(ref r, ref g, ref b, a);
        if (a.Vignette != 0)
        {
            var nx = (x + .5) / width * 2 - 1;
            var ny = (y + .5) / height * 2 - 1;
            var edge = Math.Clamp((nx * nx + ny * ny - .18) / .82, 0, 1);
            var factor = 1 - a.Vignette / 100 * edge * .55;
            r *= factor; g *= factor; b *= factor;
        }
        if (a.Glow > 0)
        {
            l = .2126 * r + .7152 * g + .0722 * b;
            var bloom = Math.Max(0, l - 150) * a.Glow / 100 * .32;
            r += bloom; g += bloom; b += bloom;
        }
        if (a.Grain > 0)
        {
            var hash = unchecked((uint)(x * 73856093 ^ y * 19349663));
            hash ^= hash >> 13;
            hash *= 1274126177u;
            var noise = ((hash & 0xFFFF) / 32767.5 - 1) * a.Grain * .18;
            r += noise; g += noise; b += noise;
        }
        l = .2126 * r + .7152 * g + .0722 * b;
        return (Clamp(l + (r - l) * a.SaturationFactor), Clamp(l + (g - l) * a.SaturationFactor), Clamp(l + (b - l) * a.SaturationFactor));
    }

    private static void ApplyHslAdjustments(ref double r, ref double g, ref double b, TuneSettings settings)
    {
        var (hue, saturation, luminance) = RgbToHsl(r / 255, g / 255, b / 255);
        var hueShift = 0d;
        var saturationShift = settings.Vibrance / 100 * (1 - saturation) * .75;
        var luminanceShift = 0d;
        for (var i = 0; i < settings.ColorMixer.Length; i++)
        {
            var adjustment = settings.ColorMixer[i];
            if (adjustment.IsIdentity) continue;
            var weight = HueWeight(hue, ColorMixerHueCenters[i], ColorMixerHueRadii[i]);
            hueShift += adjustment.Hue * .6 * weight;
            saturationShift += adjustment.Saturation / 100 * weight;
            luminanceShift += adjustment.Luminance / 200 * weight;
        }

        var redWeight = HueWeight(hue, 0, 78);
        var greenWeight = HueWeight(hue, 120, 78);
        var blueWeight = HueWeight(hue, 240, 78);
        hueShift += (settings.RedPrimaryHue * redWeight + settings.GreenPrimaryHue * greenWeight + settings.BluePrimaryHue * blueWeight) * .35;
        saturationShift += (settings.RedPrimarySaturation * redWeight + settings.GreenPrimarySaturation * greenWeight + settings.BluePrimarySaturation * blueWeight) / 100;
        hue = (hue + hueShift) % 360;
        if (hue < 0) hue += 360;
        saturation = Math.Clamp(saturation + saturationShift, 0, 1);
        luminance = Math.Clamp(luminance + luminanceShift, 0, 1);
        HslToRgb(hue, saturation, luminance, out r, out g, out b);
    }

    private static double HueWeight(double hue, double center, double radius)
    {
        var distance = Math.Abs(hue - center);
        distance = Math.Min(distance, 360 - distance);
        return Math.Clamp(1 - distance / radius, 0, 1);
    }

    private static (double Hue, double Saturation, double Luminance) RgbToHsl(double r, double g, double b)
    {
        r = Math.Clamp(r, 0, 1); g = Math.Clamp(g, 0, 1); b = Math.Clamp(b, 0, 1);
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        var luminance = (max + min) / 2;
        if (delta == 0) return (0, 0, luminance);

        var saturation = delta / (1 - Math.Abs(2 * luminance - 1));
        double hue;
        if (max == r) hue = 60 * (((g - b) / delta) % 6);
        else if (max == g) hue = 60 * ((b - r) / delta + 2);
        else hue = 60 * ((r - g) / delta + 4);
        if (hue < 0) hue += 360;
        return (hue, saturation, luminance);
    }

    private static void HslToRgb(double hue, double saturation, double luminance, out double r, out double g, out double b)
    {
        var chroma = (1 - Math.Abs(2 * luminance - 1)) * saturation;
        var x = chroma * (1 - Math.Abs(hue / 60 % 2 - 1));
        var m = luminance - chroma / 2;
        (double R, double G, double B) channels = hue switch
        {
            < 60 => (chroma, x, 0d),
            < 120 => (x, chroma, 0d),
            < 180 => (0d, chroma, x),
            < 240 => (0d, x, chroma),
            < 300 => (x, 0d, chroma),
            _ => (chroma, 0d, x)
        };
        (r, g, b) = channels;
        r = (r + m) * 255; g = (g + m) * 255; b = (b + m) * 255;
    }

    private static void ApplyDetailAdjustments(byte[] pixels, int width, int height, TuneSettings settings, CancellationToken cancellationToken)
    {
        var source = (byte[])pixels.Clone();
        var options = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1)
        };
        var luminanceReduction = settings.LuminanceNoiseReduction / 100 * .85;
        var colorReduction = settings.ColorNoiseReduction / 100 * .85;
        Parallel.For(0, height, options, y =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < width; x++)
            {
                var sumR = 0; var sumG = 0; var sumB = 0;
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var sx = Math.Clamp(x + dx, 0, width - 1);
                    var sy = Math.Clamp(y + dy, 0, height - 1);
                    var p = (sy * width + sx) * 4;
                    sumR += source[p + 2]; sumG += source[p + 1]; sumB += source[p];
                }
                var index = (y * width + x) * 4;
                var r = (double)source[index + 2]; var g = (double)source[index + 1]; var b = (double)source[index];
                var averageR = sumR / 9d; var averageG = sumG / 9d; var averageB = sumB / 9d;
                var luminance = .2126 * r + .7152 * g + .0722 * b;
                var averageLuminance = .2126 * averageR + .7152 * averageG + .0722 * averageB;
                r += (averageLuminance - luminance) * luminanceReduction
                    + (averageR - averageLuminance - (r - luminance)) * colorReduction;
                g += (averageLuminance - luminance) * luminanceReduction
                    + (averageG - averageLuminance - (g - luminance)) * colorReduction;
                b += (averageLuminance - luminance) * luminanceReduction
                    + (averageB - averageLuminance - (b - luminance)) * colorReduction;

                var midtoneWeight = 1 - Math.Abs(luminance / 255 - .5) * 2;
                var highPass = settings.Sharpening / 100 * 1.15
                    + settings.Texture / 100 * .55
                    + settings.Clarity / 100 * Math.Clamp(midtoneWeight, 0, 1);
                r += (source[index + 2] - averageR) * highPass;
                g += (source[index + 1] - averageG) * highPass;
                b += (source[index] - averageB) * highPass;
                pixels[index + 2] = Clamp(r); pixels[index + 1] = Clamp(g); pixels[index] = Clamp(b);
            }
        });
    }

    private static byte Clamp(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
    private static BitmapSource ToBgra(BitmapSource bitmap) { var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0); converted.Freeze(); return converted; }
    private static BitmapSource CreateBitmap(int width, int height, byte[] bytes)
    {
        var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        bitmap.WritePixels(new Int32Rect(0, 0, width, height), bytes, width * 4, 0); bitmap.Freeze(); return bitmap;
    }

    private static byte[] EncodePng(byte[] bytes, int width, int height, PixelFormat format)
    {
        var stride = format == PixelFormats.Gray8 ? width : width * 4;
        var bitmap = BitmapSource.Create(width, height, 96, 96, format, null, bytes, stride);
        bitmap.Freeze();
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream(); encoder.Save(stream); return stream.ToArray();
    }

    private static byte[] DecodePng(byte[] encoded, int expectedWidth, int expectedHeight, PixelFormat format)
    {
        using var stream = new MemoryStream(encoded);
        var decoded = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        var converted = new FormatConvertedBitmap(decoded, format, null, 0); converted.Freeze();
        if (converted.PixelWidth != expectedWidth || converted.PixelHeight != expectedHeight) throw new InvalidDataException("The saved removal patch has unexpected dimensions.");
        var stride = format == PixelFormats.Gray8 ? expectedWidth : expectedWidth * 4;
        var bytes = new byte[stride * expectedHeight]; converted.CopyPixels(bytes, stride, 0); return bytes;
    }

    private void RenderMaskOverlay()
    {
        if (_activeMask is null || !_isOverPhoto || !BrushButton.Content!.ToString()!.EndsWith("on", StringComparison.OrdinalIgnoreCase)) { MaskOverlay.Source = null; return; }
        var pixels = new byte[_activeMask.Width * _activeMask.Height * 4];
        for (var i = 0; i < _activeMask.Alpha.Length; i++) { pixels[i * 4] = 72; pixels[i * 4 + 1] = 48; pixels[i * 4 + 2] = 255; pixels[i * 4 + 3] = (byte)(_activeMask.Alpha[i] * .43); }
        BitmapSource maskBitmap = CreateBitmap(_activeMask.Width, _activeMask.Height, pixels);
        if (Math.Abs(_rotation) > .001) maskBitmap = RotateBitmap(maskBitmap, _rotation);
        MaskOverlay.Source = ApplyCrop(maskBitmap);
    }

    private void RenderSkyOverlay()
    {
        if (!_isOverPhoto || _previewBase is null || _skySelectionMask is null || _skySelectionMask.Length != _previewBase.PixelWidth * _previewBase.PixelHeight)
        {
            SkySelectionOverlay.Source = null;
            return;
        }

        var pixels = new byte[_skySelectionMask.Length * 4];
        for (var i = 0; i < _skySelectionMask.Length; i++)
        {
            if (_skySelectionMask[i] == 0) continue;
            var pixel = i * 4;
            pixels[pixel] = 255;
            pixels[pixel + 1] = 220;
            pixels[pixel + 2] = 24;
            pixels[pixel + 3] = 96;
        }
        BitmapSource overlay = CreateBitmap(_previewBase.PixelWidth, _previewBase.PixelHeight, pixels);
        if (Math.Abs(_rotation) > .001) overlay = RotateBitmap(overlay, _rotation);
        SkySelectionOverlay.Source = ApplyCrop(overlay);
    }

    private void RenderPersonOverlay()
    {
        if (_previewBase is null || _people.Count == 0) { PersonOverlay.Source = null; return; }
        var width = _previewBase.PixelWidth; var height = _previewBase.PixelHeight;
        var pixels = new byte[width * height * 4];
        foreach (var person in _people)
        {
            for (var i = 0; i < person.Mask.Length; i++)
            {
                if (person.Mask[i] == 0) continue;
                var p = i * 4;
                // Selected masks are red; unchecked detections stay visible in amber for review.
                pixels[p] = person.Selected ? (byte)52 : (byte)0;
                pixels[p + 1] = person.Selected ? (byte)64 : (byte)170;
                pixels[p + 2] = 255;
                pixels[p + 3] = 78;
            }
        }
        BitmapSource overlay = CreateBitmap(width, height, pixels);
        if (Math.Abs(_rotation) > .001) overlay = RotateBitmap(overlay, _rotation);
        PersonOverlay.Source = ApplyCrop(overlay);
    }

    private async void FindPeople_Click(object sender, RoutedEventArgs e)
    {
        if (_previewPixels is null || _previewBase is null) return;
        FindPeopleButton.IsEnabled = false; RemovePeopleButton.IsEnabled = false;
        PeopleStatus.Text = "Finding people locally…";
        StatusText.Text = "Person segmentation is running on this PC.";
        try
        {
            var pixels = (byte[])_previewPixels.Clone(); var width = _previewBase.PixelWidth; var height = _previewBase.PixelHeight;
            var people = await Task.Run(() => DetectPeople(pixels, width, height));
            _people.Clear();
            for (var i = 0; i < people.Count; i++) _people.Add(new PersonCandidate(i + 1, width, height, people[i].Mask, people[i].Score));
            PeopleStatus.Text = people.Count == 0
                ? "No people were found. You can retry, or use a brush mask to mark a person manually."
                : $"Found {people.Count} person mask(s). Red is selected; untick any false detections before removing.";
            StatusText.Text = people.Count == 0 ? "No people detected." : $"Found {people.Count} person mask(s). Review before removal.";
            RenderPersonOverlay();
        }
        catch (Exception ex)
        {
            PeopleStatus.Text = "Person detection could not run. Check the model files in the app folder.";
            StatusText.Text = $"Person detection failed: {ex.Message}";
        }
        finally { FindPeopleButton.IsEnabled = _source is not null; RemovePeopleButton.IsEnabled = _source is not null; }
    }

    private async void AutoSubjectMask_Click(object sender, RoutedEventArgs e)
    {
        if (_previewPixels is null || _previewBase is null) return;
        AutoSubjectMaskButton.IsEnabled = false;
        try
        {
            if (_people.Count == 0)
            {
                var pixels = (byte[])_previewPixels.Clone();
                var width = _previewBase.PixelWidth;
                var height = _previewBase.PixelHeight;
                var people = await Task.Run(() => DetectPeople(pixels, width, height));
                _people.Clear();
                for (var i = 0; i < people.Count; i++) _people.Add(new PersonCandidate(i + 1, width, height, people[i].Mask, people[i].Score));
            }

            var selected = _people.Where(person => person.Selected).ToList();
            if (selected.Count == 0)
            {
                PeopleStatus.Text = "Select at least one detected person before creating an automatic subject mask.";
                StatusText.Text = "No person detection selected for automatic subject masking.";
                return;
            }

            var created = 0;
            foreach (var person in selected)
            {
                var mask = NewMask($"Subject {created + 1}");
                var alpha = mask.Alpha;
                for (var i = 0; i < person.Mask.Length; i++)
                {
                    if (person.Mask[i] != 0) alpha[i] = 255;
                }
                mask.Alpha = alpha;
                created++;
            }

            _activeMask = _masks.LastOrDefault();
            BrushButton.Content = "Brush mask: on";
            RefreshMaskList();
            RenderPreview();
            RenderMaskOverlay();
            PushHistory();
            PeopleStatus.Text = $"Created {created} subject mask(s) from the selected detections.";
            StatusText.Text = $"Created {created} automatic subject mask(s).";
        }
        catch (Exception ex)
        {
            PeopleStatus.Text = "Automatic subject masking could not run. Try again or paint a mask manually.";
            StatusText.Text = $"Subject masking failed: {ex.Message}";
        }
        finally
        {
            AutoSubjectMaskButton.IsEnabled = _source is not null;
        }
    }

    private async void RemovePeople_Click(object sender, RoutedEventArgs e)
    {
        var selected = _people.Where(person => person.Selected).ToList();
        if (_previewPixels is null || _previewBase is null || selected.Count == 0)
        {
            PeopleStatus.Text = "Find people and select at least one mask first.";
            return;
        }
        FindPeopleButton.IsEnabled = false; RemovePeopleButton.IsEnabled = false;
        PeopleStatus.Text = "Removing selected people locally. Larger masks can take a little while…";
        StatusText.Text = "AI inpainting is running locally; your source photo is unchanged.";
        try
        {
            var pixels = (byte[])_previewPixels.Clone(); var width = _previewBase.PixelWidth; var height = _previewBase.PixelHeight;
            var seedPixels = (byte[])pixels.Clone();
            var existing = _inpaintPatches.ToList();
            var newPatches = await Task.Run(() =>
            {
                List<InpaintPatch> Run(bool cpuOnly)
                {
                    var work = (byte[])seedPixels.Clone();
                    ApplyInpaintPatches(work, width, height, existing);
                    using var lama = CreateOnnxSession("lama_fp32.onnx", cpuOnly);
                    var results = new List<InpaintPatch>();
                    foreach (var person in selected)
                    {
                        var patch = InpaintPerson(work, width, height, person.Mask, lama);
                        if (patch is null) continue;
                        results.Add(patch);
                        ApplyInpaintPatches(work, width, height, [patch]);
                    }
                    return results;
                }
                try { return Run(false); }
                catch { return Run(true); }
            });
            if (newPatches.Count == 0)
            {
                PeopleStatus.Text = "No usable person mask was produced. Nothing changed.";
                return;
            }
            _inpaintPatches.AddRange(newPatches);
            foreach (var person in selected) _people.Remove(person);
            RenderPreview(); PushHistory();
            PeopleStatus.Text = $"Removed {newPatches.Count} selected person mask(s). Review the fill; Undo restores the previous image.";
            StatusText.Text = "Person removal completed locally. The original photo remains untouched.";
        }
        catch (Exception ex)
        {
            PeopleStatus.Text = "Removal failed; no new removal was applied.";
            StatusText.Text = $"Person removal failed: {ex.Message}";
        }
        finally { FindPeopleButton.IsEnabled = _source is not null; RemovePeopleButton.IsEnabled = _source is not null; RenderPersonOverlay(); }
    }

    private void SelectAllPeople_Click(object sender, RoutedEventArgs e) { foreach (var person in _people) person.Selected = true; RenderPersonOverlay(); }
    private void SelectNonePeople_Click(object sender, RoutedEventArgs e) { foreach (var person in _people) person.Selected = false; RenderPersonOverlay(); }

    private static InferenceSession CreateOnnxSession(string modelName, bool cpuOnly = false)
    {
        var modelPath = Path.Combine(AppContext.BaseDirectory, "AIModels", modelName);
        if (!File.Exists(modelPath)) throw new FileNotFoundException($"AI model is missing: {modelPath}");
        if (cpuOnly)
        {
            var cpuOnlyOptions = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
            return new InferenceSession(modelPath, cpuOnlyOptions);
        }
        try
        {
            var gpu = new SessionOptions();
            gpu.AppendExecutionProvider_DML(0);
            gpu.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
            return new InferenceSession(modelPath, gpu);
        }
        catch
        {
            var cpu = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
            return new InferenceSession(modelPath, cpu);
        }
    }

    private static List<(byte[] Mask, double Score)> DetectPeople(byte[] bgra, int width, int height)
    {
        try
        {
            using var session = CreateOnnxSession("rtmdet-ins_s_640x640.onnx");
            return DetectPeople(bgra, width, height, session);
        }
        catch
        {
            using var cpuSession = CreateOnnxSession("rtmdet-ins_s_640x640.onnx", true);
            return DetectPeople(bgra, width, height, cpuSession);
        }
    }

    private static List<(byte[] Mask, double Score)> DetectPeople(byte[] bgra, int width, int height, InferenceSession session)
    {
        const int size = 640;
        var scale = Math.Min(size / (double)width, size / (double)height);
        var resizedWidth = Math.Clamp((int)Math.Round(width * scale), 1, size);
        var resizedHeight = Math.Clamp((int)Math.Round(height * scale), 1, size);
        var tensor = new DenseTensor<float>([1, 3, size, size]);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var p = (y * size + x) * 4;
            var b = 114f; var g = 114f; var r = 114f;
            if (x < resizedWidth && y < resizedHeight)
            {
                var sx = Math.Clamp((int)((x + .5) / scale), 0, width - 1);
                var sy = Math.Clamp((int)((y + .5) / scale), 0, height - 1);
                p = (sy * width + sx) * 4;
                b = bgra[p]; g = bgra[p + 1]; r = bgra[p + 2];
            }
            tensor[0, 0, y, x] = (b - 103.53f) / 57.375f;
            tensor[0, 1, y, x] = (g - 116.28f) / 57.12f;
            tensor[0, 2, y, x] = (r - 123.675f) / 58.395f;
        }
        var inputName = session.InputMetadata.Keys.First();
        using var outputs = session.Run([NamedOnnxValue.CreateFromTensor(inputName, tensor)]);
        var dets = outputs.First(output => output.Name == "dets").AsTensor<float>();
        var labels = outputs.First(output => output.Name == "labels").AsTensor<long>();
        var masks = outputs.First(output => output.Name == "masks").AsTensor<float>();
        var candidates = new List<(byte[] Mask, double Score)>();
        var count = dets.Dimensions[^2];
        for (var personIndex = 0; personIndex < count; personIndex++)
        {
            var label = labels.Dimensions.Length == 1 ? labels[personIndex] : labels[0, personIndex];
            if (label != 0) continue;
            var score = dets[0, personIndex, 4];
            if (score < .25f) continue;
            var mask = new byte[width * height]; var area = 0;
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var mx = Math.Clamp((int)((x + .5) * scale), 0, resizedWidth - 1);
                var my = Math.Clamp((int)((y + .5) * scale), 0, resizedHeight - 1);
                var maskValue = masks.Dimensions.Length == 4 ? masks[0, personIndex, my, mx] : masks[personIndex, my, mx];
                if (maskValue <= .5f) continue;
                mask[y * width + x] = 255; area++;
            }
            if (area < Math.Max(36, width * height / 250000)) continue;
            var overlap = candidates.Any(previous => MaskOverlapFraction(mask, previous.Mask) > .85);
            if (!overlap) candidates.Add((mask, score));
        }
        return candidates.OrderByDescending(person => person.Score).Take(30).ToList();
    }

    private static double MaskOverlapFraction(byte[] a, byte[] b)
    {
        var intersection = 0; var smaller = 0;
        for (var i = 0; i < a.Length; i++) { if (a[i] > 0 && b[i] > 0) intersection++; if (a[i] > 0 || b[i] > 0) smaller++; }
        // True duplicates have near-identical silhouette; use IoU here to avoid suppressing overlapping people.
        var union = smaller;
        return intersection / (double)Math.Max(1, union);
    }

    private static InpaintPatch? InpaintPerson(byte[] bgra, int width, int height, byte[] personMask, InferenceSession lama)
    {
        var minX = width; var minY = height; var maxX = -1; var maxY = -1;
        for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
        {
            if (personMask[y * width + x] == 0) continue;
            minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
        }
        if (maxX < minX || maxY < minY) return null;
        const int size = 512;
        var subjectSide = Math.Max(maxX - minX + 1, maxY - minY + 1);
        var side = Math.Max(72d, subjectSide * 1.65);
        var centerX = (minX + maxX + 1) / 2d; var centerY = (minY + maxY + 1) / 2d;
        var left = centerX - side / 2; var top = centerY - side / 2;
        var inputImage = new DenseTensor<float>([1, 3, size, size]);
        var rawMask = new bool[size * size];
        var inputMask = new DenseTensor<float>([1, 1, size, size]);
        for (var y = 0; y < size; y++) for (var x = 0; x < size; x++)
        {
            var sx = Math.Clamp((int)Math.Floor(left + (x + .5) * side / size), 0, width - 1);
            var sy = Math.Clamp((int)Math.Floor(top + (y + .5) * side / size), 0, height - 1);
            var src = (sy * width + sx) * 4; var index = y * size + x;
            inputImage[0, 0, y, x] = bgra[src + 2] / 255f;
            inputImage[0, 1, y, x] = bgra[src + 1] / 255f;
            inputImage[0, 2, y, x] = bgra[src] / 255f;
            var isSubject = left + (x + .5) * side / size >= 0 && left + (x + .5) * side / size < width
                && top + (y + .5) * side / size >= 0 && top + (y + .5) * side / size < height
                && personMask[sy * width + sx] > 0;
            rawMask[index] = isSubject;
        }
        const int dilation = 5;
        for (var y = 0; y < size; y++) for (var x = 0; x < size; x++)
        {
            if (rawMask[y * size + x]) { inputMask[0, 0, y, x] = 1; continue; }
            var found = false;
            for (var dy = -dilation; dy <= dilation && !found; dy++) for (var dx = -dilation; dx <= dilation; dx++)
            {
                if (dx * dx + dy * dy > dilation * dilation) continue;
                var xx = x + dx; var yy = y + dy;
                if (xx >= 0 && yy >= 0 && xx < size && yy < size && rawMask[yy * size + xx]) { found = true; break; }
            }
            if (found) inputMask[0, 0, y, x] = 1;
        }
        using var outputs = lama.Run([
            NamedOnnxValue.CreateFromTensor("image", inputImage),
            NamedOnnxValue.CreateFromTensor("mask", inputMask)
        ]);
        var output = outputs.First().AsTensor<float>();
        var result = new byte[size * size * 4]; var alpha = new byte[size * size];
        for (var y = 0; y < size; y++) for (var x = 0; x < size; x++)
        {
            var i = y * size + x; var p = i * 4;
            result[p] = Clamp(output[0, 2, y, x]); result[p + 1] = Clamp(output[0, 1, y, x]); result[p + 2] = Clamp(output[0, 0, y, x]); result[p + 3] = 255;
            if (rawMask[i]) alpha[i] = 255;
            else if (inputMask[0, 0, y, x] > 0)
            {
                var nearest = (double)dilation + 1;
                for (var dy = -dilation; dy <= dilation; dy++) for (var dx = -dilation; dx <= dilation; dx++)
                {
                    var distance = Math.Sqrt(dx * dx + dy * dy); if (distance >= nearest) continue;
                    var xx = x + dx; var yy = y + dy;
                    if (xx >= 0 && yy >= 0 && xx < size && yy < size && rawMask[yy * size + xx]) nearest = distance;
                }
                alpha[i] = (byte)Math.Clamp((int)Math.Round(255 * (1 - nearest / (dilation + 1d))), 0, 255);
            }
        }
        return new InpaintPatch(left / width, top / height, side / width, side / height, size, size, result, alpha);
    }

    private static void ApplyInpaintPatches(byte[] destination, int width, int height, IReadOnlyList<InpaintPatch> patches)
    {
        foreach (var patch in patches)
        {
            var left = patch.X * width; var top = patch.Y * height;
            var rectWidth = patch.Width * width; var rectHeight = patch.Height * height;
            if (rectWidth <= 0 || rectHeight <= 0) continue;
            var minX = Math.Max(0, (int)Math.Floor(left)); var minY = Math.Max(0, (int)Math.Floor(top));
            var maxX = Math.Min(width, (int)Math.Ceiling(left + rectWidth)); var maxY = Math.Min(height, (int)Math.Ceiling(top + rectHeight));
            for (var y = minY; y < maxY; y++) for (var x = minX; x < maxX; x++)
            {
                var px = Math.Clamp((int)((x + .5 - left) * patch.PixelWidth / rectWidth), 0, patch.PixelWidth - 1);
                var py = Math.Clamp((int)((y + .5 - top) * patch.PixelHeight / rectHeight), 0, patch.PixelHeight - 1);
                var sourceIndex = py * patch.PixelWidth + px; var alpha = patch.Alpha[sourceIndex] / 255d;
                if (alpha <= 0) continue;
                var di = (y * width + x) * 4; var si = sourceIndex * 4;
                for (var channel = 0; channel < 3; channel++) destination[di + channel] = Clamp(destination[di + channel] * (1 - alpha) + patch.Pixels[si + channel] * alpha);
            }
        }
    }

    private double RotatedWidth() => _rotatedWidth > 0 ? _rotatedWidth : _previewBase?.PixelWidth ?? 0;
    private double RotatedHeight() => _rotatedHeight > 0 ? _rotatedHeight : _previewBase?.PixelHeight ?? 0;

    private void ScanDust_Click(object sender, RoutedEventArgs e)
    {
        if (_previewBase is null) return;
        StatusText.Text = "Scanning for high-contrast small spots…";
        DustStatus.Text = "Heuristic scan running locally. Review suggestions; it can mistake real detail for dust.";

        var bgra = ToBgra(_previewBase);
        var bytes = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(bytes, bgra.PixelWidth * 4, 0);

        var (candidates, summary) = DustDetectionService.Detect(
            bytes, bgra.PixelWidth, bgra.PixelHeight, _sourceToPreview, DustStrengthSlider.Value,
            _skySelectionMask is null ? DustSkyAreaSlider.Value : 100, _skySelectionMask);
        _dustSpots.Clear();
        foreach (var candidate in candidates)
        {
            _dustSpots.Add(new DustSpot(
                candidate.X,
                candidate.Y,
                candidate.Radius,
                candidate.Score,
                candidate.CloneX,
                candidate.CloneY,
                candidate.ConfidenceTier));
        }

        var scannedArea = _skySelectionMask is null
            ? $"Scanned the top {DustSkyAreaSlider.Value:0}% with sky-focused sensitivity."
            : "Scanned only the painted sky selection.";
        UpdateDustSelectionStatus($"{summary.FormatReviewText()} {scannedArea}");
        StatusText.Text = "Dust scan complete. Review suggestions before healing.";
        RenderDustMarkers();
    }

    private void DustSpotCheck_Click(object sender, RoutedEventArgs e) => UpdateDustSelectionStatus();

    private void UpdateDustSelectionStatus(string? lead = null)
    {
        var selected = _dustSpots.Count(spot => spot.Selected);
        var high = _dustSpots.Count(spot => spot.ConfidenceTier == DustConfidenceTier.High);
        var medium = _dustSpots.Count(spot => spot.ConfidenceTier == DustConfidenceTier.Medium);
        var low = _dustSpots.Count(spot => spot.ConfidenceTier == DustConfidenceTier.Low);
        HealDustButton.Content = selected == 0 ? "Heal selected" : $"Heal selected ({selected})";

        DustStatus.Text = lead ?? (selected == 0
            ? _dustSpots.Count == 0
                ? "No dust suggestions were found. Increase sensitivity or scan a different photo area."
                : $"{_dustSpots.Count} suggestions; none selected. High: {high}, Medium: {medium}, Low: {low}. Tick spots or click Select all, then Heal selected."
            : $"{selected} of {_dustSpots.Count} suggestions selected. High: {high}, Medium: {medium}, Low: {low}. Heal selected will repair only these.");
    }

    private void SelectAllDust_Click(object sender, RoutedEventArgs e)
    {
        foreach (var spot in _dustSpots) spot.Selected = true;
        UpdateDustSelectionStatus();
        RenderDustMarkers();
    }

    private void SelectNoneDust_Click(object sender, RoutedEventArgs e)
    {
        foreach (var spot in _dustSpots) spot.Selected = false;
        UpdateDustSelectionStatus();
        RenderDustMarkers();
    }

    private void ClearDust_Click(object sender, RoutedEventArgs e)
    {
        _dustSpots.Clear();
        UpdateDustSelectionStatus("Suggestions cleared. Existing repairs and edits are unchanged.");
        RenderDustMarkers();
    }

    private void HealDust_Click(object sender, RoutedEventArgs e)
    {
        var selected = _dustSpots.Where(s => s.Selected).ToList();
        if (selected.Count == 0)
        {
            UpdateDustSelectionStatus("Nothing healed: no spots are selected. Tick spots or click Select all first.");
            StatusText.Text = "Nothing healed. Select one or more dust suggestions first.";
            return;
        }
        _repairs.AddRange(selected.Select(s => new Repair(s.X, s.Y, s.Radius, s.CloneX, s.CloneY)));
        foreach (var s in selected) _dustSpots.Remove(s);
        UpdateDustSelectionStatus($"Applied {selected.Count} spot repairs. Source photo is unchanged; use Undo to revert or Export JPEG to save the result.");
        RenderPreview(); PushHistory(); StatusText.Text = $"Applied {selected.Count} spot repairs. Undo is available; export a JPEG to keep the result.";
    }

    private static void ApplyRepairs(byte[] bytes, int width, int height, List<Repair> repairs, double sourceToPreview)
    {
        if (repairs.Count == 0) return;
        // Keep a single stable source image for the whole heal pass. Cloning the
        // full pixel buffer separately for every repair made large batches crawl.
        var original = (byte[])bytes.Clone();
        foreach (var repair in repairs)
        {
            var radius = Math.Max(2, (int)Math.Round(repair.Radius * sourceToPreview)); var tx = (int)Math.Round(repair.X * sourceToPreview); var ty = (int)Math.Round(repair.Y * sourceToPreview);
            var sx = (int)Math.Round(repair.CloneX * sourceToPreview); var sy = (int)Math.Round(repair.CloneY * sourceToPreview);
            var targetColour = GetMeanColour(original, width, height, tx, ty, radius);
            var sourceColour = GetMeanColour(original, width, height, sx, sy, radius);
            for (var y = -radius; y <= radius; y++) for (var x = -radius; x <= radius; x++)
            {
                var dist = Math.Sqrt(x * x + y * y) / radius; if (dist >= 1) continue;
                var ax = tx + x; var ay = ty + y; var bx = sx + x; var by = sy + y;
                if (ax < 0 || ay < 0 || ax >= width || ay >= height || bx < 0 || by < 0 || bx >= width || by >= height) continue;
                var alpha = dist < .7 ? 1d : Math.Clamp((1 - dist) / .3, 0, 1);
                for (var c = 0; c < 3; c++)
                {
                    var i = (ay * width + ax) * 4 + c; var j = (by * width + bx) * 4 + c;
                    var channel = c == 2 ? 0 : c == 1 ? 1 : 2;
                    var colourMatchedSource = original[j] + targetColour[channel] - sourceColour[channel];
                    bytes[i] = (byte)Math.Clamp((int)Math.Round(original[i] * (1 - alpha) + colourMatchedSource * alpha), 0, 255);
                }
            }
        }
    }

    private static double[] GetMeanColour(byte[] pixels, int width, int height, int cx, int cy, int radius)
    {
        var sums = new double[3]; var count = 0;
        for (var y = -radius * 2; y <= radius * 2; y++)
        for (var x = -radius * 2; x <= radius * 2; x++)
        {
            var distanceSquared = x * x + y * y;
            var px = cx + x; var py = cy + y;
            if (distanceSquared < radius * radius * 2 || distanceSquared > radius * radius * 4 || px < 0 || py < 0 || px >= width || py >= height) continue;
            var index = (py * width + px) * 4;
            sums[0] += pixels[index]; sums[1] += pixels[index + 1]; sums[2] += pixels[index + 2]; count++;
        }
        if (count == 0) return [0, 0, 0];
        for (var channel = 0; channel < sums.Length; channel++) sums[channel] /= count;
        return sums;
    }

    private void RenderDustMarkers()
    {
        foreach (var child in InteractionCanvas.Children.OfType<FrameworkElement>().Where(x => x.Tag as string == "dust-marker").ToList()) InteractionCanvas.Children.Remove(child);
        if (_displayBitmap is null || _previewBase is null) return;
        var scale = Math.Min(InteractionCanvas.ActualWidth / _displayBitmap.PixelWidth, InteractionCanvas.ActualHeight / _displayBitmap.PixelHeight);
        var offsetX = (InteractionCanvas.ActualWidth - _displayBitmap.PixelWidth * scale) / 2; var offsetY = (InteractionCanvas.ActualHeight - _displayBitmap.PixelHeight * scale) / 2;
        foreach (var spot in _dustSpots)
        {
            var px = spot.X * _sourceToPreview; var py = spot.Y * _sourceToPreview;
            var cx = _previewBase.PixelWidth / 2d; var cy = _previewBase.PixelHeight / 2d; var a = _rotation * Math.PI / 180;
            var rx = (px - cx) * Math.Cos(a) - (py - cy) * Math.Sin(a) + RotatedWidth() / 2;
            var ry = (px - cx) * Math.Sin(a) + (py - cy) * Math.Cos(a) + RotatedHeight() / 2;
            var crop = _crop ?? new Rect(0, 0, 1, 1); rx -= crop.X * RotatedWidth(); ry -= crop.Y * RotatedHeight();
            var radius = Math.Max(5, spot.Radius * _sourceToPreview * scale);
            var ellipse = new Ellipse { Width = radius * 2, Height = radius * 2, Stroke = spot.Selected ? Brushes.Orange : Brushes.IndianRed, StrokeThickness = 2, Tag = "dust-marker", IsHitTestVisible = false };
            Canvas.SetLeft(ellipse, offsetX + rx * scale - radius); Canvas.SetTop(ellipse, offsetY + ry * scale - radius); InteractionCanvas.Children.Add(ellipse);
        }
    }

    private void SaveRecipe_Click(object sender, RoutedEventArgs e)
    {
        if (_source is null || _sourcePath is null) return;
        var dialog = new SaveFileDialog { Title = "Save photo edit recipe", FileName = Path.GetFileNameWithoutExtension(_sourcePath) + ".photoedit.json", Filter = "Photo edit recipe|*.photoedit.json;*.json" };
        if (dialog.ShowDialog(this) != true) return;
        var masks = _masks.Select(m => new MaskRecipe(m.Id, m.Name, Convert.ToBase64String(m.Alpha), m.Adjustments)).ToList();
        var inpaint = _inpaintPatches.Select(p => new InpaintRecipe(p.X, p.Y, p.Width, p.Height, p.PixelWidth, p.PixelHeight,
            Convert.ToBase64String(EncodePng(p.Pixels, p.PixelWidth, p.PixelHeight, PixelFormats.Bgra32)),
            Convert.ToBase64String(EncodePng(p.Alpha, p.PixelWidth, p.PixelHeight, PixelFormats.Gray8)))).ToList();
        var recipe = new Recipe("local-photo-edit-recipe", _source.PixelWidth, _source.PixelHeight, _rotation, _crop, _adjustments, masks, _repairs, inpaint);
        File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(recipe, new JsonSerializerOptions { WriteIndented = true }));
        StatusText.Text = "Saved recipe. The original photo was not changed.";
    }

    private void LoadRecipe_Click(object sender, RoutedEventArgs e)
    {
        if (_source is null) return;
        var dialog = new OpenFileDialog { Title = "Load photo edit recipe", Filter = "Photo edit recipe|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var recipe = JsonSerializer.Deserialize<Recipe>(File.ReadAllText(dialog.FileName)) ?? throw new InvalidDataException("Recipe is empty.");
            if (recipe.Format != "local-photo-edit-recipe" || recipe.Width != _source.PixelWidth || recipe.Height != _source.PixelHeight) throw new InvalidDataException("This recipe does not match the opened photo.");
            _adjustments = AdjustmentKeys.ToDictionary(key => key, key => recipe.Adjustments.GetValueOrDefault(key));
            _rotation = recipe.Rotation; _crop = recipe.Crop; _repairs.Clear(); _repairs.AddRange(recipe.Repairs);
            _inpaintPatches.Clear();
            foreach (var saved in recipe.Inpaint ?? [])
                _inpaintPatches.Add(new InpaintPatch(saved.X, saved.Y, saved.Width, saved.Height, saved.PixelWidth, saved.PixelHeight,
                    DecodePng(Convert.FromBase64String(saved.PixelsPng), saved.PixelWidth, saved.PixelHeight, PixelFormats.Bgra32),
                    DecodePng(Convert.FromBase64String(saved.AlphaPng), saved.PixelWidth, saved.PixelHeight, PixelFormats.Gray8)));
            _masks.Clear();
            foreach (var saved in recipe.Masks)
            {
                var mask = NewMask(saved.Name); mask.Id = saved.Id; mask.Alpha = Convert.FromBase64String(saved.Alpha);
                mask.Adjustments = MaskAdjustmentKeys.ToDictionary(key => key, key => saved.Adjustments.GetValueOrDefault(key));
            }
            _activeMask = _masks.FirstOrDefault(); RefreshMaskList();
        foreach (var control in FindVisualChildren<Slider>(this))
        {
            if (control.Tag is string key && _adjustments.TryGetValue(key, out var value)) control.Value = value;
            else if (control.Tag is string maskKey && maskKey.StartsWith("mask:", StringComparison.Ordinal) && _activeMask is not null) control.Value = _activeMask.Adjustments.GetValueOrDefault(maskKey[5..]);
        }
            RotationSlider.Value = _rotation; RenderPreview(); PushHistory(); StatusText.Text = "Loaded edit recipe.";
        }
        catch (Exception ex) { StatusText.Text = $"Could not load recipe: {ex.Message}"; }
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i); if (child is T typed) yield return typed;
            foreach (var descendant in FindVisualChildren<T>(child)) yield return descendant;
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_source is null || _sourcePath is null) return;
        var dialog = new SaveFileDialog { Title = "Export edited JPEG", FileName = Path.GetFileNameWithoutExtension(_sourcePath) + "-edit.jpg", Filter = "JPEG image|*.jpg" };
        if (dialog.ShowDialog(this) != true) return;
        var rendered = ApplyAdjustments(_source, _adjustments, _masks, _repairs, _inpaintPatches, 1);
        if (Math.Abs(_rotation) > .001) rendered = RotateBitmap(rendered, _rotation);
        rendered = ApplyCrop(rendered);
        var encoder = new JpegBitmapEncoder { QualityLevel = 94 }; encoder.Frames.Add(BitmapFrame.Create(rendered)); using var file = File.Create(dialog.FileName); encoder.Save(file);
        StatusText.Text = "Exported a JPEG copy; the source photo remains unchanged.";
    }

    private void ResetEdits_Click(object sender, RoutedEventArgs e)
    {
        _adjustments = AdjustmentKeys.ToDictionary(k => k, _ => 0d); _rotation = 0; _crop = null; _repairs.Clear(); _inpaintPatches.Clear(); _people.Clear(); PersonOverlay.Source = null;
        foreach (var mask in _masks) { Array.Clear(mask.Alpha); mask.Adjustments = MaskAdjustmentKeys.ToDictionary(k => k, _ => 0d); }
        foreach (var slider in FindVisualChildren<Slider>(this))
            if (slider.Tag is string key && (_adjustments.ContainsKey(key) || key.StartsWith("mask:", StringComparison.Ordinal))) slider.Value = 0;
        RotationSlider.Value = 0; RenderPreview(); PushHistory(); StatusText.Text = "Edits reset. The source file is unchanged.";
    }

    private void Undo_Click(object sender, RoutedEventArgs e) { if (_historyIndex <= 0) return; _historyIndex--; RestoreSnapshot(_history[_historyIndex]); }
    private void Redo_Click(object sender, RoutedEventArgs e) { if (_historyIndex >= _history.Count - 1) return; _historyIndex++; RestoreSnapshot(_history[_historyIndex]); }

    private void PushHistory()
    {
        if (_source is null) return;
        if (_historyIndex < _history.Count - 1) _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
        var snap = new EditorSnapshot(_rotation, _crop, new(_adjustments), _masks.Select(m => (m.Id, m.Name, (byte[])m.Alpha.Clone(), new Dictionary<string, double>(m.Adjustments))).ToList(), new(_repairs), new(_inpaintPatches));
        _history.Add(snap); if (_history.Count > 30) _history.RemoveAt(0); _historyIndex = _history.Count - 1;
    }

    private void RestoreSnapshot(EditorSnapshot snap)
    {
        _rotation = snap.Rotation; _crop = snap.Crop; _adjustments = new(snap.Adjustments); _repairs.Clear(); _repairs.AddRange(snap.Repairs); _inpaintPatches.Clear(); _inpaintPatches.AddRange(snap.Inpaint);
        _masks.Clear(); foreach (var item in snap.Masks) { var m = NewMask(item.Name); m.Id = item.Id; m.Alpha = (byte[])item.Alpha.Clone(); m.Adjustments = new(item.Adjustments); }
        _activeMask = _masks.FirstOrDefault(); RefreshMaskList();
        foreach (var slider in FindVisualChildren<Slider>(this))
        {
            if (slider.Tag is string key && _adjustments.TryGetValue(key, out var value)) slider.Value = value;
            else if (slider.Tag is string maskKey && maskKey.StartsWith("mask:", StringComparison.Ordinal) && _activeMask is not null) slider.Value = _activeMask.Adjustments.GetValueOrDefault(maskKey[5..]);
        }
        RotationSlider.Value = _rotation; RenderPreview();
        StatusText.Text = _historyIndex < 1 ? "Undo complete." : "Edit history restored.";
    }

    private void RefreshRecentFiles(string current)
    {
        _recentPaths.RemoveAll(p => string.Equals(p, current, StringComparison.OrdinalIgnoreCase));
        _recentPaths.Insert(0, current);
        if (_recentPaths.Count > 20) _recentPaths.RemoveRange(20, _recentPaths.Count - 20);
        RecentFilesPanel.ItemsSource = _recentPaths.Select(p => new RecentFileEntry(Path.GetFileName(p), p)).ToList();
        SaveRecentFiles();
    }

    private void LoadRecentFiles()
    {
        try { if (File.Exists(_recentStore)) _recentPaths.AddRange(JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_recentStore)) ?? []); } catch { }
        _recentPaths.RemoveAll(p => !File.Exists(p));
        RecentFilesPanel.ItemsSource = _recentPaths.Select(p => new RecentFileEntry(Path.GetFileName(p), p)).ToList();
    }

    private void SaveRecentFiles()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(_recentStore)!); File.WriteAllText(_recentStore, JsonSerializer.Serialize(_recentPaths)); } catch { }
    }

    private void SetEditingEnabled(bool enabled)
    {
        foreach (var control in FindVisualChildren<Slider>(this)) if (control.Tag is string key && (AdjustmentKeys.Contains(key) || key.StartsWith("mask:", StringComparison.Ordinal))) control.IsEnabled = enabled;
        foreach (var input in FindVisualChildren<TextBox>(this).Where(input => input.Tag is string)) input.IsEnabled = enabled;
        RotationSlider.IsEnabled = enabled; BrushSizeSlider.IsEnabled = enabled; DustStrengthSlider.IsEnabled = enabled;
        DustSkyAreaSlider.IsEnabled = enabled; DustSkyBrushSizeSlider.IsEnabled = enabled; ManualDustSizeSlider.IsEnabled = enabled;
        foreach (var button in new Button[] { SaveRecipeButton, LoadRecipeButton, ExportButton, ResetEditsButton, ResetAngleButton, RotateDragButton, CropButton, ResetCropButton, NewMaskButton, DeleteMaskButton, BrushButton, ClearMaskButton, ScanDustButton, SkyPaintButton, SkyEraseButton, ClearSkySelectionButton, ManualDustButton, SelectAllDustButton, SelectNoneDustButton, ClearDustButton, HealDustButton, FindPeopleButton, AutoSubjectMaskButton, RemovePeopleButton, SelectAllPeopleButton, SelectNonePeopleButton }) button.IsEnabled = enabled;
        EmptyMessage.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
    }
}
