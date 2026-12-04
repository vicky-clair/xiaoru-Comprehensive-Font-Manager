using ZhiTi.Core.Models;

namespace ZhiTi.Core.Interfaces;

public interface IFontRepository
{
    Task InitializeAsync(CancellationToken ct = default);

    // Sources
    Task<IReadOnlyList<FontSource>> GetSourcesAsync(CancellationToken ct = default);
    Task<long> UpsertSourceAsync(FontSource source, CancellationToken ct = default);
    Task DeleteSourceAsync(long sourceId, CancellationToken ct = default);
    Task UpdateSourceScannedAsync(long sourceId, DateTimeOffset scannedAt, CancellationToken ct = default);

    // Files & Faces
    Task<FontFileRecord?> GetFileByPathAsync(string path, CancellationToken ct = default);
    Task<IReadOnlyList<FontFileRecord>> GetFilesBySourceAsync(long sourceId, CancellationToken ct = default);
    Task<IReadOnlyList<long>> UpsertFileWithFacesAsync(FontFileRecord file, IReadOnlyList<FontFaceRecord> faces, CancellationToken ct = default);
    Task DeleteFileAsync(long fileId, CancellationToken ct = default);

    Task<FontQueryResult> QueryFacesAsync(FontQueryFilter filter, CancellationToken ct = default);
    Task<FontFaceRecord?> GetFaceByIdAsync(long faceId, CancellationToken ct = default);
    Task SetFavoriteAsync(long faceId, bool isFavorite, CancellationToken ct = default);
    Task SetAutoActivateAsync(long faceId, bool autoActivate, CancellationToken ct = default);
    Task<IReadOnlyList<FontFaceRecord>> GetAutoActivateFacesAsync(CancellationToken ct = default);
    Task ResetSessionActivationsAsync(CancellationToken ct = default);
    Task SetRatingAsync(long faceId, int rating, CancellationToken ct = default);
    Task UpdateActivationStateAsync(long faceId, ActivationState state, InstallScope scope, string? registryValueName, CancellationToken ct = default);
    Task SyncInstalledStatesAsync(IReadOnlyDictionary<string, (InstallScope Scope, string RegistryName)> installedByPath, CancellationToken ct = default);

    // Duplicates & Corrupted
    Task<IReadOnlyList<DuplicateGroup>> GetDuplicateGroupsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<FontFaceRecord>> GetCorruptedFacesAsync(CancellationToken ct = default);

    // Collections & Tags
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

    // Licenses & Compliance
    Task<IReadOnlyList<LicenseRecord>> GetLicensesAsync(CancellationToken ct = default);
    Task<long> UpsertLicenseAsync(LicenseRecord license, CancellationToken ct = default);
    Task DeleteLicenseAsync(long licenseId, CancellationToken ct = default);
    Task RecomputeComplianceAsync(CancellationToken ct = default);

    // Audit Log
    Task WriteAuditAsync(AuditLogEntry entry, CancellationToken ct = default);
    Task<IReadOnlyList<AuditLogEntry>> GetAuditLogsAsync(int take = 200, CancellationToken ct = default);
    Task<AuditChainVerification> VerifyAuditChainAsync(CancellationToken ct = default);

    // Stats
    Task<LibrarySummary> GetSummaryAsync(CancellationToken ct = default);
}

public sealed record LibrarySummary(
    int TotalFaces,
    int TotalFiles,
    int InstalledCount,
    int ActivatedCount,
    int CorruptedCount,
    int HighRiskCount,
    int VariableCount);

public interface IPolicyProvider
{
    EnterprisePolicy GetCurrentPolicy();
    bool IsUntrustedFontBlockingEnabled();
}

public interface IAuditLog
{
    Task WriteAsync(AuditAction action, long? faceId, string targetName, object? detail = null, CancellationToken ct = default);
    Task<IReadOnlyList<AuditLogEntry>> GetRecentAsync(int take = 200, CancellationToken ct = default);
}

public interface IFontInstallService
{
    Task<InstallResult> InstallAsync(string filePath, string registryValueName, InstallScope scope, bool overwrite = false, CancellationToken ct = default);
    Task<InstallResult> UninstallAsync(string installedPath, string registryValueName, InstallScope scope, CancellationToken ct = default);
    Task<ActivationResult> ActivateAsync(string filePath, long? faceId = null, CancellationToken ct = default);
    Task<ActivationResult> DeactivateAsync(string filePath, long? faceId = null, CancellationToken ct = default);
    IReadOnlyDictionary<string, (InstallScope Scope, string RegistryName)> EnumerateInstalledFonts();
    bool IsSessionActivated(string filePath);
}

public interface IFontScanService
{
    Task<ScanProgress> ScanSourceAsync(FontSource source, IProgress<ScanProgress>? progress = null, CancellationToken ct = default);
    Task<ScanProgress> ScanAllEnabledSourcesAsync(IProgress<ScanProgress>? progress = null, CancellationToken ct = default);
    Task<FontFaceRecord?> ScanSingleFileAsync(string path, long sourceId, CancellationToken ct = default);
}

public interface IFontEditService
{
    Task<FontEditResult> EditFontAsync(FontEditRequest request, EnterpriseRole callerRole, CancellationToken ct = default);
    Task<IReadOnlyList<string>> UnpackCollectionAsync(string ttcPath, string outputDirectory, CancellationToken ct = default);
    Task<FontEditResult> ConvertFormatAsync(string sourcePath, string outputPath, int faceIndex = 0, CancellationToken ct = default);
}

public interface IDocumentFontAnalyzer
{
    Task<DocumentFontCheckResult> AnalyzeDocumentAsync(string documentPath, CancellationToken ct = default);
}

public interface IVaultService
{
    string VaultDirectory { get; }
    Task<(string VaultPath, bool AlreadyExisted)> ImportToVaultAsync(string sourcePath, CancellationToken ct = default);
}

public interface ISpecimenExportService
{
    string GenerateHtmlSpecimen(IReadOnlyList<FontFaceRecord> faces, SpecimenKind kind, string sampleText, double fontSize = 36);
    Task ExportHtmlSpecimenAsync(string outputPath, IReadOnlyList<FontFaceRecord> faces, SpecimenKind kind, string sampleText, double fontSize = 36, CancellationToken ct = default);
    Task ExportInventoryCsvAsync(string outputPath, IReadOnlyList<FontFaceRecord> faces, CancellationToken ct = default);
    Task ExportComplianceReportCsvAsync(string outputPath, IReadOnlyList<FontFaceRecord> faces, IReadOnlyList<LicenseRecord> licenses, CancellationToken ct = default);
}
