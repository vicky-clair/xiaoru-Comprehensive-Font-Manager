using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Text;

namespace ZhiTi.App.Controls;

/// <summary>
/// 双引擎硬件加速字体预览控件：
/// - 已安装 / 已临时激活字体：通过 Win2D DirectWrite CanvasControl 渲染（支持瀑布图、竖排 CJK、OpenType 特性、基线标尺、行距调节与 192 DPI PNG 导出）。
/// - 未安装本地字体：自动切换至 WinUI 3 原生 DirectWrite 私有路径预览（避免 Win2D 不接受磁盘路径触发 0x800700A1），确保安全稳定。
/// </summary>
public sealed class FontPreviewCanvas : UserControl
{
    private readonly Grid _root;
    private readonly CanvasControl _canvas;
    private readonly ScrollViewer _uninstalledViewer;
    private readonly StackPanel _uninstalledPanel;

    private static readonly float[] WaterfallSizes = [11f, 14f, 18f, 24f, 32f, 42f, 54f];

    public static readonly DependencyProperty FontFamilySpecProperty = DependencyProperty.Register(
        nameof(FontFamilySpec), typeof(string), typeof(FontPreviewCanvas),
        new PropertyMetadata("Segoe UI", OnVisualPropertyChanged));

    public static readonly DependencyProperty PlainFamilyNameProperty = DependencyProperty.Register(
        nameof(PlainFamilyName), typeof(string), typeof(FontPreviewCanvas),
        new PropertyMetadata("Segoe UI", OnVisualPropertyChanged));

    public static readonly DependencyProperty IsInstalledOrActivatedProperty = DependencyProperty.Register(
        nameof(IsInstalledOrActivated), typeof(bool), typeof(FontPreviewCanvas),
        new PropertyMetadata(true, OnVisualPropertyChanged));

    public static readonly DependencyProperty SampleTextProperty = DependencyProperty.Register(
        nameof(SampleText), typeof(string), typeof(FontPreviewCanvas),
        new PropertyMetadata("永和九年，岁在癸丑。The quick brown fox jumps over the lazy dog. 0123456789", OnVisualPropertyChanged));

    public static readonly DependencyProperty PreviewFontSizeProperty = DependencyProperty.Register(
        nameof(PreviewFontSize), typeof(double), typeof(FontPreviewCanvas),
        new PropertyMetadata(36.0, OnVisualPropertyChanged));

    public static readonly DependencyProperty LineHeightFactorProperty = DependencyProperty.Register(
        nameof(LineHeightFactor), typeof(double), typeof(FontPreviewCanvas),
        new PropertyMetadata(1.35, OnVisualPropertyChanged));

    public static readonly DependencyProperty FontWeightValueProperty = DependencyProperty.Register(
        nameof(FontWeightValue), typeof(int), typeof(FontPreviewCanvas),
        new PropertyMetadata(400, OnVisualPropertyChanged));

    public static readonly DependencyProperty IsItalicFontProperty = DependencyProperty.Register(
        nameof(IsItalicFont), typeof(bool), typeof(FontPreviewCanvas),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty IsWaterfallModeProperty = DependencyProperty.Register(
        nameof(IsWaterfallMode), typeof(bool), typeof(FontPreviewCanvas),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty IsVerticalCjkProperty = DependencyProperty.Register(
        nameof(IsVerticalCjk), typeof(bool), typeof(FontPreviewCanvas),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty ShowMetricGuidesProperty = DependencyProperty.Register(
        nameof(ShowMetricGuides), typeof(bool), typeof(FontPreviewCanvas),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty EnableLigaturesProperty = DependencyProperty.Register(
        nameof(EnableLigatures), typeof(bool), typeof(FontPreviewCanvas),
        new PropertyMetadata(true, OnVisualPropertyChanged));

    public static readonly DependencyProperty EnableSmallCapsProperty = DependencyProperty.Register(
        nameof(EnableSmallCaps), typeof(bool), typeof(FontPreviewCanvas),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty EnableOldstyleFiguresProperty = DependencyProperty.Register(
        nameof(EnableOldstyleFigures), typeof(bool), typeof(FontPreviewCanvas),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty EnableStylisticSet01Property = DependencyProperty.Register(
        nameof(EnableStylisticSet01), typeof(bool), typeof(FontPreviewCanvas),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty TextColorProperty = DependencyProperty.Register(
        nameof(TextColor), typeof(Color), typeof(FontPreviewCanvas),
        new PropertyMetadata(Colors.Black, OnVisualPropertyChanged));

    public static readonly DependencyProperty SurfaceColorProperty = DependencyProperty.Register(
        nameof(SurfaceColor), typeof(Color), typeof(FontPreviewCanvas),
        new PropertyMetadata(Colors.White, OnVisualPropertyChanged));

    public string FontFamilySpec { get => (string)GetValue(FontFamilySpecProperty); set => SetValue(FontFamilySpecProperty, value); }
    public string PlainFamilyName { get => (string)GetValue(PlainFamilyNameProperty); set => SetValue(PlainFamilyNameProperty, value); }
    public bool IsInstalledOrActivated { get => (bool)GetValue(IsInstalledOrActivatedProperty); set => SetValue(IsInstalledOrActivatedProperty, value); }
    public string SampleText { get => (string)GetValue(SampleTextProperty); set => SetValue(SampleTextProperty, value); }
    public double PreviewFontSize { get => (double)GetValue(PreviewFontSizeProperty); set => SetValue(PreviewFontSizeProperty, value); }
    public double LineHeightFactor { get => (double)GetValue(LineHeightFactorProperty); set => SetValue(LineHeightFactorProperty, value); }
    public int FontWeightValue { get => (int)GetValue(FontWeightValueProperty); set => SetValue(FontWeightValueProperty, value); }
    public bool IsItalicFont { get => (bool)GetValue(IsItalicFontProperty); set => SetValue(IsItalicFontProperty, value); }
    public bool IsWaterfallMode { get => (bool)GetValue(IsWaterfallModeProperty); set => SetValue(IsWaterfallModeProperty, value); }
    public bool IsVerticalCjk { get => (bool)GetValue(IsVerticalCjkProperty); set => SetValue(IsVerticalCjkProperty, value); }
    public bool ShowMetricGuides { get => (bool)GetValue(ShowMetricGuidesProperty); set => SetValue(ShowMetricGuidesProperty, value); }
    public bool EnableLigatures { get => (bool)GetValue(EnableLigaturesProperty); set => SetValue(EnableLigaturesProperty, value); }
    public bool EnableSmallCaps { get => (bool)GetValue(EnableSmallCapsProperty); set => SetValue(EnableSmallCapsProperty, value); }
    public bool EnableOldstyleFigures { get => (bool)GetValue(EnableOldstyleFiguresProperty); set => SetValue(EnableOldstyleFiguresProperty, value); }
    public bool EnableStylisticSet01 { get => (bool)GetValue(EnableStylisticSet01Property); set => SetValue(EnableStylisticSet01Property, value); }
    public Color TextColor { get => (Color)GetValue(TextColorProperty); set => SetValue(TextColorProperty, value); }
    public Color SurfaceColor { get => (Color)GetValue(SurfaceColorProperty); set => SetValue(SurfaceColorProperty, value); }

    public FontPreviewCanvas()
    {
        _canvas = new CanvasControl();
        _canvas.Draw += OnCanvasDraw;

        _uninstalledPanel = new StackPanel { Padding = new Thickness(12), Spacing = 6 };
        _uninstalledViewer = new ScrollViewer
        {
            Content = _uninstalledPanel,
            Visibility = Visibility.Collapsed,
        };

        _root = new Grid();
        _root.Children.Add(_canvas);
        _root.Children.Add(_uninstalledViewer);

        Unloaded += (_, _) => _canvas.RemoveFromVisualTree();
        Content = _root;
    }

    /// <summary>将当前预览画布离屏渲染并导出为 192 DPI 高清 PNG 图像。</summary>
    public async Task ExportPngAsync(string outputPath)
    {
        float w = Math.Max(640f, (float)_canvas.ActualWidth);
        float h = Math.Max(360f, (float)_canvas.ActualHeight);
        using var target = new CanvasRenderTarget(_canvas, w, h, 192f);
        using (var ds = target.CreateDrawingSession())
        {
            RenderPreview(target, ds, w, h);
        }

        using var stream = new InMemoryRandomAccessStream();
        await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
        stream.Seek(0);
        using var netStream = stream.AsStreamForRead();
        await using var file = File.Create(outputPath);
        await netStream.CopyToAsync(file);
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctrl = (FontPreviewCanvas)d;
        ctrl.RefreshView();
    }

    /// <summary>根据字体是否已安装/已激活自动切换 Win2D 硬件画布或 WinUI 私有路径直览引擎。</summary>
    private void RefreshView()
    {
        bool useWin2D = IsInstalledOrActivated && !ContainsRawFilePath(FontFamilySpec);
        _canvas.Visibility = useWin2D ? Visibility.Visible : Visibility.Collapsed;
        _uninstalledViewer.Visibility = useWin2D ? Visibility.Collapsed : Visibility.Visible;

        if (useWin2D)
        {
            _canvas.Invalidate();
        }
        else
        {
            RebuildUninstalledPreview();
        }
    }

    private void RebuildUninstalledPreview()
    {
        _uninstalledViewer.Background = new SolidColorBrush(SurfaceColor);
        _uninstalledPanel.Children.Clear();

        var fgBrush = new SolidColorBrush(TextColor);
        var mutedBrush = new SolidColorBrush(Color.FromArgb(160, TextColor.R, TextColor.G, TextColor.B));
        string text = string.IsNullOrEmpty(SampleText) ? "Xiaoru Comprehensive Font Manager 字体预览" : SampleText;

        FontFamily ff;
        try
        {
            ff = new FontFamily(string.IsNullOrWhiteSpace(FontFamilySpec) ? "Segoe UI" : FontFamilySpec);
        }
        catch
        {
            ff = new FontFamily("Segoe UI");
        }

        var weight = new FontWeight { Weight = (ushort)Math.Clamp(FontWeightValue, 100, 999) };
        var style = IsItalicFont ? FontStyle.Italic : FontStyle.Normal;

        _uninstalledPanel.Children.Add(new TextBlock
        {
            Text = "未安装字体直接预览模式（点击上方“激活”即可启用 Win2D 基线标尺、竖排与 OpenType 特性）",
            FontSize = 11,
            Foreground = mutedBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        });

        if (IsWaterfallMode)
        {
            foreach (float sz in WaterfallSizes)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                row.Children.Add(new TextBlock
                {
                    Text = $"{sz:0}pt",
                    Width = 38,
                    FontSize = 11,
                    Foreground = mutedBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                row.Children.Add(new TextBlock
                {
                    Text = text,
                    FontFamily = ff,
                    FontSize = sz,
                    FontWeight = weight,
                    FontStyle = style,
                    Foreground = fgBrush,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxLines = 1,
                });
                _uninstalledPanel.Children.Add(row);
            }
        }
        else
        {
            double size = Math.Clamp(PreviewFontSize, 10.0, 140.0);
            _uninstalledPanel.Children.Add(new TextBlock
            {
                Text = text,
                FontFamily = ff,
                FontSize = size,
                LineHeight = size * Math.Clamp(LineHeightFactor, 1.0, 2.2),
                FontWeight = weight,
                FontStyle = style,
                Foreground = fgBrush,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            });
        }
    }

    private static bool ContainsRawFilePath(string? spec) =>
        !string.IsNullOrEmpty(spec) && spec.Contains('#');

    private string GetSafeWin2DFamilyName()
    {
        if (!string.IsNullOrWhiteSpace(PlainFamilyName) && !PlainFamilyName.Contains('#'))
            return PlainFamilyName;

        if (!string.IsNullOrWhiteSpace(FontFamilySpec))
        {
            int hash = FontFamilySpec.IndexOf('#');
            if (hash >= 0 && hash + 1 < FontFamilySpec.Length)
                return FontFamilySpec[(hash + 1)..];
            if (hash < 0)
                return FontFamilySpec;
        }
        return "Segoe UI";
    }

    private void OnCanvasDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        try
        {
            RenderPreview(sender, args.DrawingSession, (float)sender.ActualWidth, (float)sender.ActualHeight);
        }
        catch
        {
            // Never let a single font rendering glitch crash the WinUI 3 app
            args.DrawingSession.Clear(SurfaceColor);
        }
    }

    private void RenderPreview(ICanvasResourceCreator creator, CanvasDrawingSession ds, float actualWidth, float actualHeight)
    {
        ds.Clear(SurfaceColor);

        float width = Math.Max(60f, actualWidth - 24f);
        float height = Math.Max(60f, actualHeight - 24f);
        string text = string.IsNullOrEmpty(SampleText) ? "Xiaoru Comprehensive Font Manager 字体预览" : SampleText;
        string family = GetSafeWin2DFamilyName();
        ushort weight = (ushort)Math.Clamp(FontWeightValue, 100, 999);
        var style = IsItalicFont ? FontStyle.Italic : FontStyle.Normal;

        using var typography = new CanvasTypography();
        typography.AddFeature(CanvasTypographyFeatureName.StandardLigatures, EnableLigatures ? 1u : 0u);
        typography.AddFeature(CanvasTypographyFeatureName.SmallCapitals, EnableSmallCaps ? 1u : 0u);
        typography.AddFeature(CanvasTypographyFeatureName.OldStyleFigures, EnableOldstyleFigures ? 1u : 0u);
        typography.AddFeature(CanvasTypographyFeatureName.StylisticSet1, EnableStylisticSet01 ? 1u : 0u);

        if (IsWaterfallMode)
        {
            using var labelFmt = new CanvasTextFormat { FontFamily = "Consolas", FontSize = 11f };
            float y = 12f;
            var labelColor = Color.FromArgb(160, TextColor.R, TextColor.G, TextColor.B);

            foreach (float sz in WaterfallSizes)
            {
                if (y > height + 12f) break;

                ds.DrawText($"{sz:0}pt", 12f, y + sz * 0.25f, labelColor, labelFmt);

                using var layout = CreateLayoutSafe(creator, text, family, sz, weight, style, Math.Max(40f, width - 48f), sz * 1.6f, noWrap: true, vertical: false, lineSpacing: 0);
                layout.SetTypography(0, text.Length, typography);
                ds.DrawTextLayout(layout, 54f, y, TextColor);
                y += Math.Max(sz * 1.45f, 18f);
            }
            return;
        }

        float fontSize = (float)Math.Clamp(PreviewFontSize, 8.0, 180.0);
        float lineSpacing = fontSize * (float)Math.Clamp(LineHeightFactor, 0.9, 2.5);

        using var mainLayout = CreateLayoutSafe(creator, text, family, fontSize, weight, style, width, height, noWrap: false, vertical: IsVerticalCjk, lineSpacing: lineSpacing);
        mainLayout.SetTypography(0, text.Length, typography);

        if (ShowMetricGuides && !IsVerticalCjk)
        {
            var baseColor = Color.FromArgb(130, 220, 38, 38);
            var topColor = Color.FromArgb(95, 0, 103, 192);
            var bottomColor = Color.FromArgb(95, 16, 124, 16);

            float lineTop = 12f;
            foreach (var lm in mainLayout.LineMetrics)
            {
                float baselineY = lineTop + lm.Baseline;
                float bottomY = lineTop + lm.Height;
                ds.DrawLine(8f, lineTop, actualWidth - 8f, lineTop, topColor, 0.8f);
                ds.DrawLine(8f, baselineY, actualWidth - 8f, baselineY, baseColor, 1.0f);
                ds.DrawLine(8f, bottomY, actualWidth - 8f, bottomY, bottomColor, 0.8f);
                lineTop = bottomY;
                if (lineTop > actualHeight) break;
            }
        }

        ds.DrawTextLayout(mainLayout, 12f, 12f, TextColor);
    }

    private static CanvasTextLayout CreateLayoutSafe(
        ICanvasResourceCreator creator,
        string text,
        string family,
        float fontSize,
        ushort weight,
        FontStyle style,
        float maxWidth,
        float maxHeight,
        bool noWrap,
        bool vertical,
        float lineSpacing)
    {
        CanvasTextFormat BuildFormat(string f)
        {
            var fmt = new CanvasTextFormat
            {
                FontFamily = f,
                FontSize = fontSize,
                FontWeight = new FontWeight { Weight = weight },
                FontStyle = style,
                WordWrapping = noWrap ? CanvasWordWrapping.NoWrap : CanvasWordWrapping.Wrap,
                TrimmingGranularity = noWrap ? CanvasTextTrimmingGranularity.Character : CanvasTextTrimmingGranularity.None,
                Direction = vertical
                    ? CanvasTextDirection.TopToBottomThenRightToLeft
                    : CanvasTextDirection.LeftToRightThenTopToBottom,
                VerticalGlyphOrientation = vertical
                    ? CanvasVerticalGlyphOrientation.Stacked
                    : CanvasVerticalGlyphOrientation.Default,
            };
            if (lineSpacing > 0)
            {
                fmt.LineSpacing = lineSpacing;
                fmt.LineSpacingMode = CanvasLineSpacingMode.Uniform;
            }
            return fmt;
        }

        try
        {
            using var fmt = BuildFormat(family);
            return new CanvasTextLayout(creator, text, fmt, maxWidth, maxHeight);
        }
        catch
        {
            using var fallback = BuildFormat("Segoe UI");
            return new CanvasTextLayout(creator, text, fallback, maxWidth, maxHeight);
        }
    }
}
