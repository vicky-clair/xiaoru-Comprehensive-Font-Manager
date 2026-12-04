using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using ZhiTi.Core.Models;
using ZhiTi.OpenType;

namespace ZhiTi.App.ViewModels;

/// <summary>
/// 字体列表项与检查器的数据展示 ViewModel：
/// 通过静态共享画刷与 FontFamily 缓存优化万级虚拟化列表滚动性能，并提供 Fluent 2 淡彩语义徽章属性。
/// </summary>
public sealed partial class FontFaceViewModel : ObservableObject
{
    // 根据当前浅/深色主题动态切换的 WCAG 高对比度徽章画刷（浅色深墨、深色亮粉，确保双主题均清晰锐利）
    private static bool _isDarkTheme;
    private static readonly SolidColorBrush BgInstalledLight = new(Color.FromArgb(255, 224, 245, 230));
    private static readonly SolidColorBrush FgInstalledLight = new(Color.FromArgb(255, 17, 99, 41));
    private static readonly SolidColorBrush BgInstalledDark = new(Color.FromArgb(255, 24, 58, 35));
    private static readonly SolidColorBrush FgInstalledDark = new(Color.FromArgb(255, 126, 231, 135));

    private static readonly SolidColorBrush BgActivatedLight = new(Color.FromArgb(255, 224, 239, 254));
    private static readonly SolidColorBrush FgActivatedLight = new(Color.FromArgb(255, 5, 80, 174));
    private static readonly SolidColorBrush BgActivatedDark = new(Color.FromArgb(255, 25, 52, 82));
    private static readonly SolidColorBrush FgActivatedDark = new(Color.FromArgb(255, 121, 192, 255));

    private static readonly SolidColorBrush BgInactiveLight = new(Color.FromArgb(255, 238, 241, 246));
    private static readonly SolidColorBrush FgInactiveLight = new(Color.FromArgb(255, 71, 85, 105));
    private static readonly SolidColorBrush BgInactiveDark = new(Color.FromArgb(255, 46, 51, 61));
    private static readonly SolidColorBrush FgInactiveDark = new(Color.FromArgb(255, 176, 185, 199));

    private static readonly SolidColorBrush BgRiskHighLight = new(Color.FromArgb(255, 254, 226, 226));
    private static readonly SolidColorBrush FgRiskHighLight = new(Color.FromArgb(255, 185, 28, 28));
    private static readonly SolidColorBrush BgRiskHighDark = new(Color.FromArgb(255, 68, 28, 32));
    private static readonly SolidColorBrush FgRiskHighDark = new(Color.FromArgb(255, 255, 161, 152));

    private static readonly SolidColorBrush BgRiskMediumLight = new(Color.FromArgb(255, 254, 243, 199));
    private static readonly SolidColorBrush FgRiskMediumLight = new(Color.FromArgb(255, 146, 64, 14));
    private static readonly SolidColorBrush BgRiskMediumDark = new(Color.FromArgb(255, 64, 48, 18));
    private static readonly SolidColorBrush FgRiskMediumDark = new(Color.FromArgb(255, 242, 204, 96));

    private static readonly SolidColorBrush BgRiskLicensedLight = new(Color.FromArgb(255, 224, 242, 254));
    private static readonly SolidColorBrush FgRiskLicensedLight = new(Color.FromArgb(255, 3, 105, 161));
    private static readonly SolidColorBrush BgRiskLicensedDark = new(Color.FromArgb(255, 22, 54, 84));
    private static readonly SolidColorBrush FgRiskLicensedDark = new(Color.FromArgb(255, 125, 211, 252));

    private static readonly SolidColorBrush BgRiskLowLight = new(Color.FromArgb(255, 232, 246, 236));
    private static readonly SolidColorBrush FgRiskLowLight = new(Color.FromArgb(255, 22, 101, 52));
    private static readonly SolidColorBrush BgRiskLowDark = new(Color.FromArgb(255, 24, 54, 36));
    private static readonly SolidColorBrush FgRiskLowDark = new(Color.FromArgb(255, 134, 239, 172));

    public static void SetGlobalDarkMode(bool isDark) => _isDarkTheme = isDark;

    public void RefreshThemeBindings()
    {
        OnPropertyChanged(nameof(StatusBadgeBrush));
        OnPropertyChanged(nameof(StatusBadgeForeground));
        OnPropertyChanged(nameof(RiskBadgeBrush));
        OnPropertyChanged(nameof(RiskBadgeForeground));
    }

    private FontFamily? _cachedFontFamily;

    public FontFaceRecord Model { get; }

    [ObservableProperty] public partial bool IsChecked { get; set; }
    [ObservableProperty] public partial bool IsFavorite { get; set; }
    [ObservableProperty] public partial bool AutoActivate { get; set; }
    [ObservableProperty] public partial int Rating { get; set; }
    [ObservableProperty] public partial ActivationState ActivationState { get; set; }
    [ObservableProperty] public partial InstallScope InstallScope { get; set; }
    [ObservableProperty] public partial string SampleText { get; set; }
    [ObservableProperty] public partial double PreviewSize { get; set; }

    public FontFaceViewModel(FontFaceRecord model, string sampleText, double previewSize)
    {
        Model = model;
        IsFavorite = model.IsFavorite;
        AutoActivate = model.AutoActivate;
        Rating = model.Rating;
        ActivationState = model.ActivationState;
        InstallScope = model.InstallScope;
        SampleText = sampleText;
        PreviewSize = previewSize;
    }

    public long Id => Model.Id;
    public string DisplayFamily => Model.DisplayFamily;
    public string DisplaySubfamily => Model.DisplaySubfamily;
    public string DisplayName => Model.DisplayName;
    public string FilePath => Model.FilePath;
    public string VendorName => Model.VendorName;
    public int Weight => Model.Weight;
    public bool IsItalic => Model.IsItalic;
    public bool IsVariable => Model.IsVariable;
    public bool IsColor => Model.IsColor;
    public bool IsCollection => Model.Format is FontFormat.TrueTypeCollection or FontFormat.OpenTypeCollection;
    public bool CanConvertToWoff => Model.Format is FontFormat.TrueType or FontFormat.OpenTypeCff or FontFormat.TrueTypeCollection or FontFormat.OpenTypeCollection;
    public bool IsWoff => Model.Format == FontFormat.Woff;
    public int GlyphCount => Model.GlyphCount;
    public string FormatLabel => Model.Format.ToString();
    public string FileSizeLabel => FormatBytes(Model.FileSize);
    public string FsTypeDescription => ComplianceAnalyzer.DescribeFsType(Model.FsType);
    public string Gb2312Label => $"GB2312 {Model.Gb2312Coverage:F0}%";
    public string CategoryLabel => FormatCategory(Model.Category);

    public string FontFamilySpec
    {
        get
        {
            if (ActivationState is ActivationState.InstalledMachine or ActivationState.InstalledUser)
                return Model.DisplayFamily;

            if (!string.IsNullOrEmpty(Model.FilePath) &&
                File.Exists(Model.FilePath) &&
                Model.Format is not FontFormat.Woff2 and not FontFormat.Woff)
            {
                string uriPath = Model.FilePath.Replace('\\', '/');
                string lookupFamily = !string.IsNullOrWhiteSpace(Model.EnglishFamilyName)
                    ? Model.EnglishFamilyName
                    : Model.FamilyName;
                return $"{uriPath}#{lookupFamily}";
            }

            return Model.DisplayFamily;
        }
    }

    public FontFamily WinUiFontFamily => _cachedFontFamily ??= new FontFamily(FontFamilySpec);

    public string StatusBadgeText => ActivationState switch
    {
        ActivationState.InstalledMachine => "系统已安装",
        ActivationState.InstalledUser => "用户已安装",
        ActivationState.SessionActivated => AutoActivate ? "持久激活" : "临时激活",
        _ => AutoActivate ? "待自动激活" : "未激活",
    };

    public SolidColorBrush StatusBadgeBrush => ActivationState switch
    {
        ActivationState.InstalledMachine or ActivationState.InstalledUser => _isDarkTheme ? BgInstalledDark : BgInstalledLight,
        ActivationState.SessionActivated => _isDarkTheme ? BgActivatedDark : BgActivatedLight,
        _ => _isDarkTheme ? BgInactiveDark : BgInactiveLight,
    };

    public SolidColorBrush StatusBadgeForeground => ActivationState switch
    {
        ActivationState.InstalledMachine or ActivationState.InstalledUser => _isDarkTheme ? FgInstalledDark : FgInstalledLight,
        ActivationState.SessionActivated => _isDarkTheme ? FgActivatedDark : FgActivatedLight,
        _ => _isDarkTheme ? FgInactiveDark : FgInactiveLight,
    };

    public string RiskBadgeText => Model.ComplianceRisk switch
    {
        ComplianceRisk.High => "商用高风险",
        ComplianceRisk.Medium => "受限嵌入",
        ComplianceRisk.Licensed => "已授权",
        ComplianceRisk.Low => "免费/安全",
        _ => "待评估",
    };

    public SolidColorBrush RiskBadgeBrush => Model.ComplianceRisk switch
    {
        ComplianceRisk.High => _isDarkTheme ? BgRiskHighDark : BgRiskHighLight,
        ComplianceRisk.Medium => _isDarkTheme ? BgRiskMediumDark : BgRiskMediumLight,
        ComplianceRisk.Licensed => _isDarkTheme ? BgRiskLicensedDark : BgRiskLicensedLight,
        ComplianceRisk.Low => _isDarkTheme ? BgRiskLowDark : BgRiskLowLight,
        _ => _isDarkTheme ? BgInactiveDark : BgInactiveLight,
    };

    public SolidColorBrush RiskBadgeForeground => Model.ComplianceRisk switch
    {
        ComplianceRisk.High => _isDarkTheme ? FgRiskHighDark : FgRiskHighLight,
        ComplianceRisk.Medium => _isDarkTheme ? FgRiskMediumDark : FgRiskMediumLight,
        ComplianceRisk.Licensed => _isDarkTheme ? FgRiskLicensedDark : FgRiskLicensedLight,
        ComplianceRisk.Low => _isDarkTheme ? FgRiskLowDark : FgRiskLowLight,
        _ => _isDarkTheme ? FgInactiveDark : FgInactiveLight,
    };

    public string MetaLineSummary => $"{CategoryLabel} · {FormatLabel} · {GlyphCount:N0} 字形 · {Gb2312Label}";

    public string FavoriteGlyph => IsFavorite ? "\uE735" : "\uE734";
    public string ActivateButtonLabel => ActivationState == ActivationState.SessionActivated ? "停用" : "激活";
    public bool CanUninstall => ActivationState is ActivationState.InstalledUser or ActivationState.InstalledMachine;
    public bool IsInstalledOrActivated => ActivationState is ActivationState.InstalledMachine or ActivationState.InstalledUser or ActivationState.SessionActivated;

    partial void OnActivationStateChanged(ActivationState value)
    {
        _cachedFontFamily = null;
        OnPropertyChanged(nameof(StatusBadgeText));
        OnPropertyChanged(nameof(StatusBadgeBrush));
        OnPropertyChanged(nameof(StatusBadgeForeground));
        OnPropertyChanged(nameof(ActivateButtonLabel));
        OnPropertyChanged(nameof(CanUninstall));
        OnPropertyChanged(nameof(IsInstalledOrActivated));
        OnPropertyChanged(nameof(FontFamilySpec));
        OnPropertyChanged(nameof(WinUiFontFamily));
    }

    public Action<FontFaceViewModel>? CheckedChangedCallback { get; set; }

    partial void OnIsCheckedChanged(bool value) => CheckedChangedCallback?.Invoke(this);
    partial void OnAutoActivateChanged(bool value) => OnPropertyChanged(nameof(StatusBadgeText));
    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteGlyph));

    public static string FormatCategory(FontCategory c) => c switch
    {
        FontCategory.CjkHeiTi => "中文黑体",
        FontCategory.CjkSongTi => "中文宋体 / 明体",
        FontCategory.CjkKaiTi => "中文楷体",
        FontCategory.CjkFangSong => "中文仿宋",
        FontCategory.CjkShouXie => "中文手写 / 书法",
        FontCategory.SansSerif => "无衬线 (Sans)",
        FontCategory.Serif => "衬线 (Serif)",
        FontCategory.Monospace => "等宽 (Mono)",
        FontCategory.Script => "手写体 (Script)",
        FontCategory.Display => "展示 / 装饰",
        FontCategory.Symbol => "符号 / 图标",
        _ => "未分类",
    };

    private static string FormatBytes(long bytes) => bytes switch
    {
        >= 1024 * 1024 => $"{bytes / (1024.0 * 1024.0):F2} MB",
        >= 1024 => $"{bytes / 1024.0:F1} KB",
        _ => $"{bytes} B",
    };
}

public sealed record GlyphItemViewModel(
    int CodePoint,
    string Character,
    string CodePointHex,
    string Utf8Hex,
    FontFamily FontFamily);

public sealed record MetadataRow(string Label, string Value);

public sealed record CoverageRowViewModel(
    string Name,
    string CountSummary,
    double Percentage,
    string MissingSample);

public sealed record DuplicateGroupViewModel(
    string Title,
    string Subtitle,
    IReadOnlyList<FontFaceRecord> Faces);

public sealed record SimilarFontViewModel(
    FontFaceRecord Face,
    string ScoreLabel,
    string MatchReasons,
    string RiskText,
    FontFamily PreviewFontFamily,
    string SamplePreview);

public sealed record KeyboardKeyViewModel(
    string KeyLabel,
    string DisplayChar,
    FontFamily FontFamily);

public sealed record DocumentFontUsageViewModel(
    string ReferencedName,
    DocumentFontStatus Status,
    string StatusText,
    string MatchedInfo,
    string SourceDetail,
    FontFaceRecord? MatchedFace)
{
    public bool CanActivate => Status == DocumentFontStatus.ActivatableFromLibrary && MatchedFace is not null;
}
