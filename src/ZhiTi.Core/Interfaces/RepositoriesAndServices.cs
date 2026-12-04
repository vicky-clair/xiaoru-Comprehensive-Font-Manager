using ZhiTi.Core.Models;

namespace ZhiTi.Core.Interfaces;

/// <summary>
/// 本地字体索引与元数据持久化仓储接口（SQLite + FTS5 trigram）。
/// </summary>
public interface IFontRepository
{
    /// <summary>初始化数据库结构、WAL 模式、索引及幂等字段迁移。</summary>
    Task InitializeAsync(CancellationToken ct = default);

    // 字体源管理
    Task<IReadOnlyList<FontSource>> GetSourcesAsync(CancellationToken ct = default);
    Task<long> UpsertSourceAsync(FontSource source, CancellationToken ct = default);
    Task DeleteSourceAsync(long sourceId, CancellationToken ct = default);
    Task UpdateSourceScannedAsync(long sourceId, DateTimeOffset scannedAt, CancellationToken ct = default);

    // 字体文件与字面记录
    Task<FontFileRecord?> GetFileByPathAsync(string path, CancellationToken ct = default);
    Task<IReadOnlyList<FontFileRecord>> GetFilesBySourceAsync(long sourceId, CancellationToken ct = default);
    /// <summary>写入或更新单个字体文件及其全部字面记录，返回字面主键列表。</summary>
    Task<IReadOnlyList<long>> UpsertFileWithFacesAsync(FontFileRecord file, IReadOnlyList<FontFaceRecord> faces, CancellationToken ct = default);
    Task DeleteFileAsync(long fileId, CancellationToken ct = default);

    /// <summary>按多维筛选条件、排序与分页检索字体字面。</summary>
    Task<FontQueryResult> QueryFacesAsync(FontQueryFilter filter, CancellationToken ct = default);
    Task<FontFaceRecord?> GetFaceByIdAsync(long faceId, CancellationToken ct = default);
    Task SetFavoriteAsync(long faceId, bool isFavorite, CancellationToken ct = default);
    Task SetAutoActivateAsync(long faceId, bool autoActivate, CancellationToken ct = default);
    Task<IReadOnlyList<FontFaceRecord>> GetAutoActivateFacesAsync(CancellationToken ct = default);
    /// <summary>启动初始化时重置上次进程残留的会话级临时激活状态。</summary>
    Task ResetSessionActivationsAsync(CancellationToken ct = default);
    Task SetRatingAsync(long faceId, int rating, CancellationToken ct = default);
    Task UpdateActivationStateAsync(long faceId, ActivationState state, InstallScope scope, string? registryValueName, CancellationToken ct = default);
    Task SyncInstalledStatesAsync(IReadOnlyDictionary<string, (InstallScope Scope, string RegistryName)> installedByPath, CancellationToken ct = default);

    // 重复与损坏检测
    Task<IReadOnlyList<DuplicateGroup>> GetDuplicateGroupsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<FontFaceRecord>> GetCorruptedFacesAsync(CancellationToken ct = default);

    // 字体集与标签
    Task<IReadOnlyList<FontCollection>> GetCollectionsAsync(CancellationToken ct = default);
    Task<long> CreateCollectionAsync(FontCollection collection, CancellationToken ct = default);
    Task DeleteCollectionAsync(long collectionId, CancellationToken ct = default);
    Task AddFaceToCollectionAsync(long collectionId, long faceId, CancellationToken ct = default);
    Task RemoveFaceFromCollectionAsync(long collectionId, long faceId, CancellationToken ct = default);
    Task<IReadOnlyList<long>> GetFaceIdsInCollectionAsync(long collectionId, CancellationToken ct = default);

    Task<IReadOnlyList<FontTag>> GetTagsAsync(CancellationToken ct = default);
    Task<long> CreateTagAsync(string name, string colorHex, CancellationToken ct = default);
    Task AddTagToFaceAsync(long faceId, long tagId, CancellationToken ct = default);
    Task RemoveTagFromFaceAsync(long faceId, long tagId, CancellationToken ct = default);
    Task<IReadOnlyList<FontTag>> GetTagsForFaceAsync(long faceId, CancellationToken ct = default);

    // 企业授权与合规重算
    Task<IReadOnlyList<LicenseRecord>> GetLicensesAsync(CancellationToken ct = default);
    Task<long> UpsertLicenseAsync(LicenseRecord license, CancellationToken ct = default);
    Task DeleteLicenseAsync(long licenseId, CancellationToken ct = default);
    Task RecomputeComplianceAsync(CancellationToken ct = default);

    // 防篡改审计日志
    Task WriteAuditAsync(AuditLogEntry entry, CancellationToken ct = default);
    Task<IReadOnlyList<AuditLogEntry>> GetAuditLogsAsync(int take = 200, CancellationToken ct = default);
    /// <summary>逐条校验审计日志表的 SHA-256 哈希链完整性。</summary>
    Task<AuditChainVerification> VerifyAuditChainAsync(CancellationToken ct = default);

    // 统计摘要
    Task<LibrarySummary> GetSummaryAsync(CancellationToken ct = default);
}

/// <summary>字体库实时统计摘要。</summary>
public sealed record LibrarySummary(
    int TotalFaces,
    int TotalFiles,
    int InstalledCount,
    int ActivatedCount,
    int CorruptedCount,
    int HighRiskCount,
    int VariableCount);

/// <summary>企业组策略与 Windows 安全缓解策略读取接口。</summary>
public interface IPolicyProvider
{
    EnterprisePolicy GetCurrentPolicy();
    bool IsUntrustedFontBlockingEnabled();
}

/// <summary>安全审计日志记录与查询服务接口。</summary>
public interface IAuditLog
{
    Task WriteAsync(AuditAction action, long? faceId, string targetName, object? detail = null, CancellationToken ct = default);
    Task<IReadOnlyList<AuditLogEntry>> GetRecentAsync(int take = 200, CancellationToken ct = default);
}

/// <summary>Windows 字体安装、卸载与会话级临时激活服务接口。</summary>
public interface IFontInstallService
{
    Task<InstallResult> InstallAsync(string filePath, string registryValueName, InstallScope scope, bool overwrite = false, CancellationToken ct = default);
    Task<InstallResult> UninstallAsync(string installedPath, string registryValueName, InstallScope scope, CancellationToken ct = default);
    Task<ActivationResult> ActivateAsync(string filePath, long? faceId = null, CancellationToken ct = default);
    Task<ActivationResult> DeactivateAsync(string filePath, long? faceId = null, CancellationToken ct = default);
    IReadOnlyDictionary<string, (InstallScope Scope, string RegistryName)> EnumerateInstalledFonts();
    bool IsSessionActivated(string filePath);
}

/// <summary>并行增量字体扫描与索引服务接口。</summary>
public interface IFontScanService
{
    Task<ScanProgress> ScanSourceAsync(FontSource source, IProgress<ScanProgress>? progress = null, CancellationToken ct = default);
    Task<ScanProgress> ScanAllEnabledSourcesAsync(IProgress<ScanProgress>? progress = null, CancellationToken ct = default);
    Task<FontFaceRecord?> ScanSingleFileAsync(string path, long sourceId, CancellationToken ct = default);
}

/// <summary>字体元数据无损编辑、TTC/OTC 拆包与 WOFF 1.0 格式转换服务接口。</summary>
public interface IFontEditService
{
    Task<FontEditResult> EditFontAsync(FontEditRequest request, EnterpriseRole callerRole, CancellationToken ct = default);
    Task<IReadOnlyList<string>> UnpackCollectionAsync(string ttcPath, string outputDirectory, CancellationToken ct = default);
    Task<FontEditResult> ConvertFormatAsync(string sourcePath, string outputPath, int faceIndex = 0, CancellationToken ct = default);
}

/// <summary>纯本地离线文档缺字分析服务接口（支持 Office / PDF / SVG / HTML / CSS）。</summary>
public interface IDocumentFontAnalyzer
{
    Task<DocumentFontCheckResult> AnalyzeDocumentAsync(string documentPath, CancellationToken ct = default);
}

/// <summary>SHA-256 内容寻址托管字体库（Vault）服务接口。</summary>
public interface IVaultService
{
    string VaultDirectory { get; }
    Task<(string VaultPath, bool AlreadyExisted)> ImportToVaultAsync(string sourcePath, CancellationToken ct = default);
}

/// <summary>可打印 HTML 样张与 Excel 兼容 CSV 报表导出服务接口。</summary>
public interface ISpecimenExportService
{
    string GenerateHtmlSpecimen(IReadOnlyList<FontFaceRecord> faces, SpecimenKind kind, string sampleText, double fontSize = 36);
    Task ExportHtmlSpecimenAsync(string outputPath, IReadOnlyList<FontFaceRecord> faces, SpecimenKind kind, string sampleText, double fontSize = 36, CancellationToken ct = default);
    Task ExportInventoryCsvAsync(string outputPath, IReadOnlyList<FontFaceRecord> faces, CancellationToken ct = default);
    Task ExportComplianceReportCsvAsync(string outputPath, IReadOnlyList<FontFaceRecord> faces, IReadOnlyList<LicenseRecord> licenses, CancellationToken ct = default);
}
