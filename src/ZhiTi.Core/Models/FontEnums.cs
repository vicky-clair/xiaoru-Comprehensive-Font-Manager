namespace ZhiTi.Core.Models;

/// <summary>字体文件容器与轮廓格式。</summary>
public enum FontFormat
{
    Unknown = 0,
    /// <summary>TrueType 轮廓字体（.ttf）</summary>
    TrueType = 1,
    /// <summary>OpenType CFF/PostScript 轮廓字体（.otf）</summary>
    OpenTypeCff = 2,
    /// <summary>TrueType 字体集合（.ttc，单文件包含多个字面）</summary>
    TrueTypeCollection = 3,
    /// <summary>OpenType CFF 字体集合（.otc）</summary>
    OpenTypeCollection = 4,
    /// <summary>WOFF 1.0 网页字体（zlib 压缩）</summary>
    Woff = 5,
    /// <summary>WOFF 2.0 网页字体（Brotli 压缩，只读识别）</summary>
    Woff2 = 6,
}

/// <summary>字体文件完整性校验状态。</summary>
public enum FontFileStatus
{
    /// <summary>结构与校验和完整</summary>
    Valid = 0,
    /// <summary>可解析但存在校验和不一致等警告</summary>
    Warning = 1,
    /// <summary>损坏、截断或缺少必需 OpenType 表</summary>
    Corrupted = 2,
    /// <summary>索引记录对应的磁盘文件已丢失</summary>
    Missing = 3,
}

/// <summary>Windows 字体安装作用域。</summary>
public enum InstallScope
{
    None = 0,
    /// <summary>仅当前用户（%LOCALAPPDATA%\Microsoft\Windows\Fonts，免管理员权限）</summary>
    CurrentUser = 1,
    /// <summary>所有用户（%WINDIR%\Fonts，需经 Broker 提权）</summary>
    AllUsers = 2,
}

/// <summary>字体在系统中的激活/安装状态。</summary>
public enum ActivationState
{
    /// <summary>未激活（仅在软件内直接预览，不对外可见）</summary>
    Inactive = 0,
    /// <summary>会话级临时激活（通过 AddFontResourceEx 加载，不污染系统目录）</summary>
    SessionActivated = 1,
    /// <summary>已安装至当前用户字体目录</summary>
    InstalledUser = 2,
    /// <summary>已安装至 Windows 系统字体目录</summary>
    InstalledMachine = 3,
}

/// <summary>自动分类体系（兼顾西文 PANOSE/OS2 分类与中文字体分类）。</summary>
public enum FontCategory
{
    Uncategorized = 0,
    SansSerif = 1,
    Serif = 2,
    Monospace = 3,
    Script = 4,
    Display = 5,
    Symbol = 6,
    CjkHeiTi = 10,     // 黑体
    CjkSongTi = 11,    // 宋体 / 明体
    CjkKaiTi = 12,     // 楷体
    CjkFangSong = 13,  // 仿宋
    CjkShouXie = 14,   // 手写 / 书法
}

/// <summary>企业商业字体版权合规风险分级。</summary>
public enum ComplianceRisk
{
    /// <summary>待评估（未能识别明确厂商或开源协议）</summary>
    Unknown = 0,
    /// <summary>低风险 / 免费可商用（SIL OFL、Apache、开源或系统基础字体）</summary>
    Low = 1,
    /// <summary>中风险（如嵌入位标注禁止嵌入的第三方字体）</summary>
    Medium = 2,
    /// <summary>高风险（识别为方正、汉仪、华康、Monotype 等商业字库且未登记企业授权）</summary>
    High = 3,
    /// <summary>已授权合规（已匹配企业登记的有效商业授权记录）</summary>
    Licensed = 4,
}

/// <summary>OpenType OS/2 表 fsType 字段的嵌入许可位掩码。</summary>
[Flags]
public enum FsTypeFlags : ushort
{
    Installable = 0x0000,
    RestrictedLicense = 0x0002,
    PreviewAndPrint = 0x0004,
    Editable = 0x0008,
    NoSubsetting = 0x0100,
    BitmapEmbeddingOnly = 0x0200,
}

public enum NameId : ushort
{
    Copyright = 0,
    Family = 1,
    Subfamily = 2,
    UniqueId = 3,
    FullName = 4,
    Version = 5,
    PostScriptName = 6,
    Trademark = 7,
    Manufacturer = 8,
    Designer = 9,
    Description = 10,
    VendorUrl = 11,
    DesignerUrl = 12,
    License = 13,
    LicenseUrl = 14,
    TypographicFamily = 16,
    TypographicSubfamily = 17,
    CompatibleFull = 18,
    SampleText = 19,
}

public enum CollectionKind
{
    Static = 0,
    Smart = 1,
    Team = 2,
}

public enum AuditAction
{
    Scan = 0,
    Install = 1,
    Uninstall = 2,
    Activate = 3,
    Deactivate = 4,
    EditMetadata = 5,
    EditFsType = 6,
    UnpackCollection = 7,
    VaultImport = 8,
    ExportSpecimen = 9,
    LicenseUpdate = 10,
    PolicyBlocked = 11,
}

public enum EnterpriseRole
{
    Viewer = 0,
    Designer = 1,
    Librarian = 2,
    Admin = 3,
}

public enum SpecimenKind
{
    Catalog = 0,
    Waterfall = 1,
    CharacterMap = 2,
    DetailSheet = 3,
}
