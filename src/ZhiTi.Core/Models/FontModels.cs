namespace ZhiTi.Core.Models;

/// <summary>OpenType/TrueType 二进制格式非法或越界异常。</summary>
public sealed class InvalidFontException : Exception
{
    public InvalidFontException(string message) : base(message) { }
    public InvalidFontException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>字体扫描源配置（系统字体、用户字体、自定义本地目录或 Vault 托管库）。</summary>
public sealed record FontSource(
    long Id,
    string Name,
    string Path,
    string Kind, // "System" | "User" | "Folder" | "Vault"
    bool Recursive,
    bool Enabled,
    DateTimeOffset? LastScannedAt = null);

/// <summary>磁盘上的单个字体文件索引记录。</summary>
public sealed record FontFileRecord(
    long Id,
    long SourceId,
    string Path,
    string Sha256,
    long Size,
    DateTimeOffset LastWriteTimeUtc,
    FontFormat Format,
    int FaceCount,
    FontFileStatus Status,
    string? ValidationMessage = null);

/// <summary>OpenType 可变字体（fvar）设计轴定义。</summary>
public sealed record VariableAxisInfo(
    string Tag,
    string Name,
    double MinValue,
    double DefaultValue,
    double MaxValue);

/// <summary>OpenType name 表中的单条多语言名称记录。</summary>
public sealed record NameEntry(
    ushort PlatformId,
    ushort EncodingId,
    ushort LanguageId,
    NameId NameId,
    string Value);

/// <summary>cmap 表解析得到的连续 Unicode 码位区间（闭区间）。</summary>
public sealed record UnicodeRangeInfo(int Start, int End);

/// <summary>特定字符集（拉丁、GB2312、CJK 等）的覆盖度统计结果。</summary>
public sealed record CharacterSetCoverage(
    string Name,
    int PresentCount,
    int TotalCount,
    double Percentage,
    string MissingSample);

/// <summary>单个字体字面（Face）的完整元数据、覆盖率、合规状态与运行时激活状态模型。</summary>
public sealed record FontFaceRecord
{
    public long Id { get; init; }
    public long FileId { get; init; }
    public int FaceIndex { get; init; }
    public string FilePath { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public long FileSize { get; init; }
    public FontFormat Format { get; init; }
    public FontFileStatus FileStatus { get; init; }
    public string? ValidationMessage { get; init; }

    public required string FamilyName
    {
        get;
        init => field = string.IsNullOrWhiteSpace(value)
            ? "(Unnamed)"
            : value.Trim();
    }

    public string SubfamilyName { get; init; } = "Regular";
    /// <summary>英文家族名（en-US 0x0409），用于 DirectWrite/XAML 加载未安装中文字体时避免名称不匹配回退。</summary>
    public string EnglishFamilyName { get; init; } = "";
    public string? TypographicFamily { get; init; }
    public string? TypographicSubfamily { get; init; }
    public string FullName { get; init; } = "";
    public string PostScriptName { get; init; } = "";
    public string Version { get; init; } = "";
    public int Weight { get; init; } = 400;
    public int Width { get; init; } = 5;
    public bool IsItalic { get; init; }
    public bool IsMonospace { get; init; }
    public bool IsVariable { get; init; }
    public bool IsColor { get; init; }
    public string Panose { get; init; } = "";
    public ushort FsType { get; init; }
    public string VendorId { get; init; } = "";
    public string VendorName { get; init; } = "";
    public string Designer { get; init; } = "";
    public string Copyright { get; init; } = "";
    public string LicenseText { get; init; } = "";
    public string LicenseUrl { get; init; } = "";
    public string SampleText { get; init; } = "";
    public int GlyphCount { get; init; }
    public int UnitsPerEm { get; init; }
    public short Ascender { get; init; }
    public short Descender { get; init; }
    public FontCategory Category { get; init; }
    public string Scripts { get; init; } = "";          // Comma-separated e.g. "Han,Latin,Kana"
    public string OpenTypeFeatures { get; init; } = ""; // Comma-separated e.g. "liga,kern,smcp,ss01"
    public string VariableAxesJson { get; init; } = "";
    public double Gb2312Coverage { get; init; }
    public double CjkCoverage { get; init; }
    public double BasicLatinCoverage { get; init; }
    public ComplianceRisk ComplianceRisk { get; init; }
    public long? LicenseId { get; init; }
    public bool IsFavorite { get; init; }
    public bool AutoActivate { get; init; }
    public int Rating { get; init; }
    public DateTimeOffset IndexedAt { get; init; }

    // Runtime / joined state
    public ActivationState ActivationState { get; init; }
    public InstallScope InstallScope { get; init; }
    public string? RegistryValueName { get; init; }

    public string DisplayFamily => string.IsNullOrWhiteSpace(TypographicFamily) ? FamilyName : TypographicFamily;
    public string DisplaySubfamily => string.IsNullOrWhiteSpace(TypographicSubfamily) ? SubfamilyName : TypographicSubfamily;
    public string DisplayName => string.IsNullOrWhiteSpace(FullName) ? $"{DisplayFamily} {DisplaySubfamily}".Trim() : FullName;
}

/// <summary>自定义静态字体集或基于 JSON 条件动态评估的智能字体集。</summary>
public sealed record FontCollection(
    long Id,
    string Name,
    CollectionKind Kind,
    string? Description = null,
    string? SmartQueryJson = null,
    int FaceCount = 0);

/// <summary>自定义彩色字体标签。</summary>
public sealed record FontTag(long Id, string Name, string ColorHex);

/// <summary>企业采购的商业字体授权台账记录。</summary>
public sealed record LicenseRecord(
    long Id,
    string Vendor,
    string Product,
    string LicenseNumber,
    int Seats,
    DateOnly? ExpiresOn,
    string? Notes,
    string? MatchPattern); // VendorId 或家族前缀匹配关键词

/// <summary>安全审计日志单条记录。</summary>
public sealed record AuditLogEntry(
    long Id,
    DateTimeOffset TimestampUtc,
    string UserName,
    string MachineName,
    AuditAction Action,
    long? FaceId,
    string TargetName,
    string DetailJson);

/// <summary>字体激活与安装状态组合筛选模式（区分已安装、已临时激活、已可用与未激活/未安装字体）。</summary>
public enum ActivationFilterMode
{
    All = 0,
    Available = 1,        // 已安装 + 已临时激活
    Installed = 2,        // 系统级 + 当前用户级已安装
    SessionActivated = 3, // 仅会话级临时激活
    Inactive = 4,         // 未激活 / 未安装
}

/// <summary>字体库多维检索过滤与分页参数。</summary>
public sealed record FontQueryFilter
{
    public static FontQueryFilter Empty { get; } = new();

    public string? SearchText { get; init; }
    public FontFormat? Format { get; init; }
    public FontCategory? Category { get; init; }
    public ActivationState? ActivationState { get; init; }
    public ActivationFilterMode? ActivationFilter { get; init; }
    public FontFileStatus? FileStatus { get; init; }
    public ComplianceRisk? ComplianceRisk { get; init; }
    public bool? IsVariable { get; init; }
    public bool? IsMonospace { get; init; }
    public bool? IsColor { get; init; }
    public bool? IsFavorite { get; init; }
    public int? MinWeight { get; init; }
    public int? MaxWeight { get; init; }
    public string? Script { get; init; }
    public long? SourceId { get; init; }
    public long? CollectionId { get; init; }
    public long? TagId { get; init; }
    public string SortBy { get; init; } = "family"; // family, weight, glyphs, recent, coverage
    public bool SortDescending { get; init; }
    public int Skip { get; init; }
    public int Take { get; init; } = 500;
}

public sealed record FontQueryResult(
    IReadOnlyList<FontFaceRecord> Items,
    int TotalCount);

public sealed record DuplicateGroup(
    string MatchType, // "ExactHash" or "SamePostScript"
    string Key,
    IReadOnlyList<FontFaceRecord> Faces);

public sealed record ScanProgress(
    int TotalDiscovered,
    int ProcessedFiles,
    int NewOrUpdatedFiles,
    int SkippedUnchangedFiles,
    int CorruptedFiles,
    string CurrentPath);

public sealed record FontValidationIssue(string Severity, string Code, string Message);

public sealed record FontValidationResult(
    bool IsValid,
    FontFileStatus Status,
    IReadOnlyList<FontValidationIssue> Issues);

public sealed record InstallResult(
    bool IsSuccess,
    bool IsConflict,
    bool PendingReboot,
    string? InstalledPath,
    string? ErrorMessage)
{
    public static InstallResult Success(string path) => new(true, false, false, path, null);
    public static InstallResult Conflict(string existingPath) => new(false, true, false, existingPath, $"目标字体已存在: {existingPath}");
    public static InstallResult DeferredReboot(string path) => new(true, false, true, path, "字体文件正在被占用，已安排在重启后删除。");
    public static InstallResult Failed(string error) => new(false, false, false, null, error);
}

public sealed record ActivationResult(bool IsSuccess, int AddedFaces, string? ErrorMessage)
{
    public static ActivationResult Ok(int added) => new(true, added, null);
    public static ActivationResult Failed(string error) => new(false, 0, error);
}

public sealed record FontEditRequest(
    string SourcePath,
    string OutputPath,
    int FaceIndex,
    IReadOnlyDictionary<NameId, string>? UpdatedNames = null,
    ushort? NewFsType = null,
    ushort LanguageId = 0x0409,
    bool AlsoUpdateChinese = false,
    string? ChineseFamilyName = null,
    string? ChineseFullName = null);

public sealed record FontEditResult(
    bool IsSuccess,
    string? OutputPath,
    string? OldSha256,
    string? NewSha256,
    string? ErrorMessage)
{
    public static FontEditResult Ok(string outputPath, string oldHash, string newHash) =>
        new(true, outputPath, oldHash, newHash, null);
    public static FontEditResult Failed(string error) =>
        new(false, null, null, null, error);
}

public enum DocumentFontStatus
{
    Ready = 0,                  // Installed or already session-activated
    ActivatableFromLibrary = 1, // Present in local library/Vault, can be activated in 1 click
    Missing = 2,                // Not found on this machine
}

public sealed record DocumentFontUsage(
    string ReferencedName,
    DocumentFontStatus Status,
    FontFaceRecord? MatchedFace,
    string SourceDetail);

public sealed record DocumentFontCheckResult(
    string DocumentPath,
    string DocumentType,
    IReadOnlyList<DocumentFontUsage> Usages)
{
    public int ReadyCount => Usages.Count(u => u.Status == DocumentFontStatus.Ready);
    public int ActivatableCount => Usages.Count(u => u.Status == DocumentFontStatus.ActivatableFromLibrary);
    public int MissingCount => Usages.Count(u => u.Status == DocumentFontStatus.Missing);
}

/// <summary>审计链完整性校验结果。</summary>
public sealed record AuditChainVerification(
    bool IsValid,
    int TotalEntries,
    int VerifiedEntries,
    long? FirstBrokenId,
    string Message);

/// <summary>企业级本地组策略配置（安全敏感项严格只读 HKLM\SOFTWARE\Policies\ZhiTi\FontManager）。</summary>
public sealed record EnterprisePolicy(
    bool AllowSystemInstall = true,
    bool AllowUserInstall = true,
    bool AllowFontEditing = true,
    bool AllowFsTypeEditing = false,
    IReadOnlyList<string>? AllowedSources = null,
    IReadOnlyList<string>? BlockedVendors = null,
    EnterpriseRole DefaultRole = EnterpriseRole.Admin,
    string PolicySource = "默认单机配置")
{
    public static EnterprisePolicy Default { get; } = new();
}
