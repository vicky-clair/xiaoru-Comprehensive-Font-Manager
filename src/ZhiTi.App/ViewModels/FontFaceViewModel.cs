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
    // Soft Fluent 2 translucent tinted badge backgrounds & balanced semantic foregrounds (clean in both Light & Dark)
    private static readonly SolidColorBrush BgInstalled = new(Color.FromArgb(30, 16, 124, 16));
    private static readonly SolidColorBrush FgInstalled = new(Color.FromArgb(255, 15, 118, 15));
    private static readonly SolidColorBrush BgActivated = new(Color.FromArgb(28, 0, 103, 192));
    private static readonly SolidColorBrush FgActivated = new(Color.FromArgb(255, 0, 95, 184));
    private static readonly SolidColorBrush BgInactive = new(Color.FromArgb(22, 120, 126, 138));
    private static readonly SolidColorBrush FgInactive = new(Color.FromArgb(255, 100, 108, 120));

    private static readonly SolidColorBrush BgRiskHigh = new(Color.FromArgb(30, 196, 43, 28));
    private static readonly SolidColorBrush FgRiskHigh = new(Color.FromArgb(255, 196, 43, 28));
    private static readonly SolidColorBrush BgRiskMedium = new(Color.FromArgb(34, 193, 156, 0));
    private static readonly SolidColorBrush FgRiskMedium = new(Color.FromArgb(255, 157, 108, 0));
    private static readonly SolidColorBrush BgRiskLicensed = new(Color.FromArgb(28, 0, 120, 212));
    private static readonly SolidColorBrush FgRiskLicensed = new(Color.FromArgb(255, 0, 95, 184));
    private static readonly SolidColorBrush BgRiskLow = new(Color.FromArgb(24, 16, 124, 16));
    private static readonly SolidColorBrush FgRiskLow = new(Color.FromArgb(255, 22, 114, 42));
    private static readonly SolidColorBrush BgRiskUnknown = new(Color.FromArgb(20, 120, 126, 138));
    private static readonly SolidColorBrush FgRiskUnknown = new(Color.FromArgb(255, 106, 114, 126));

    private FontFamily? _cachedFontFamily;

    public FontFaceRecord Model { get; }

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
                return $"{uriPath}#{Model.FamilyName}";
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
        ActivationState.InstalledMachine or ActivationState.InstalledUser => BgInstalled,
        ActivationState.SessionActivated => BgActivated,
        _ => BgInactive,
    };

    public SolidColorBrush StatusBadgeForeground => ActivationState switch
    {
        ActivationState.InstalledMachine or ActivationState.InstalledUser => FgInstalled,
        ActivationState.SessionActivated => FgActivated,
        _ => FgInactive,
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
        ComplianceRisk.High => BgRiskHigh,
        ComplianceRisk.Medium => BgRiskMedium,
        ComplianceRisk.Licensed => BgRiskLicensed,
        ComplianceRisk.Low => BgRiskLow,
        _ => BgRiskUnknown,
    };

    public SolidColorBrush RiskBadgeForeground => Model.ComplianceRisk switch
    {
        ComplianceRisk.High => FgRiskHigh,
        ComplianceRisk.Medium => FgRiskMedium,
        ComplianceRisk.Licensed => FgRiskLicensed,
        ComplianceRisk.Low => FgRiskLow,
        _ => FgRiskUnknown,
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
