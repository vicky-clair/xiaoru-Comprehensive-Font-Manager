using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;
using ZhiTi.App.ViewModels;
using ZhiTi.Core.Models;

namespace ZhiTi.App.Views;

/// <summary>
/// 主工作台页面后台逻辑：处理文件/目录选择器、浅深色主题联动、拖拽入库 Vault 或拖拽文档缺字检测及 PNG 快照导出。
/// </summary>
public sealed partial class ShellPage : Page
{
    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".docx", ".pptx", ".xlsx", ".pdf", ".svg", ".html", ".htm", ".css",
    };

    public MainViewModel ViewModel { get; }
    public UIElement TitleBarElement => AppTitleBar;
    public Func<nint>? WindowHandleProvider { get; set; }
    public Action<ElementTheme>? OnThemeApplied { get; set; }

    public ShellPage()
    {
        ViewModel = App.GetService<MainViewModel>();
        InitializeComponent();
        ActualThemeChanged += (_, _) =>
        {
            bool isDark = ActualTheme == ElementTheme.Dark;
            SyncThemeVisuals(isDark);
            OnThemeApplied?.Invoke(isDark ? ElementTheme.Dark : ElementTheme.Light);
        };
        Loaded += async (_, _) =>
        {
            bool isDark = ActualTheme == ElementTheme.Dark;
            SyncThemeVisuals(isDark);
            OnThemeApplied?.Invoke(isDark ? ElementTheme.Dark : ElementTheme.Light);
            await ViewModel.InitializeAsync();
        };
    }

    private nint GetHwnd() => WindowHandleProvider?.Invoke() ?? 0;

    private async void MainNav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: string tag })
        {
            await ViewModel.NavigateToSectionAsync(tag);
        }
    }

    private async void AddFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null) await ViewModel.AddFolderSourceAndScanAsync(folder.Path);
    }

    private async void PickDocumentToCheck_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        foreach (string ext in DocumentExtensions) picker.FileTypeFilter.Add(ext);
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var file = await picker.PickSingleFileAsync();
        if (file is not null) await ViewModel.CheckDocumentAsync(file.Path);
    }

    private async void ActivateSingleDocFont_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DocumentFontUsageViewModel item })
            await ViewModel.ActivateSingleDocumentFontAsync(item);
    }

    private async void SaveEditedFont_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedFont is not { } font) return;
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = $"{font.DisplayFamily}_edited",
        };
        string ext = font.Model.Format == FontFormat.OpenTypeCff ? ".otf" : ".ttf";
        picker.FileTypeChoices.Add("OpenType / TrueType 字体", [ext]);
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var file = await picker.PickSaveFileAsync();
        if (file is not null) await ViewModel.SaveEditedFontAsync(file.Path);
    }

    private async void ConvertToWoff_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedFont is not { } font) return;
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = font.DisplayFamily,
        };
        picker.FileTypeChoices.Add("WOFF 1.0 网页字体", [".woff"]);
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var file = await picker.PickSaveFileAsync();
        if (file is not null) await ViewModel.ConvertSelectedFontAsync(file.Path);
    }

    private async void ConvertWoffToSfnt_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedFont is not { } font) return;
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = font.DisplayFamily,
        };
        picker.FileTypeChoices.Add("TrueType 字体", [".ttf"]);
        picker.FileTypeChoices.Add("OpenType 字体", [".otf"]);
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var file = await picker.PickSaveFileAsync();
        if (file is not null) await ViewModel.ConvertSelectedFontAsync(file.Path);
    }

    private async void UnpackCollection_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null) await ViewModel.UnpackSelectedCollectionAsync(folder.Path);
    }

    private async void ExportPreviewPng_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedFont is not { } font) return;
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            SuggestedFileName = $"{font.DisplayFamily}_preview",
        };
        picker.FileTypeChoices.Add("PNG 高清图像 (192 DPI)", [".png"]);
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var file = await picker.PickSaveFileAsync();
        if (file is not null)
        {
            await MainPreviewCanvas.ExportPngAsync(file.Path);
            ViewModel.ShowBanner($"高清 PNG 预览图已导出至：{file.Path}");
        }
    }

    private async void ExportCatalog_Click(object sender, RoutedEventArgs e) =>
        await PickAndExportSpecimenAsync(SpecimenKind.Catalog, "Xiaoru_FontCatalog");

    private async void ExportWaterfall_Click(object sender, RoutedEventArgs e) =>
        await PickAndExportSpecimenAsync(SpecimenKind.Waterfall, "Xiaoru_Waterfall");

    private async void ExportCharMap_Click(object sender, RoutedEventArgs e) =>
        await PickAndExportSpecimenAsync(SpecimenKind.CharacterMap, "Xiaoru_CharacterMap");

    private async void ExportDetailSheet_Click(object sender, RoutedEventArgs e) =>
        await PickAndExportSpecimenAsync(SpecimenKind.DetailSheet, "Xiaoru_FontDetail");

    private async Task PickAndExportSpecimenAsync(SpecimenKind kind, string defaultName)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = defaultName,
        };
        picker.FileTypeChoices.Add("可打印 HTML 样张", [".html"]);
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var file = await picker.PickSaveFileAsync();
        if (file is not null) await ViewModel.ExportSpecimenAsync(file.Path, kind);
    }

    private async void ExportInventoryCsv_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = "Xiaoru_FontInventory",
        };
        picker.FileTypeChoices.Add("CSV 表格 (Excel)", [".csv"]);
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var file = await picker.PickSaveFileAsync();
        if (file is not null) await ViewModel.ExportInventoryCsvAsync(file.Path);
    }

    private async void ExportComplianceCsv_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = "Xiaoru_ComplianceReport",
        };
        picker.FileTypeChoices.Add("CSV 企业合规报告", [".csv"]);
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var file = await picker.PickSaveFileAsync();
        if (file is not null) await ViewModel.ExportComplianceCsvAsync(file.Path);
    }

    private void PresetSample_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: string s } && int.TryParse(s, out int idx) && idx < ViewModel.SamplePresets.Count)
            ViewModel.SampleText = ViewModel.SamplePresets[idx];
    }

    private void PreviewTheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string preset }) ViewModel.SetPreviewTheme(preset);
    }

    private void AppTheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string theme } && Enum.TryParse<ElementTheme>(theme, out var et))
            ApplyTheme(et);
    }

    private void QuickToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        bool isDark = ActualTheme == ElementTheme.Dark;
        ApplyTheme(isDark ? ElementTheme.Light : ElementTheme.Dark);
    }

    private void ApplyTheme(ElementTheme theme)
    {
        // 关键：必须设置在 Page 根元素上（而非内部 Grid），否则 NavigationView、DataTemplate、ComboBox 与 TextBlock 会保留旧主题的白色/黑色文字导致“白底白字”！
        RequestedTheme = theme;
        RootGrid.RequestedTheme = theme;
        bool willBeDark = theme == ElementTheme.Dark || (theme == ElementTheme.Default && ActualTheme == ElementTheme.Dark);
        SyncThemeVisuals(willBeDark);
        OnThemeApplied?.Invoke(willBeDark ? ElementTheme.Dark : ElementTheme.Light);
    }

    private void SyncThemeVisuals(bool isDark)
    {
        ThemeToggleIcon.Glyph = isDark ? "\uE706" : "\uE708";
        ThemeToggleLabel.Text = isDark ? "浅色" : "深色";
        FontFaceViewModel.SetGlobalDarkMode(isDark);
        ViewModel.RefreshAllThemeBindings();
        ViewModel.SetPreviewTheme(isDark ? "dark" : "light");
    }

    private void InspectorTab_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tab })
            ViewModel.SelectInspectorTab(tab);
    }

    private void KeyboardKey_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string ch }) ViewModel.AppendCharToSample(ch);
    }

    private void AddSimilarToCompare_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: FontFaceRecord face }) ViewModel.AddFaceToCompare(face);
    }

    private async void FontRating_ValueChanged(RatingControl sender, object args)
    {
        int rating = sender.Value < 0 ? 0 : (int)Math.Round(sender.Value);
        if (ViewModel.SelectedFont is not null && rating != ViewModel.SelectedFont.Rating)
        {
            await ViewModel.SetSelectedRatingAsync(rating);
        }
    }

    private async void RemoveTagFromFont_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: FontTag tag }) await ViewModel.RemoveTagFromSelectedAsync(tag);
    }

    private async void CollectionChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: long id }) await ViewModel.NavigateToSectionAsync($"col:{id}");
    }

    private async void TagChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: long id }) await ViewModel.NavigateToSectionAsync($"tag:{id}");
    }

    private async void ClearCollectionFilter_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.NavigateToSectionAsync("all");

    private void AddToCollectionFlyout_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement anchor) return;
        var flyout = new MenuFlyout();
        foreach (var col in ViewModel.Collections.Where(c => c.Kind == CollectionKind.Static))
        {
            var item = new MenuFlyoutItem { Text = col.Name };
            long cid = col.Id;
            item.Click += async (_, _) => await ViewModel.AddSelectedToCollectionAsync(cid);
            flyout.Items.Add(item);
        }
        if (flyout.Items.Count == 0)
            flyout.Items.Add(new MenuFlyoutItem { Text = "请先在上方创建自定义字体集", IsEnabled = false });
        flyout.ShowAt(anchor);
    }

    private void BatchMenuFlyout_Opening(object sender, object e)
    {
        // 动态填充「批量加入自定义字体集」子菜单
        BatchAddToCollectionSubItem.Items.Clear();
        foreach (var col in ViewModel.Collections.Where(c => c.Kind == CollectionKind.Static))
        {
            var item = new MenuFlyoutItem { Text = col.Name };
            long cid = col.Id;
            string cname = col.Name;
            item.Click += async (_, _) => await ViewModel.BatchAddToCollectionAsync(cid, cname);
            BatchAddToCollectionSubItem.Items.Add(item);
        }
        if (BatchAddToCollectionSubItem.Items.Count == 0)
            BatchAddToCollectionSubItem.Items.Add(new MenuFlyoutItem { Text = "请先在下方创建自定义字体集", IsEnabled = false });

        // 动态填充「批量贴标签」子菜单
        BatchAttachTagSubItem.Items.Clear();
        foreach (var tag in ViewModel.AllTags)
        {
            var item = new MenuFlyoutItem { Text = $"#{tag.Name}" };
            long tid = tag.Id;
            string tname = tag.Name;
            item.Click += async (_, _) => await ViewModel.BatchAttachTagAsync(tid, tname);
            BatchAttachTagSubItem.Items.Add(item);
        }
        if (BatchAttachTagSubItem.Items.Count == 0)
            BatchAttachTagSubItem.Items.Add(new MenuFlyoutItem { Text = "请先在右侧「详情」页创建至少一个标签", IsEnabled = false });
    }

    private async void BatchPickFilesToVault_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        foreach (string ext in new[] { ".ttf", ".otf", ".ttc", ".otc", ".woff", ".woff2" })
            picker.FileTypeFilter.Add(ext);
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var files = await picker.PickMultipleFilesAsync();
        if (files is { Count: > 0 })
        {
            await ViewModel.ImportFilesToVaultAsync(files.Select(f => f.Path), "多选文件导入托管库 Vault");
        }
    }

    private async void BatchConvertWoff_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null) await ViewModel.BatchConvertToWoffAsync(folder.Path);
    }

    private async void BatchExportSpecimen_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = "Xiaoru_BatchSpecimen",
        };
        picker.FileTypeChoices.Add("可打印 HTML 样张", [".html"]);
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var file = await picker.PickSaveFileAsync();
        if (file is not null) await ViewModel.BatchExportSpecimenAsync(file.Path);
    }

    private async void BatchExportCsv_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = "Xiaoru_BatchInventory",
        };
        picker.FileTypeChoices.Add("CSV 表格 (Excel)", [".csv"]);
        InitializeWithWindow.Initialize(picker, GetHwnd());

        var file = await picker.PickSaveFileAsync();
        if (file is not null) await ViewModel.BatchExportCsvAsync(file.Path);
    }

    private void CopyGlyph_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedGlyph is not { } g) return;
        var pkg = new DataPackage();
        pkg.SetText(g.Character);
        Clipboard.SetContent(pkg);
    }

    private void RemoveCompareItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: FontFaceViewModel item }) ViewModel.RemoveFromCompare(item);
    }

    private async void DeleteLicense_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LicenseRecord lic }) await ViewModel.DeleteLicenseAsync(lic);
    }

    private async void DeleteSource_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: FontSource src }) await ViewModel.DeleteSourceAsync(src);
    }

    private void RootGrid_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "拖放字体入库 Vault，或拖放 Office/PDF/SVG/CSS 检测缺字";
    }

    private async void RootGrid_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        var files = items.OfType<StorageFile>().Select(f => f.Path).ToList();

        var fontPaths = files
            .Where(p => Path.GetExtension(p).ToLowerInvariant() is ".ttf" or ".otf" or ".ttc" or ".otc" or ".woff" or ".woff2")
            .ToList();
        if (fontPaths.Count > 0)
        {
            await ViewModel.ImportFilesToVaultAsync(fontPaths);
        }

        string? docPath = files.FirstOrDefault(p => DocumentExtensions.Contains(Path.GetExtension(p)));
        if (docPath is not null)
        {
            await ViewModel.NavigateToSectionAsync("doccheck");
            await ViewModel.CheckDocumentAsync(docPath);
        }
    }
}
