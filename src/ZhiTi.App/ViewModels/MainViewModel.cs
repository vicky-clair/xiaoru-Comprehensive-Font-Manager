using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using ZhiTi.Application.Services;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;
using ZhiTi.OpenType;
using ZhiTi.OpenType.Tables;

namespace ZhiTi.App.ViewModels;

/// <summary>
/// 主界面核心 ViewModel（MVVM 架构）：
/// 统一协调字体库全文检索、多维筛选、实时预览参数、键盘布局、字形映射表、QuickMatch 相似字体推荐、
/// 本地文档缺字检测、会话激活/持久激活/批量安装、元数据编辑与格式转换、企业授权合规与安全审计日志。
/// </summary>
public sealed partial class MainViewModel(
    IFontRepository repository,
    IFontScanService scanService,
    IFontInstallService installService,
    IFontEditService editService,
    IVaultService vaultService,
    ISpecimenExportService specimenService,
    IDocumentFontAnalyzer documentAnalyzer,
    FontWatcherService watcherService,
    IPolicyProvider policyProvider,
    IAuditLog auditLog) : ObservableObject, IDisposable
{
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _queryCts;
    private CancellationTokenSource? _detailCts;
    private IReadOnlyList<UnicodeRangeInfo> _selectedRanges = [];
    private FontQueryFilter? _lastActiveFilter;
    private bool _suppressFilterQuery;
    private const int PageSize = 300;

    private static readonly string[] KeyboardRowsNormal =
    [
        "`1234567890-=",
        "qwertyuiop[]\\",
        "asdfghjkl;'",
        "zxcvbnm,./",
    ];

    private static readonly string[] KeyboardRowsShift =
    [
        "~!@#$%^&*()_+",
        "QWERTYUIOP{}|",
        "ASDFGHJKL:\"",
        "ZXCVBNM<>?",
    ];

    // Navigation & Page Mode
    [ObservableProperty] public partial string ActiveSection { get; set; } = "all";
    [ObservableProperty] public partial string SectionTitle { get; set; } = "全部字体";
    [ObservableProperty] public partial bool IsLibraryVisible { get; set; } = true;
    [ObservableProperty] public partial bool IsCompareVisible { get; set; }
    [ObservableProperty] public partial bool IsDocCheckVisible { get; set; }
    [ObservableProperty] public partial bool IsDuplicatesVisible { get; set; }
    [ObservableProperty] public partial bool IsComplianceVisible { get; set; }
    [ObservableProperty] public partial bool IsAuditVisible { get; set; }
    [ObservableProperty] public partial bool IsSourcesVisible { get; set; }
    [ObservableProperty] public partial bool IsSettingsVisible { get; set; }

    // Search & Faceted Filters
    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial int SelectedActivationIndex { get; set; }
    [ObservableProperty] public partial int SelectedCategoryIndex { get; set; }
    [ObservableProperty] public partial int SelectedFormatIndex { get; set; }
    [ObservableProperty] public partial int SelectedScriptIndex { get; set; }
    [ObservableProperty] public partial int SelectedSortIndex { get; set; }
    [ObservableProperty] public partial bool OnlyVariable { get; set; }
    [ObservableProperty] public partial bool OnlyMonospace { get; set; }
    [ObservableProperty] public partial long? ActiveCollectionId { get; set; }
    [ObservableProperty] public partial long? ActiveTagId { get; set; }
    [ObservableProperty] public partial FontCategory? ActiveCategoryNav { get; set; }

    // Live Preview Settings
    [ObservableProperty] public partial string SampleText { get; set; } = "永和九年，岁在癸丑，暮春之初。The quick brown fox jumps over the lazy dog. 0123456789";
    [ObservableProperty] public partial double PreviewFontSize { get; set; } = 32;
    [ObservableProperty] public partial double LineHeightFactor { get; set; } = 1.35;
    [ObservableProperty] public partial double PreviewWeightOverride { get; set; } = 400;
    [ObservableProperty] public partial int EffectivePreviewWeight { get; set; } = 400;
    [ObservableProperty] public partial bool IsWaterfallMode { get; set; }
    [ObservableProperty] public partial bool IsVerticalCjk { get; set; }
    [ObservableProperty] public partial bool ShowMetricGuides { get; set; }
    [ObservableProperty] public partial bool EnableLigatures { get; set; } = true;
    [ObservableProperty] public partial bool EnableSmallCaps { get; set; }
    [ObservableProperty] public partial bool EnableOldstyleFigures { get; set; }
    [ObservableProperty] public partial bool EnableStylisticSet01 { get; set; }
    [ObservableProperty] public partial Color PreviewTextColor { get; set; } = Color.FromArgb(255, 17, 19, 24);
    [ObservableProperty] public partial Color PreviewSurfaceColor { get; set; } = Colors.White;

    // Selection & Inspector
    [ObservableProperty] public partial FontFaceViewModel? SelectedFont { get; set; }
    [ObservableProperty] public partial bool IsTabPreview { get; set; } = true;
    [ObservableProperty] public partial bool IsTabKeyboard { get; set; }
    [ObservableProperty] public partial bool IsTabGlyphs { get; set; }
    [ObservableProperty] public partial bool IsTabSimilar { get; set; }
    [ObservableProperty] public partial bool IsTabMetadata { get; set; }
    [ObservableProperty] public partial bool IsTabCoverage { get; set; }
    [ObservableProperty] public partial bool IsTabEditor { get; set; }
    [ObservableProperty] public partial UnicodeBlockDefinition? SelectedUnicodeBlock { get; set; }
    [ObservableProperty] public partial GlyphItemViewModel? SelectedGlyph { get; set; }
    [ObservableProperty] public partial bool IsKeyboardShift { get; set; }
    [ObservableProperty] public partial bool SimilarOnlySafeReplacements { get; set; }
    [ObservableProperty] public partial string NewTagName { get; set; } = "";
    [ObservableProperty] public partial int SelectedRatingValue { get; set; }

    // Document Missing-Font Checker
    [ObservableProperty] public partial string CheckedDocumentPath { get; set; } = "";
    [ObservableProperty] public partial string DocCheckSummary { get; set; } = "请选择或拖入 .docx / .pptx / .xlsx / .pdf / .svg / .html / .css 文件，离线分析文档引用字体并一键激活库中缺失字体。";
    [ObservableProperty] public partial int DocActivatableCount { get; set; }

    // Font Metadata Editor Fields
    [ObservableProperty] public partial string EditFamilyName { get; set; } = "";
    [ObservableProperty] public partial string EditSubfamilyName { get; set; } = "";
    [ObservableProperty] public partial string EditFullName { get; set; } = "";
    [ObservableProperty] public partial string EditChineseFamilyName { get; set; } = "";
    [ObservableProperty] public partial string EditVersion { get; set; } = "";
    [ObservableProperty] public partial string EditCopyright { get; set; } = "";
    [ObservableProperty] public partial bool EditModifyFsType { get; set; }
    [ObservableProperty] public partial int EditFsTypeIndex { get; set; }
    [ObservableProperty] public partial bool CanEditFsType { get; set; }

    // License Registration Form
    [ObservableProperty] public partial string NewLicenseVendor { get; set; } = "";
    [ObservableProperty] public partial string NewLicenseProduct { get; set; } = "";
    [ObservableProperty] public partial string NewLicenseNumber { get; set; } = "";
    [ObservableProperty] public partial int NewLicenseSeats { get; set; } = 50;
    [ObservableProperty] public partial string NewLicenseMatchPattern { get; set; } = "";

    // New Collection Form
    [ObservableProperty] public partial string NewCollectionName { get; set; } = "";

    // Status & Scanning
    [ObservableProperty] public partial bool IsScanning { get; set; }
    [ObservableProperty] public partial double ScanProgressPercent { get; set; }
    [ObservableProperty] public partial string StatusMessage { get; set; } = "就绪";
    [ObservableProperty] public partial string InfoBannerMessage { get; set; } = "";
    [ObservableProperty] public partial bool IsInfoBannerOpen { get; set; }
    [ObservableProperty] public partial LibrarySummary Summary { get; set; } = new(0, 0, 0, 0, 0, 0, 0);
    [ObservableProperty] public partial int MatchedCount { get; set; }
    [ObservableProperty] public partial int CheckedCount { get; set; }
    [ObservableProperty] public partial bool HasCheckedFonts { get; set; }
    [ObservableProperty] public partial string BatchButtonLabel { get; set; } = "批量操作";
    [ObservableProperty] public partial string CheckedSummaryLabel { get; set; } = "";
    [ObservableProperty] public partial bool HasMoreFonts { get; set; }
    [ObservableProperty] public partial string LoadMoreButtonLabel { get; set; } = "加载更多字体";
    [ObservableProperty] public partial string AuditChainStatusText { get; set; } = "尚未校验审计日志哈希链";
    [ObservableProperty] public partial bool AuditChainIsIntact { get; set; } = true;
    [ObservableProperty] public partial EnterprisePolicy ActivePolicy { get; set; } = EnterprisePolicy.Default;
    [ObservableProperty] public partial bool UntrustedFontBlockingDetected { get; set; }

    public ObservableCollection<FontFaceViewModel> Fonts { get; } = [];
    public ObservableCollection<FontFaceViewModel> CompareFonts { get; } = [];
    public ObservableCollection<FontCollection> Collections { get; } = [];
    public ObservableCollection<FontTag> AllTags { get; } = [];
    public ObservableCollection<FontTag> SelectedFontTags { get; } = [];
    public ObservableCollection<FontSource> Sources { get; } = [];
    public ObservableCollection<LicenseRecord> Licenses { get; } = [];
    public ObservableCollection<AuditLogEntry> AuditLogs { get; } = [];
    public ObservableCollection<DuplicateGroupViewModel> DuplicateGroups { get; } = [];
    public ObservableCollection<FontFaceRecord> CorruptedFaces { get; } = [];
    public ObservableCollection<DocumentFontUsageViewModel> DocumentFontUsages { get; } = [];

    // Inspector Sub-collections
    public ObservableCollection<GlyphItemViewModel> Glyphs { get; } = [];
    public ObservableCollection<MetadataRow> MetadataRows { get; } = [];
    public ObservableCollection<VariableAxisInfo> SelectedVariableAxes { get; } = [];
    public ObservableCollection<CoverageRowViewModel> CoverageRows { get; } = [];
    public ObservableCollection<SimilarFontViewModel> SimilarFonts { get; } = [];
    public ObservableCollection<KeyboardKeyViewModel> KeyboardRow1 { get; } = [];
    public ObservableCollection<KeyboardKeyViewModel> KeyboardRow2 { get; } = [];
    public ObservableCollection<KeyboardKeyViewModel> KeyboardRow3 { get; } = [];
    public ObservableCollection<KeyboardKeyViewModel> KeyboardRow4 { get; } = [];

    public IReadOnlyList<UnicodeBlockDefinition> UnicodeBlocks => CmapParser.StandardBlocks;

    public IReadOnlyList<string> SamplePresets { get; } =
    [
        "永和九年，岁在癸丑，暮春之初。The quick brown fox jumps over the lazy dog. 0123456789",
        "天地玄黄，宇宙洪荒。日月盈昃，辰宿列张。ABCDEFGHIJKLMN 1234567890",
        "Hamburgefonstiv — Pack my box with five dozen liquor jugs! 0123456789 @#&%$",
        "企业级字体资产管理与合规排版平台 · Xiaoru Comprehensive Font Manager 2026",
    ];

    public async Task InitializeAsync()
    {
        ActivePolicy = policyProvider.GetCurrentPolicy();
        CanEditFsType = ActivePolicy.AllowFsTypeEditing;
        UntrustedFontBlockingDetected = policyProvider.IsUntrustedFontBlockingEnabled();
        SelectedUnicodeBlock = CmapParser.StandardBlocks[0];

        await RefreshMetadataCollectionsAsync();
        // 先将上次进程退出残留的会话级临时激活状态归零，再按用户持久激活标记重新注入 GDI
        await repository.ResetSessionActivationsAsync();
        await RestorePersistentActivationsAsync();
        await watcherService.StartWatchingAsync();

        // Always sync Windows installed font states on launch (heals interrupted scans & external changes)
        var installed = installService.EnumerateInstalledFonts();
        await repository.SyncInstalledStatesAsync(installed);
        Summary = await repository.GetSummaryAsync();

        if (Summary.TotalFaces == 0 || Sources.Any(s => s.Enabled && s.LastScannedAt is null))
        {
            await QueryFontsAsync();
            await ScanAllAsync();
        }
        else
        {
            await QueryFontsAsync();
        }
    }

    private async Task RestorePersistentActivationsAsync()
    {
        var persisted = await repository.GetAutoActivateFacesAsync();
        int restored = 0;
        foreach (var face in persisted)
        {
            if (face.ActivationState is ActivationState.InstalledMachine or ActivationState.InstalledUser)
                continue;
            if (!File.Exists(face.FilePath)) continue;
            var res = await installService.ActivateAsync(face.FilePath, face.Id);
            if (res.IsSuccess) restored++;
        }
        if (restored > 0)
        {
            ShowBanner($"已自动恢复 {restored} 款持久化激活的字体（Suitcase 持久激活模式）。");
        }
    }

    public async Task NavigateToSectionAsync(string tag)
    {
        ActiveSection = tag;
        ActiveCollectionId = null;
        ActiveTagId = null;
        ActiveCategoryNav = null;

        IsLibraryVisible = tag is "all" or "installed" or "activated" or "inactive" or "favorites" or "vault"
            || tag.StartsWith("cat:", StringComparison.Ordinal)
            || tag.StartsWith("col:", StringComparison.Ordinal)
            || tag.StartsWith("tag:", StringComparison.Ordinal);
        IsCompareVisible = tag == "compare";
        IsDocCheckVisible = tag == "doccheck";
        IsDuplicatesVisible = tag == "duplicates";
        IsComplianceVisible = tag == "compliance";
        IsAuditVisible = tag == "audit";
        IsSourcesVisible = tag == "sources";
        IsSettingsVisible = tag == "settings";

        if (tag.StartsWith("cat:", StringComparison.Ordinal) && Enum.TryParse<FontCategory>(tag[4..], out var cat))
        {
            ActiveCategoryNav = cat;
            SectionTitle = $"分类 · {FontFaceViewModel.FormatCategory(cat)}";
        }
        else if (tag.StartsWith("col:", StringComparison.Ordinal) && long.TryParse(tag[4..], out long cid))
        {
            ActiveCollectionId = cid;
            SectionTitle = Collections.FirstOrDefault(c => c.Id == cid)?.Name ?? "字体集";
        }
        else if (tag.StartsWith("tag:", StringComparison.Ordinal) && long.TryParse(tag[4..], out long tid))
        {
            ActiveTagId = tid;
            SectionTitle = $"标签 · {AllTags.FirstOrDefault(t => t.Id == tid)?.Name ?? ""}";
        }
        else
        {
            SectionTitle = tag switch
            {
                "all" => "全部字体",
                "installed" => "系统与用户已安装字体",
                "activated" => "当前会话已激活字体",
                "inactive" => "未激活 / 未安装字体",
                "favorites" => "我的收藏",
                "vault" => "Xiaoru 托管字体库 (Vault)",
                "compare" => "多字体并排比较",
                "doccheck" => "本地文档缺字检测与一键激活",
                "duplicates" => "重复与损坏字体检测",
                "compliance" => "企业授权与合规中心",
                "audit" => "安全审计日志",
                "sources" => "字体源管理",
                "settings" => "企业策略与系统设置",
                _ => "全部字体",
            };
        }

        // 左侧状态导航联动顶部状态筛选框，保持视觉与查询一致
        if (tag is "all" or "installed" or "activated" or "inactive")
        {
            _suppressFilterQuery = true;
            SelectedActivationIndex = tag switch
            {
                "installed" => 2,
                "activated" => 3,
                "inactive" => 4,
                _ => 0,
            };
            _suppressFilterQuery = false;
        }

        if (IsLibraryVisible) await QueryFontsAsync();
        else if (IsDuplicatesVisible) await LoadDuplicatesAndCorruptedAsync();
        else if (IsComplianceVisible) await LoadComplianceAsync();
        else if (IsAuditVisible) await LoadAuditAsync();
        else if (IsSourcesVisible) await RefreshMetadataCollectionsAsync();
    }

    partial void OnSearchTextChanged(string value) => TriggerDebouncedSearch();
    partial void OnSelectedActivationIndexChanged(int value)
    {
        if (!_suppressFilterQuery) _ = QueryFontsAsync();
    }
    partial void OnSelectedCategoryIndexChanged(int value) => _ = QueryFontsAsync();
    partial void OnSelectedFormatIndexChanged(int value) => _ = QueryFontsAsync();
    partial void OnSelectedScriptIndexChanged(int value) => _ = QueryFontsAsync();
    partial void OnSelectedSortIndexChanged(int value) => _ = QueryFontsAsync();
    partial void OnOnlyVariableChanged(bool value) => _ = QueryFontsAsync();
    partial void OnOnlyMonospaceChanged(bool value) => _ = QueryFontsAsync();
    partial void OnIsKeyboardShiftChanged(bool value) => RebuildKeyboardLayout();
    partial void OnSimilarOnlySafeReplacementsChanged(bool value) => _ = LoadSimilarFontsAsync();

    partial void OnSampleTextChanged(string value)
    {
        foreach (var f in Fonts) f.SampleText = value;
        foreach (var f in CompareFonts) f.SampleText = value;
    }

    partial void OnPreviewFontSizeChanged(double value)
    {
        foreach (var f in Fonts) f.PreviewSize = value;
        foreach (var f in CompareFonts) f.PreviewSize = value;
    }

    partial void OnPreviewWeightOverrideChanged(double value)
    {
        EffectivePreviewWeight = Math.Clamp((int)Math.Round(value), 100, 900);
    }

    /// <summary>
    /// 在浅色/深色主题切换时刷新所有字体项与检查器中的动态徽章画刷。
    /// </summary>
    public void RefreshAllThemeBindings()
    {
        foreach (var f in Fonts) f.RefreshThemeBindings();
        foreach (var f in CompareFonts) f.RefreshThemeBindings();
        SelectedFont?.RefreshThemeBindings();
    }

    partial void OnSelectedFontChanged(FontFaceViewModel? value)
    {
        _ = LoadSelectedFontDetailsAsync(value);
    }

    partial void OnSelectedUnicodeBlockChanged(UnicodeBlockDefinition? value)
    {
        RebuildGlyphGrid();
    }

    private async void TriggerDebouncedSearch()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;
        try
        {
            await Task.Delay(150, ct);
            await QueryFontsAsync(ct);
        }
        catch (OperationCanceledException) { }
    }

    [RelayCommand]
    public async Task QueryFontsAsync(CancellationToken ct = default)
    {
        _queryCts?.Cancel();
        _queryCts?.Dispose();
        _queryCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _queryCts.Token;

        FontCategory? cat = ActiveCategoryNav ?? SelectedCategoryIndex switch
        {
            1 => FontCategory.CjkHeiTi,
            2 => FontCategory.CjkSongTi,
            3 => FontCategory.CjkKaiTi,
            4 => FontCategory.CjkFangSong,
            5 => FontCategory.CjkShouXie,
            6 => FontCategory.SansSerif,
            7 => FontCategory.Serif,
            8 => FontCategory.Monospace,
            9 => FontCategory.Script,
            10 => FontCategory.Display,
            _ => null,
        };

        FontFormat? fmt = SelectedFormatIndex switch
        {
            1 => FontFormat.TrueType,
            2 => FontFormat.OpenTypeCff,
            3 => FontFormat.TrueTypeCollection,
            4 => FontFormat.Woff,
            5 => FontFormat.Woff2,
            _ => null,
        };

        string? script = SelectedScriptIndex switch
        {
            1 => "Han",
            2 => "Latin",
            3 => "Kana",
            4 => "Cyrillic",
            5 => "Greek",
            6 => "Emoji",
            _ => null,
        };

        string sortBy = SelectedSortIndex switch
        {
            1 => "weight",
            2 => "glyphs",
            3 => "coverage",
            4 => "recent",
            _ => "family",
        };
        bool sortDesc = SelectedSortIndex is 2 or 3 or 4;

        ActivationFilterMode? activationFilter = SelectedActivationIndex switch
        {
            1 => ActivationFilterMode.Available,
            2 => ActivationFilterMode.Installed,
            3 => ActivationFilterMode.SessionActivated,
            4 => ActivationFilterMode.Inactive,
            _ => null,
        };

        long? sourceFilter = ActiveSection == "vault"
            ? Sources.FirstOrDefault(s => s.Kind == "Vault")?.Id
            : null;

        var filter = new FontQueryFilter
        {
            SearchText = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText,
            Category = cat,
            Format = fmt,
            Script = script,
            IsVariable = OnlyVariable ? true : null,
            IsMonospace = OnlyMonospace ? true : null,
            IsFavorite = ActiveSection == "favorites" ? true : null,
            ActivationFilter = activationFilter,
            SourceId = sourceFilter,
            CollectionId = ActiveCollectionId,
            TagId = ActiveTagId,
            SortBy = sortBy,
            SortDescending = sortDesc,
            Skip = 0,
            Take = PageSize,
        };
        _lastActiveFilter = filter;

        try
        {
            var res = await repository.QueryFacesAsync(filter, token);
            if (token.IsCancellationRequested) return;

            Fonts.Clear();
            foreach (var face in res.Items)
            {
                Fonts.Add(CreateFontItemVm(face));
            }

            MatchedCount = res.TotalCount;
            RefreshCheckedStats();
            UpdatePaginationState();
            if (SelectedFont is null && Fonts.Count > 0) SelectedFont = Fonts[0];
            StatusMessage = $"共 {Summary.TotalFaces:N0} 款字体 · 当前筛选命中 {res.TotalCount:N0} 款（已显示 {Fonts.Count:N0} 款）";
        }
        catch (OperationCanceledException) { }
    }

    [RelayCommand]
    public async Task LoadMoreFontsAsync()
    {
        if (!HasMoreFonts || _lastActiveFilter is null) return;
        var nextFilter = _lastActiveFilter with { Skip = Fonts.Count, Take = PageSize };
        var res = await repository.QueryFacesAsync(nextFilter);
        foreach (var face in res.Items)
        {
            Fonts.Add(CreateFontItemVm(face));
        }
        MatchedCount = res.TotalCount;
        RefreshCheckedStats();
        UpdatePaginationState();
        StatusMessage = $"共 {Summary.TotalFaces:N0} 款字体 · 当前筛选命中 {MatchedCount:N0} 款（已显示 {Fonts.Count:N0} 款）";
    }

    private FontFaceViewModel CreateFontItemVm(FontFaceRecord face)
    {
        var vm = new FontFaceViewModel(face, SampleText, PreviewFontSize)
        {
            CheckedChangedCallback = _ => RefreshCheckedStats(),
        };
        return vm;
    }

    public void RefreshCheckedStats()
    {
        int count = Fonts.Count(f => f.IsChecked);
        CheckedCount = count;
        HasCheckedFonts = count > 0;
        BatchButtonLabel = count > 0 ? $"批量操作 (已选 {count})" : "批量操作";
        CheckedSummaryLabel = count > 0 ? $"已勾选 {count} 款字体 · 批量操作将优先作用于已勾选字体" : "";
    }

    [RelayCommand]
    public void SelectAllVisible()
    {
        foreach (var f in Fonts) f.IsChecked = true;
        RefreshCheckedStats();
    }

    [RelayCommand]
    public void InvertSelection()
    {
        foreach (var f in Fonts) f.IsChecked = !f.IsChecked;
        RefreshCheckedStats();
    }

    [RelayCommand]
    public void ClearSelection()
    {
        foreach (var f in Fonts) f.IsChecked = false;
        RefreshCheckedStats();
    }

    /// <summary>
    /// 智能决定批量操作目标范围：有勾选时精准作用于已勾选字体，未勾选时回退为当前筛选列表。
    /// </summary>
    public (IReadOnlyList<FontFaceViewModel> Targets, string ScopeLabel) GetBatchTargets(int fallbackLimit = 200)
    {
        var checkedItems = Fonts.Where(f => f.IsChecked).ToList();
        if (checkedItems.Count > 0)
            return (checkedItems, $"已勾选 {checkedItems.Count} 款");

        var list = Fonts.Take(fallbackLimit).ToList();
        return (list, $"当前列表 {list.Count} 款");
    }

    private void UpdatePaginationState()
    {
        HasMoreFonts = Fonts.Count < MatchedCount;
        int remaining = Math.Max(0, MatchedCount - Fonts.Count);
        LoadMoreButtonLabel = $"加载更多字体（剩余 {remaining:N0} 款）";
    }

    private async Task<List<FontFaceRecord>> QueryAllFacesPagedAsync(CancellationToken ct = default)
    {
        var all = new List<FontFaceRecord>();
        int skip = 0;
        const int batch = 2000;
        while (true)
        {
            var page = await repository.QueryFacesAsync(new FontQueryFilter { Skip = skip, Take = batch }, ct);
            all.AddRange(page.Items);
            skip += page.Items.Count;
            if (page.Items.Count < batch || all.Count >= page.TotalCount) break;
        }
        return all;
    }

    [RelayCommand]
    public async Task ScanAllAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        ScanProgressPercent = 0;
        StatusMessage = "正在扫描字体源...";
        try
        {
            var progress = new Progress<ScanProgress>(p =>
            {
                ScanProgressPercent = p.TotalDiscovered > 0 ? p.ProcessedFiles * 100.0 / p.TotalDiscovered : 0;
                StatusMessage = $"扫描中 ({p.ProcessedFiles}/{p.TotalDiscovered}) · 更新 {p.NewOrUpdatedFiles} · 损坏 {p.CorruptedFiles}";
            });

            var result = await scanService.ScanAllEnabledSourcesAsync(progress);
            await RefreshMetadataCollectionsAsync();
            await watcherService.StartWatchingAsync();
            Summary = await repository.GetSummaryAsync();
            await QueryFontsAsync();
            ShowBanner($"扫描完成：发现 {result.TotalDiscovered} 个文件，更新 {result.NewOrUpdatedFiles} 个，跳过未变更 {result.SkippedUnchangedFiles} 个，损坏 {result.CorruptedFiles} 个。");
        }
        finally
        {
            IsScanning = false;
            ScanProgressPercent = 100;
        }
    }

    public async Task AddFolderSourceAndScanAsync(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) return;
        string name = Path.GetFileName(folderPath.TrimEnd('\\', '/'));
        long id = await repository.UpsertSourceAsync(new FontSource(0, string.IsNullOrEmpty(name) ? folderPath : name, folderPath, "Folder", true, true));
        await RefreshMetadataCollectionsAsync();
        await watcherService.StartWatchingAsync();
        var src = Sources.First(s => s.Id == id);
        IsScanning = true;
        try
        {
            var res = await scanService.ScanSourceAsync(src);
            Summary = await repository.GetSummaryAsync();
            await QueryFontsAsync();
            ShowBanner($"已添加字体源 “{src.Name}” 并开启实时监听：扫描 {res.TotalDiscovered} 个字体文件。");
        }
        finally { IsScanning = false; }
    }

    [RelayCommand]
    public async Task DeleteSourceAsync(FontSource? source)
    {
        if (source is null) return;
        await repository.DeleteSourceAsync(source.Id);
        await RefreshMetadataCollectionsAsync();
        await watcherService.StartWatchingAsync();
        Summary = await repository.GetSummaryAsync();
        await QueryFontsAsync();
        ShowBanner($"已移除字体源 “{source.Name}”。");
    }

    // ==================== ACTIVATION, PERSISTENT ACTIVATION & BATCH OPS ====================

    [RelayCommand]
    public async Task ToggleActivateSelectedAsync()
    {
        if (SelectedFont is not { } font) return;

        if (font.ActivationState == ActivationState.SessionActivated)
        {
            var res = await installService.DeactivateAsync(font.FilePath, font.Id);
            if (res.IsSuccess)
            {
                font.ActivationState = ActivationState.Inactive;
                ShowBanner($"已停用会话字体：{font.DisplayName}");
            }
            else ShowBanner(res.ErrorMessage ?? "停用失败");
        }
        else
        {
            var res = await installService.ActivateAsync(font.FilePath, font.Id);
            if (res.IsSuccess)
            {
                font.ActivationState = ActivationState.SessionActivated;
                ShowBanner($"已临时激活（仅本次会话生效，不污染系统目录）：{font.DisplayName}");
            }
            else ShowBanner(res.ErrorMessage ?? "激活失败");
        }
        Summary = await repository.GetSummaryAsync();
    }

    [RelayCommand]
    public async Task ToggleAutoActivateSelectedAsync()
    {
        if (SelectedFont is not { } font) return;
        bool next = !font.AutoActivate;
        await repository.SetAutoActivateAsync(font.Id, next);
        font.AutoActivate = next;
        if (next && font.ActivationState == ActivationState.Inactive)
        {
            var res = await installService.ActivateAsync(font.FilePath, font.Id);
            if (res.IsSuccess) font.ActivationState = ActivationState.SessionActivated;
        }
        Summary = await repository.GetSummaryAsync();
        ShowBanner(next
            ? $"已开启持久激活：{font.DisplayName}（下次启动 Xiaoru Comprehensive Font Manager 时自动会话激活，不写入系统 Fonts 目录）。"
            : $"已关闭持久激活：{font.DisplayName}。");
    }

    [RelayCommand]
    public async Task BatchActivateCurrentAsync()
    {
        var (targets, scopeLabel) = GetBatchTargets(200);
        if (targets.Count == 0) { ShowBanner("当前没有可批量激活的字体。"); return; }

        int ok = 0, skipped = 0, failed = 0;
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in targets)
        {
            if (f.ActivationState != ActivationState.Inactive || !seenPaths.Add(f.FilePath))
            {
                skipped++;
                continue;
            }
            var res = await installService.ActivateAsync(f.FilePath, f.Id);
            if (res.IsSuccess) { f.ActivationState = ActivationState.SessionActivated; ok++; }
            else failed++;
        }
        Summary = await repository.GetSummaryAsync();
        ShowBanner($"批量激活完成（{scopeLabel}）：成功 {ok} 款，跳过已激活/已安装 {skipped} 款，失败 {failed} 款。");
    }

    [RelayCommand]
    public async Task BatchDeactivateCurrentAsync()
    {
        var (targets, scopeLabel) = GetBatchTargets(200);
        if (targets.Count == 0) { ShowBanner("当前没有可批量停用的字体。"); return; }

        int ok = 0, skipped = 0;
        foreach (var f in targets)
        {
            if (f.ActivationState != ActivationState.SessionActivated) { skipped++; continue; }
            var res = await installService.DeactivateAsync(f.FilePath, f.Id);
            if (res.IsSuccess) { f.ActivationState = ActivationState.Inactive; ok++; }
        }
        Summary = await repository.GetSummaryAsync();
        ShowBanner($"批量停用完成（{scopeLabel}）：已停用 {ok} 款会话字体，跳过 {skipped} 款。");
    }

    [RelayCommand]
    public async Task BatchEnableAutoActivateAsync() => await BatchSetAutoActivateAsync(true);

    [RelayCommand]
    public async Task BatchDisableAutoActivateAsync() => await BatchSetAutoActivateAsync(false);

    private async Task BatchSetAutoActivateAsync(bool enable)
    {
        var (targets, scopeLabel) = GetBatchTargets(200);
        if (targets.Count == 0) { ShowBanner("当前没有可操作的字体。"); return; }

        int updated = 0, activated = 0;
        foreach (var f in targets)
        {
            if (f.AutoActivate != enable)
            {
                await repository.SetAutoActivateAsync(f.Id, enable);
                f.AutoActivate = enable;
                updated++;
            }
            if (enable && f.ActivationState == ActivationState.Inactive)
            {
                var res = await installService.ActivateAsync(f.FilePath, f.Id);
                if (res.IsSuccess) { f.ActivationState = ActivationState.SessionActivated; activated++; }
            }
        }
        Summary = await repository.GetSummaryAsync();
        ShowBanner(enable
            ? $"批量开启持久激活完成（{scopeLabel}）：更新 {updated} 款，立即会话激活 {activated} 款。"
            : $"批量关闭持久激活完成（{scopeLabel}）：已更新 {updated} 款字体。");
    }

    [RelayCommand]
    public async Task BatchInstallUserCurrentAsync()
    {
        var (targets, scopeLabel) = GetBatchTargets(100);
        if (targets.Count == 0) { ShowBanner("当前没有可批量安装的字体。"); return; }

        int ok = 0, skipped = 0, failed = 0;
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in targets)
        {
            if (f.CanUninstall || !seenPaths.Add(f.FilePath)) { skipped++; continue; }
            var res = await installService.InstallAsync(f.FilePath, f.Model.RegistryValueName ?? "", InstallScope.CurrentUser, overwrite: false);
            if (res.IsSuccess)
            {
                f.ActivationState = ActivationState.InstalledUser;
                f.InstallScope = InstallScope.CurrentUser;
                ok++;
            }
            else if (res.IsConflict) skipped++;
            else failed++;
        }
        Summary = await repository.GetSummaryAsync();
        ShowBanner($"批量用户级安装完成（{scopeLabel}）：成功 {ok} 款，跳过已存在 {skipped} 款，失败/被策略拦截 {failed} 款。");
    }

    [RelayCommand]
    public async Task BatchUninstallCurrentAsync()
    {
        var (targets, scopeLabel) = GetBatchTargets(100);
        if (targets.Count == 0) { ShowBanner("当前没有可批量卸载的字体。"); return; }

        int ok = 0, skipped = 0, failed = 0, pendingReboot = 0;
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in targets)
        {
            if (!f.CanUninstall || !seenPaths.Add(f.FilePath)) { skipped++; continue; }
            var res = await installService.UninstallAsync(f.FilePath, f.Model.RegistryValueName ?? "", f.InstallScope);
            if (res.IsSuccess)
            {
                f.ActivationState = ActivationState.Inactive;
                f.InstallScope = InstallScope.None;
                ok++;
                if (res.PendingReboot) pendingReboot++;
            }
            else failed++;
        }
        Summary = await repository.GetSummaryAsync();
        string rebootNote = pendingReboot > 0 ? $"（其中 {pendingReboot} 款将在重启后删除）" : "";
        ShowBanner($"批量卸载完成（{scopeLabel}）：成功卸载 {ok} 款{rebootNote}，跳过未安装 {skipped} 款，失败 {failed} 款。");
    }

    [RelayCommand]
    public async Task BatchImportToVaultAsync()
    {
        var (targets, scopeLabel) = GetBatchTargets(200);
        if (targets.Count == 0) { ShowBanner("当前没有可批量入库 Vault 的字体。"); return; }

        var uniquePaths = targets
            .Select(f => f.FilePath)
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (uniquePaths.Count == 0) { ShowBanner("所选字体文件不存在，无法入库 Vault。"); return; }

        await ImportFilesToVaultAsync(uniquePaths, $"批量入库托管库 Vault（{scopeLabel}）");
    }

    [RelayCommand]
    public async Task BatchFavoriteAsync() => await BatchSetFavoriteAsync(true);

    [RelayCommand]
    public async Task BatchUnfavoriteAsync() => await BatchSetFavoriteAsync(false);

    private async Task BatchSetFavoriteAsync(bool isFavorite)
    {
        var (targets, scopeLabel) = GetBatchTargets(200);
        if (targets.Count == 0) { ShowBanner("当前没有可操作的字体。"); return; }

        int changed = 0;
        foreach (var f in targets)
        {
            if (f.IsFavorite == isFavorite) continue;
            await repository.SetFavoriteAsync(f.Id, isFavorite);
            f.IsFavorite = isFavorite;
            changed++;
        }
        ShowBanner(isFavorite
            ? $"批量收藏完成（{scopeLabel}）：新增收藏 {changed} 款字体。"
            : $"批量取消收藏完成（{scopeLabel}）：已取消 {changed} 款收藏。");
    }

    public async Task BatchAddToCollectionAsync(long collectionId, string collectionName)
    {
        var (targets, scopeLabel) = GetBatchTargets(200);
        if (targets.Count == 0) { ShowBanner("当前没有可加入字体集的字体。"); return; }

        foreach (var f in targets)
        {
            await repository.AddFaceToCollectionAsync(collectionId, f.Id);
        }
        await RefreshMetadataCollectionsAsync();
        ShowBanner($"批量加入字体集完成（{scopeLabel}）：已将 {targets.Count} 款字体加入 “{collectionName}”。");
    }

    public async Task BatchAttachTagAsync(long tagId, string tagName)
    {
        var (targets, scopeLabel) = GetBatchTargets(200);
        if (targets.Count == 0) { ShowBanner("当前没有可贴标签的字体。"); return; }

        foreach (var f in targets)
        {
            await repository.AddTagToFaceAsync(f.Id, tagId);
        }
        if (SelectedFont is not null) await LoadTagsForSelectedAsync(SelectedFont.Id);
        ShowBanner($"批量贴标签完成（{scopeLabel}）：已为 {targets.Count} 款字体贴上 #{tagName}。");
    }

    [RelayCommand]
    public async Task BatchAddToCompareAsync()
    {
        var (targets, _) = GetBatchTargets(8);
        if (targets.Count == 0) { ShowBanner("当前没有可加入比较的字体。"); return; }

        int added = 0;
        foreach (var f in targets)
        {
            if (CompareFonts.Count >= 8) break;
            if (CompareFonts.Any(x => x.Id == f.Id)) continue;
            CompareFonts.Add(new FontFaceViewModel(f.Model, SampleText, PreviewFontSize));
            added++;
        }
        await NavigateToSectionAsync("compare");
        ShowBanner($"已批量加入 {added} 款字体到并排比较（当前共 {CompareFonts.Count}/8 款）。");
    }

    public async Task BatchConvertToWoffAsync(string outputDir)
    {
        var (targets, scopeLabel) = GetBatchTargets(100);
        if (targets.Count == 0 || string.IsNullOrWhiteSpace(outputDir)) return;

        Directory.CreateDirectory(outputDir);
        int ok = 0, skipped = 0, failed = 0;
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in targets)
        {
            if (!f.CanConvertToWoff || !seenPaths.Add(f.FilePath)) { skipped++; continue; }
            string baseName = Path.GetFileNameWithoutExtension(f.FilePath);
            string outPath = Path.Combine(outputDir, $"{baseName}.woff");
            var res = await editService.ConvertFormatAsync(f.FilePath, outPath, f.Model.FaceIndex);
            if (res.IsSuccess) ok++;
            else failed++;
        }
        ShowBanner($"批量转 WOFF 1.0 完成（{scopeLabel}）：成功 {ok} 个，跳过不支持/重复 {skipped} 个，失败 {failed} 个，输出目录：{outputDir}");
    }

    public async Task BatchExportSpecimenAsync(string outputPath)
    {
        var (targets, scopeLabel) = GetBatchTargets(80);
        if (targets.Count == 0) { ShowBanner("当前没有可导出的字体。"); return; }

        await specimenService.ExportHtmlSpecimenAsync(outputPath, targets.Select(f => f.Model).ToList(), SpecimenKind.Catalog, SampleText, PreviewFontSize);
        ShowBanner($"已批量导出字体样张（{scopeLabel}）至：{outputPath}");
    }

    public async Task BatchExportCsvAsync(string outputPath)
    {
        var (targets, scopeLabel) = GetBatchTargets(500);
        if (targets.Count == 0) { ShowBanner("当前没有可导出的字体。"); return; }

        await specimenService.ExportInventoryCsvAsync(outputPath, targets.Select(f => f.Model).ToList());
        ShowBanner($"已批量导出字体清单 CSV（{scopeLabel}）至：{outputPath}");
    }

    [RelayCommand]
    public async Task InstallCurrentUserAsync() => await InstallSelectedAsync(InstallScope.CurrentUser);

    [RelayCommand]
    public async Task InstallAllUsersAsync() => await InstallSelectedAsync(InstallScope.AllUsers);

    private async Task InstallSelectedAsync(InstallScope scope)
    {
        if (SelectedFont is not { } font) return;
        var res = await installService.InstallAsync(font.FilePath, font.Model.RegistryValueName ?? "", scope, overwrite: false);
        if (res.IsConflict)
        {
            ShowBanner($"安装冲突：{res.ErrorMessage}（可通过命令行 --overwrite 强制覆盖）");
            return;
        }
        if (res.IsSuccess)
        {
            font.ActivationState = scope == InstallScope.AllUsers ? ActivationState.InstalledMachine : ActivationState.InstalledUser;
            font.InstallScope = scope;
            Summary = await repository.GetSummaryAsync();
            ShowBanner($"安装成功（{(scope == InstallScope.AllUsers ? "所有用户" : "当前用户")}）：{res.InstalledPath}");
        }
        else ShowBanner(res.ErrorMessage ?? "安装失败");
    }

    [RelayCommand]
    public async Task UninstallSelectedAsync()
    {
        if (SelectedFont is not { } font || !font.CanUninstall) return;
        var res = await installService.UninstallAsync(font.FilePath, font.Model.RegistryValueName ?? "", font.InstallScope);
        if (res.IsSuccess)
        {
            font.ActivationState = ActivationState.Inactive;
            font.InstallScope = InstallScope.None;
            Summary = await repository.GetSummaryAsync();
            ShowBanner(res.PendingReboot ? res.ErrorMessage! : $"已卸载字体：{font.DisplayName}");
        }
        else ShowBanner(res.ErrorMessage ?? "卸载失败");
    }

    [RelayCommand]
    public async Task ToggleFavoriteSelectedAsync()
    {
        if (SelectedFont is not { } font) return;
        bool next = !font.IsFavorite;
        await repository.SetFavoriteAsync(font.Id, next);
        font.IsFavorite = next;
    }

    public async Task SetSelectedRatingAsync(int stars)
    {
        if (SelectedFont is not { } font) return;
        int clamped = Math.Clamp(stars, 0, 5);
        await repository.SetRatingAsync(font.Id, clamped);
        font.Rating = clamped;
        SelectedRatingValue = clamped;
    }

    [RelayCommand]
    public async Task CreateAndAttachTagAsync()
    {
        if (SelectedFont is not { } font || string.IsNullOrWhiteSpace(NewTagName)) return;
        long tagId = await repository.CreateTagAsync(NewTagName.Trim(), "#0067C0");
        await repository.AddTagToFaceAsync(font.Id, tagId);
        NewTagName = "";
        await RefreshMetadataCollectionsAsync();
        await LoadTagsForSelectedAsync(font.Id);
    }

    public async Task RemoveTagFromSelectedAsync(FontTag tag)
    {
        if (SelectedFont is not { } font) return;
        await repository.RemoveTagFromFaceAsync(font.Id, tag.Id);
        await LoadTagsForSelectedAsync(font.Id);
    }

    [RelayCommand]
    public void RevealSelectedInExplorer()
    {
        if (SelectedFont is not { } font || !File.Exists(font.FilePath)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{font.FilePath}\"") { UseShellExecute = true });
    }

    // ==================== VAULT, COMPARE, COLLECTIONS ====================

    [RelayCommand]
    public async Task ImportSelectedToVaultAsync()
    {
        if (SelectedFont is not { } font) return;
        await ImportFilesToVaultAsync([font.FilePath]);
    }

    public async Task ImportFilesToVaultAsync(IEnumerable<string> paths, string? label = null)
    {
        var vaultSrc = Sources.FirstOrDefault(s => s.Kind == "Vault");
        if (vaultSrc is null)
        {
            await scanService.ScanAllEnabledSourcesAsync();
            await RefreshMetadataCollectionsAsync();
            vaultSrc = Sources.FirstOrDefault(s => s.Kind == "Vault");
        }
        if (vaultSrc is null) return;

        int imported = 0, existed = 0, failed = 0;
        foreach (string p in paths)
        {
            if (!File.Exists(p)) continue;
            try
            {
                var (vaultPath, already) = await vaultService.ImportToVaultAsync(p);
                if (already) existed++; else imported++;
                await scanService.ScanSingleFileAsync(vaultPath, vaultSrc.Id);
            }
            catch
            {
                failed++;
            }
        }

        Summary = await repository.GetSummaryAsync();
        await QueryFontsAsync();
        string prefix = string.IsNullOrWhiteSpace(label) ? "托管库 (Vault) 导入完成" : $"{label}完成";
        string failSuffix = failed > 0 ? $"，失败 {failed} 个" : "";
        ShowBanner($"{prefix}：新增 {imported} 个，去重/已在库跳过 {existed} 个{failSuffix}。");
    }

    [RelayCommand]
    public void AddSelectedToCompare()
    {
        if (SelectedFont is not { } font) return;
        AddFaceToCompare(font.Model);
    }

    public void AddFaceToCompare(FontFaceRecord model)
    {
        if (CompareFonts.Any(f => f.Id == model.Id))
        {
            ShowBanner($"“{model.DisplayName}” 已在比较列表中。");
            return;
        }
        if (CompareFonts.Count >= 8)
        {
            ShowBanner("最多支持同时并排比较 8 款字体，请先移除部分对比项。");
            return;
        }
        CompareFonts.Add(new FontFaceViewModel(model, SampleText, PreviewFontSize));
        ShowBanner($"已将 “{model.DisplayName}” 加入比较列表（{CompareFonts.Count}/8）。");
    }

    [RelayCommand]
    public void RemoveFromCompare(FontFaceViewModel? item)
    {
        if (item is not null) CompareFonts.Remove(item);
    }

    [RelayCommand]
    public void ClearCompare() => CompareFonts.Clear();

    [RelayCommand]
    public async Task CreateCollectionAsync()
    {
        if (string.IsNullOrWhiteSpace(NewCollectionName)) return;
        await repository.CreateCollectionAsync(new FontCollection(0, NewCollectionName.Trim(), CollectionKind.Static));
        NewCollectionName = "";
        await RefreshMetadataCollectionsAsync();
        ShowBanner("已创建自定义字体集。");
    }

    public async Task AddSelectedToCollectionAsync(long collectionId)
    {
        if (SelectedFont is not { } font) return;
        await repository.AddFaceToCollectionAsync(collectionId, font.Id);
        await RefreshMetadataCollectionsAsync();
        ShowBanner($"已将 “{font.DisplayName}” 添加到字体集。");
    }

    // ==================== QUICKMATCH SIMILAR FONTS (OFFLINE) ====================

    public async Task LoadSimilarFontsAsync()
    {
        SimilarFonts.Clear();
        if (SelectedFont is not { } selected) return;

        var target = selected.Model;
        bool safeOnly = SimilarOnlySafeReplacements;
        var all = (await repository.QueryFacesAsync(new FontQueryFilter { Take = 3000 })).Items;
        var matches = await Task.Run(() => FontSimilarityEngine.FindSimilar(target, all, topK: 15, onlySafeOrLicensed: safeOnly));

        foreach (var m in matches)
        {
            var vm = new FontFaceViewModel(m.Face, SampleText, 22);
            SimilarFonts.Add(new SimilarFontViewModel(
                m.Face,
                $"{m.SimilarityScore:F0}%",
                m.MatchReasons,
                vm.RiskBadgeText,
                vm.WinUiFontFamily,
                SampleText.Length > 24 ? SampleText[..24] : SampleText));
        }
    }

    // ==================== DOCUMENT MISSING-FONT ANALYZER ====================

    public async Task CheckDocumentAsync(string documentPath)
    {
        if (string.IsNullOrWhiteSpace(documentPath) || !File.Exists(documentPath)) return;
        CheckedDocumentPath = documentPath;
        DocumentFontUsages.Clear();

        try
        {
            var result = await documentAnalyzer.AnalyzeDocumentAsync(documentPath);
            foreach (var u in result.Usages)
            {
                string statusText = u.Status switch
                {
                    DocumentFontStatus.Ready => "已就绪 (已安装/激活)",
                    DocumentFontStatus.ActivatableFromLibrary => "库中可一键激活",
                    _ => "本机缺失",
                };
                string matchedInfo = u.MatchedFace is { } mf
                    ? $"{mf.DisplayName} ({mf.VendorName})"
                    : "未在本地索引库中匹配到该字体";
                DocumentFontUsages.Add(new DocumentFontUsageViewModel(u.ReferencedName, u.Status, statusText, matchedInfo, u.SourceDetail, u.MatchedFace));
            }

            DocActivatableCount = result.ActivatableCount;
            DocCheckSummary = $"{Path.GetFileName(documentPath)} ({result.DocumentType}) · 共引用 {result.Usages.Count} 款字体：已就绪 {result.ReadyCount} · 库中可激活 {result.ActivatableCount} · 缺失 {result.MissingCount}";
        }
        catch (Exception ex)
        {
            DocCheckSummary = $"文档分析失败: {ex.Message}";
        }
    }

    [RelayCommand]
    public async Task ActivateAllDocumentFontsAsync()
    {
        int activated = 0;
        foreach (var u in DocumentFontUsages.Where(x => x.CanActivate).ToList())
        {
            if (u.MatchedFace is null) continue;
            var res = await installService.ActivateAsync(u.MatchedFace.FilePath, u.MatchedFace.Id);
            if (res.IsSuccess) activated++;
        }

        if (activated > 0 && !string.IsNullOrEmpty(CheckedDocumentPath))
        {
            Summary = await repository.GetSummaryAsync();
            await CheckDocumentAsync(CheckedDocumentPath);
            ShowBanner($"已一键会话激活文档所需的 {activated} 款字体！");
        }
    }

    public async Task ActivateSingleDocumentFontAsync(DocumentFontUsageViewModel item)
    {
        if (item.MatchedFace is null) return;
        var res = await installService.ActivateAsync(item.MatchedFace.FilePath, item.MatchedFace.Id);
        if (res.IsSuccess)
        {
            Summary = await repository.GetSummaryAsync();
            if (!string.IsNullOrEmpty(CheckedDocumentPath)) await CheckDocumentAsync(CheckedDocumentPath);
            ShowBanner($"已会话激活：{item.MatchedFace.DisplayName}");
        }
        else ShowBanner(res.ErrorMessage ?? "激活失败");
    }

    // ==================== EDITING & FORMAT CONVERSION ====================

    [RelayCommand]
    public async Task SaveEditedFontAsync(string? outputPath)
    {
        if (SelectedFont is not { } font || string.IsNullOrWhiteSpace(outputPath)) return;

        var updates = new Dictionary<NameId, string>();
        if (!string.IsNullOrWhiteSpace(EditFamilyName)) updates[NameId.Family] = EditFamilyName.Trim();
        if (!string.IsNullOrWhiteSpace(EditSubfamilyName)) updates[NameId.Subfamily] = EditSubfamilyName.Trim();
        if (!string.IsNullOrWhiteSpace(EditFullName)) updates[NameId.FullName] = EditFullName.Trim();
        if (!string.IsNullOrWhiteSpace(EditVersion)) updates[NameId.Version] = EditVersion.Trim();
        if (!string.IsNullOrWhiteSpace(EditCopyright)) updates[NameId.Copyright] = EditCopyright.Trim();

        ushort? fsType = null;
        if (EditModifyFsType)
        {
            fsType = EditFsTypeIndex switch
            {
                0 => 0x0000,
                1 => 0x0004,
                2 => 0x0008,
                3 => 0x0002,
                _ => null,
            };
        }

        var req = new FontEditRequest(
            SourcePath: font.FilePath,
            OutputPath: outputPath,
            FaceIndex: font.Model.FaceIndex,
            UpdatedNames: updates,
            NewFsType: fsType,
            AlsoUpdateChinese: !string.IsNullOrWhiteSpace(EditChineseFamilyName),
            ChineseFamilyName: EditChineseFamilyName.Trim(),
            ChineseFullName: $"{EditChineseFamilyName.Trim()} {EditSubfamilyName.Trim()}".Trim());

        var res = await editService.EditFontAsync(req, ActivePolicy.DefaultRole);
        ShowBanner(res.IsSuccess
            ? $"字体修改并重算校验和成功！已另存至：{res.OutputPath}"
            : res.ErrorMessage ?? "编辑字体失败");
    }

    public async Task ConvertSelectedFontAsync(string outputPath)
    {
        if (SelectedFont is not { } font || string.IsNullOrWhiteSpace(outputPath)) return;
        var res = await editService.ConvertFormatAsync(font.FilePath, outputPath, font.Model.FaceIndex);
        ShowBanner(res.IsSuccess
            ? $"字体格式转换并自校验成功：{res.OutputPath}"
            : res.ErrorMessage ?? "格式转换失败");
    }

    public async Task UnpackSelectedCollectionAsync(string outputDir)
    {
        if (SelectedFont is not { } font || !font.IsCollection) return;
        try
        {
            var files = await editService.UnpackCollectionAsync(font.FilePath, outputDir);
            ShowBanner($"TTC/OTC 拆包成功，共输出 {files.Count} 个独立字体文件至 {outputDir}");
        }
        catch (Exception ex)
        {
            ShowBanner($"拆包失败: {ex.Message}");
        }
    }

    // ==================== SPECIMEN & REPORT EXPORTS ====================

    public async Task ExportSpecimenAsync(string outputPath, SpecimenKind kind)
    {
        var targets = SelectedFont is not null && kind is SpecimenKind.Waterfall or SpecimenKind.CharacterMap or SpecimenKind.DetailSheet
            ? [SelectedFont.Model]
            : Fonts.Take(60).Select(f => f.Model).ToList();

        if (targets.Count == 0) { ShowBanner("当前没有可导出的字体。"); return; }
        await specimenService.ExportHtmlSpecimenAsync(outputPath, targets, kind, SampleText, PreviewFontSize);
        ShowBanner($"字体样张已导出至 {outputPath}（可在浏览器中直接打印或另存为 PDF）。");
    }

    public async Task ExportComplianceCsvAsync(string outputPath)
    {
        var allFaces = await QueryAllFacesPagedAsync();
        var lics = await repository.GetLicensesAsync();
        await specimenService.ExportComplianceReportCsvAsync(outputPath, allFaces, lics);
        ShowBanner($"企业字体合规报告已导出（共 {allFaces.Count:N0} 条）：{outputPath}");
    }

    public async Task ExportInventoryCsvAsync(string outputPath)
    {
        var allFaces = await QueryAllFacesPagedAsync();
        await specimenService.ExportInventoryCsvAsync(outputPath, allFaces);
        ShowBanner($"字体清单 CSV 已导出（共 {allFaces.Count:N0} 条）：{outputPath}");
    }

    // ==================== LICENSES & COMPLIANCE ====================

    [RelayCommand]
    public async Task AddLicenseAsync()
    {
        if (string.IsNullOrWhiteSpace(NewLicenseVendor) || string.IsNullOrWhiteSpace(NewLicenseNumber))
        {
            ShowBanner("请填写授权厂商名称和授权编号。");
            return;
        }

        var lic = new LicenseRecord(
            0, NewLicenseVendor.Trim(),
            string.IsNullOrWhiteSpace(NewLicenseProduct) ? "企业全套授权" : NewLicenseProduct.Trim(),
            NewLicenseNumber.Trim(),
            Math.Max(1, NewLicenseSeats),
            DateOnly.FromDateTime(DateTime.Today.AddYears(1)),
            "通过客户端合规中心登记",
            string.IsNullOrWhiteSpace(NewLicenseMatchPattern) ? NewLicenseVendor.Trim() : NewLicenseMatchPattern.Trim());

        await repository.UpsertLicenseAsync(lic);
        await repository.RecomputeComplianceAsync();
        await auditLog.WriteAsync(AuditAction.LicenseUpdate, null, $"{lic.Vendor} {lic.LicenseNumber}", lic);

        NewLicenseVendor = "";
        NewLicenseProduct = "";
        NewLicenseNumber = "";
        NewLicenseMatchPattern = "";

        await LoadComplianceAsync();
        Summary = await repository.GetSummaryAsync();
        ShowBanner("企业授权已登记，已完成全库合规状态重算。");
    }

    [RelayCommand]
    public async Task DeleteLicenseAsync(LicenseRecord? lic)
    {
        if (lic is null) return;
        await repository.DeleteLicenseAsync(lic.Id);
        await repository.RecomputeComplianceAsync();
        await LoadComplianceAsync();
        Summary = await repository.GetSummaryAsync();
    }

    public void SelectInspectorTab(string tab)
    {
        IsTabPreview = tab == "preview";
        IsTabKeyboard = tab == "keyboard";
        IsTabGlyphs = tab == "glyphs";
        IsTabSimilar = tab == "similar";
        IsTabMetadata = tab == "metadata";
        IsTabCoverage = tab == "coverage";
        IsTabEditor = tab == "editor";
    }

    public void SetPreviewTheme(string preset)
    {
        switch (preset)
        {
            case "dark":
                PreviewSurfaceColor = Color.FromArgb(255, 20, 22, 27);
                PreviewTextColor = Color.FromArgb(255, 243, 245, 248);
                break;
            case "cream":
                PreviewSurfaceColor = Color.FromArgb(255, 250, 246, 236);
                PreviewTextColor = Color.FromArgb(255, 36, 30, 22);
                break;
            default:
                PreviewSurfaceColor = Colors.White;
                PreviewTextColor = Color.FromArgb(255, 17, 19, 24);
                break;
        }
    }

    public void AppendCharToSample(string ch) => SampleText += ch;

    // ==================== ASYNC NON-BLOCKING DETAIL INSPECTOR ====================

    private async Task LoadSelectedFontDetailsAsync(FontFaceViewModel? vm)
    {
        _detailCts?.Cancel();
        _detailCts?.Dispose();
        _detailCts = new CancellationTokenSource();
        var ct = _detailCts.Token;

        MetadataRows.Clear();
        SelectedVariableAxes.Clear();
        CoverageRows.Clear();
        Glyphs.Clear();
        SimilarFonts.Clear();
        SelectedFontTags.Clear();
        _selectedRanges = [];
        SelectedGlyph = null;

        RebuildKeyboardLayout();
        if (vm is null) return;
        var m = vm.Model;

        SelectedRatingValue = vm.Rating;
        PreviewWeightOverride = Math.Clamp(m.Weight, 100, 900);
        EffectivePreviewWeight = Math.Clamp(m.Weight, 100, 900);
        EditFamilyName = m.FamilyName;
        EditSubfamilyName = m.SubfamilyName;
        EditFullName = m.FullName;
        EditChineseFamilyName = m.DisplayFamily;
        EditVersion = m.Version;
        EditCopyright = m.Copyright;
        EditModifyFsType = false;
        EditFsTypeIndex = (m.FsType & 0x000F) switch
        {
            0x0004 => 1,
            0x0008 => 2,
            0x0002 => 3,
            _ => 0,
        };

        MetadataRows.Add(new("完整名称", m.DisplayName));
        MetadataRows.Add(new("家族 / 子族", $"{m.DisplayFamily} / {m.DisplaySubfamily}"));
        MetadataRows.Add(new("PostScript 名称", m.PostScriptName));
        MetadataRows.Add(new("文件格式", $"{m.Format} ({vm.FileSizeLabel})"));
        MetadataRows.Add(new("自动分类", vm.CategoryLabel));
        MetadataRows.Add(new("字重 / 宽度 / 斜体", $"{m.Weight} / {m.Width} / {(m.IsItalic ? "斜体" : "常规")}"));
        MetadataRows.Add(new("等宽 / 可变 / 彩色", $"{(m.IsMonospace ? "是" : "否")} / {(m.IsVariable ? "是" : "否")} / {(m.IsColor ? "是" : "否")}"));
        MetadataRows.Add(new("字形数与度量", $"{m.GlyphCount:N0} 字形 · UPM {m.UnitsPerEm} · Asc {m.Ascender} / Desc {m.Descender}"));
        MetadataRows.Add(new("PANOSE 特征", m.Panose));
        MetadataRows.Add(new("支持脚本", m.Scripts));
        MetadataRows.Add(new("OpenType 特性", string.IsNullOrWhiteSpace(m.OpenTypeFeatures) ? "无" : m.OpenTypeFeatures));
        MetadataRows.Add(new("厂商 / ID", $"{m.VendorName} ({m.VendorId})"));
        MetadataRows.Add(new("设计师", m.Designer));
        MetadataRows.Add(new("版本", m.Version));
        MetadataRows.Add(new("嵌入权限 (fsType)", vm.FsTypeDescription));
        MetadataRows.Add(new("合规风险", vm.RiskBadgeText));
        MetadataRows.Add(new("版权声明", m.Copyright));
        MetadataRows.Add(new("文件路径", m.FilePath));
        MetadataRows.Add(new("SHA-256", m.Sha256));

        await LoadTagsForSelectedAsync(m.Id);

        // Parse cmap/fvar/coverage on background thread so large 40MB+ CJK fonts never stall UI
        if (File.Exists(m.FilePath))
        {
            try
            {
                var parsed = await Task.Run(() => OpenTypeParser.ParseFile(m.FilePath), ct);
                if (ct.IsCancellationRequested) return;

                if (m.FaceIndex < parsed.Faces.Count)
                {
                    var pf = parsed.Faces[m.FaceIndex];
                    _selectedRanges = pf.UnicodeRanges;
                    foreach (var axis in pf.VariableAxes) SelectedVariableAxes.Add(axis);

                    var covReport = await Task.Run(() => CmapParser.BuildDetailedCoverageReport(pf.UnicodeRanges), ct);
                    if (ct.IsCancellationRequested) return;

                    foreach (var cov in covReport)
                    {
                        CoverageRows.Add(new CoverageRowViewModel(
                            cov.Name,
                            $"{cov.PresentCount:N0} / {cov.TotalCount:N0} ({cov.Percentage:F1}%)",
                            cov.Percentage,
                            string.IsNullOrEmpty(cov.MissingSample) ? "完整覆盖" : $"缺失示例: {cov.MissingSample}"));
                    }
                }
            }
            catch (OperationCanceledException) { return; }
            catch { }
        }

        if (ct.IsCancellationRequested) return;
        RebuildGlyphGrid();
        await LoadSimilarFontsAsync();
    }

    private void RebuildKeyboardLayout()
    {
        KeyboardRow1.Clear();
        KeyboardRow2.Clear();
        KeyboardRow3.Clear();
        KeyboardRow4.Clear();
        if (SelectedFont is null) return;

        var ff = SelectedFont.WinUiFontFamily;
        var rows = IsKeyboardShift ? KeyboardRowsShift : KeyboardRowsNormal;
        FillKeyRow(KeyboardRow1, rows[0], ff);
        FillKeyRow(KeyboardRow2, rows[1], ff);
        FillKeyRow(KeyboardRow3, rows[2], ff);
        FillKeyRow(KeyboardRow4, rows[3], ff);
    }

    private static void FillKeyRow(ObservableCollection<KeyboardKeyViewModel> target, string chars, FontFamily ff)
    {
        foreach (char c in chars)
        {
            string s = c.ToString();
            target.Add(new KeyboardKeyViewModel(s, s, ff));
        }
    }

    private void RebuildGlyphGrid()
    {
        Glyphs.Clear();
        if (SelectedFont is null || SelectedUnicodeBlock is null || _selectedRanges.Count == 0) return;

        var ff = SelectedFont.WinUiFontFamily;
        var cps = CmapParser.GetCodepointsInRange(_selectedRanges, SelectedUnicodeBlock.Start, SelectedUnicodeBlock.End, maxCount: 600);
        foreach (int cp in cps)
        {
            string ch = char.ConvertFromUtf32(cp);
            string utf8 = BitConverter.ToString(Encoding.UTF8.GetBytes(ch)).Replace('-', ' ');
            Glyphs.Add(new GlyphItemViewModel(cp, ch, $"U+{cp:X4}", utf8, ff));
        }
        if (Glyphs.Count > 0) SelectedGlyph = Glyphs[0];
    }

    private async Task LoadTagsForSelectedAsync(long faceId)
    {
        SelectedFontTags.Clear();
        foreach (var t in await repository.GetTagsForFaceAsync(faceId)) SelectedFontTags.Add(t);
    }

    private async Task LoadDuplicatesAndCorruptedAsync()
    {
        DuplicateGroups.Clear();
        var dups = await repository.GetDuplicateGroupsAsync();
        foreach (var d in dups)
        {
            string title = d.MatchType == "ExactHash" ? $"完全相同文件 (SHA-256: {d.Key}…)" : $"同 PostScript 名冲突 ({d.Key})";
            DuplicateGroups.Add(new DuplicateGroupViewModel(title, $"共 {d.Faces.Count} 个副本/版本", d.Faces));
        }

        CorruptedFaces.Clear();
        foreach (var b in await repository.GetCorruptedFacesAsync()) CorruptedFaces.Add(b);
    }

    private async Task LoadComplianceAsync()
    {
        Licenses.Clear();
        foreach (var l in await repository.GetLicensesAsync()) Licenses.Add(l);
        Summary = await repository.GetSummaryAsync();
    }

    private async Task LoadAuditAsync()
    {
        AuditLogs.Clear();
        foreach (var a in await auditLog.GetRecentAsync(200)) AuditLogs.Add(a);
        var verification = await repository.VerifyAuditChainAsync();
        AuditChainIsIntact = verification.IsValid;
        AuditChainStatusText = verification.Message;
    }

    private async Task RefreshMetadataCollectionsAsync()
    {
        Collections.Clear();
        foreach (var c in await repository.GetCollectionsAsync()) Collections.Add(c);
        AllTags.Clear();
        foreach (var t in await repository.GetTagsAsync()) AllTags.Add(t);
        Sources.Clear();
        foreach (var s in await repository.GetSourcesAsync()) Sources.Add(s);
    }

    public void ShowBanner(string message)
    {
        InfoBannerMessage = message;
        IsInfoBannerOpen = true;
        StatusMessage = message;
    }

    public void Dispose()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _queryCts?.Cancel();
        _queryCts?.Dispose();
        _detailCts?.Cancel();
        _detailCts?.Dispose();
        watcherService.Dispose();
    }
}
