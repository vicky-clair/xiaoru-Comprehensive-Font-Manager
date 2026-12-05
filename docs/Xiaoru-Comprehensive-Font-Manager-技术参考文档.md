# Xiaoru Comprehensive Font Manager — 企业级 Windows 字体管理工具技术参考文档

> 版本：v1.1.0（正式实现版） · 日期：2026-12-04  
> 技术栈：**C# 14 / .NET 10 (LTS) / WinUI 3 / Windows App SDK 1.8 / Win2D 1.4 / SQLite FTS5**  
> 运行模式：**纯本地离线架构（零云端依赖）**  
> 许可证：MIT License  
> 参考产品：Printer's Apprentice、Extensis Suitcase Fusion 3、Summitsoft 2000 Fonts Multi 2  
> 命名说明：正式产品名为 **Xiaoru Comprehensive Font Manager**；内部工程与 C# 命名空间延续原型代号 `ZhiTi.*` 以保持稳定。

---

## 目录

1. [产品定位与竞品借鉴](#1-产品定位与竞品借鉴)
2. [已落地功能矩阵](#2-已落地功能矩阵)
3. [总体架构与进程模型](#3-总体架构与进程模型)
4. [解决方案与工程结构](#4-解决方案与工程结构)
5. [核心模块实现细节](#5-核心模块实现细节)
6. [Windows 字体机制与安全设计](#6-windows-字体机制与安全设计)
7. [数据库与全文检索设计](#7-数据库与全文检索设计)
8. [Fluent 2 UI/UX 与双引擎渲染](#8-fluent-2-uiux-与双引擎渲染)
9. [企业组策略、合规与 CLI](#9-企业组策略合规与-cli)
10. [测试验证与打包分发](#10-测试验证与打包分发)
11. [附录：规范参考与厂商特征](#11-附录规范参考与厂商特征)

---

## 1. 产品定位与竞品借鉴

**Xiaoru Comprehensive Font Manager** 面向平面/UI 设计师、出版印刷团队与企业 IT/法务人员，将三款经典工具的强项融合进一套原生现代 Windows 10/11 桌面应用中，并彻底去除云端绑定与订阅限制：

| 参考软件 | 借鉴的核心设计 | 本项目的增强与落地 |
|---|---|---|
| **Printer's Apprentice** | 未安装字体直接浏览、字符映射表、键盘布局视图、样张打印、多字体对比 | 增加 Win2D 基线标尺、竖排 CJK、100–900 字重滑块、192 DPI PNG 快照导出、18 区块 Unicode 字形表与可点击追加字符的 QWERTY 双层键盘；保存英文家族名避免未安装中文字体回退 |
| **Extensis Suitcase Fusion 3** | Font Vault 托管库、临时/持久激活、集合与标签、损坏与重复检测、QuickMatch 相似字体 | Vault 采用 SHA-256 分桶去重且支持一键批量入库与磁盘多选导入；QuickMatch 支持纯离线 10 维 PANOSE 匹配并可筛选 **免费/已授权商用替代字体**；新增本地 Office/PDF(含压缩流)/SVG/CSS 缺字一键激活 |
| **Summitsoft 2000 Fonts Multi 2** | 预设字体分类与按类别批量安装 | 对任意本地字体采用词边界启发式 + PANOSE + `sFamilyClass` 自动归类（含中文黑体/宋体/楷体/仿宋/手写），并升级为**卡片精准多选 + 跨功能全量批量操作中心** |

---

## 2. 已落地功能矩阵

| 模块 | 已实现核心能力 |
|---|---|
| **扫描与索引** | 并行有界 Channel 增量扫描（mtime+size 判定）、外部自定义目录经 `ZhiTi.Scanner.exe` stdio JSON-RPC 沙箱隔离解析、`FileSystemWatcher` 互斥防抖实时热更新、系统/用户/Vault/自定义目录源管理 |
| **格式支持** | TTF、OTF (CFF/CFF2)、TTC、OTC（自动生成 `Face1 & Face2 (TrueType)` 联合注册表名）、WOFF 1.0（完整解析与双向转换）、WOFF 2.0（只读容器识别）、可变字体 `fvar`、彩色字体（`COLR`/`SVG `/`sbix`/`CBDT`） |
| **检索、状态筛选与组织** | SQLite FTS5 `trigram` 中英文子串全文检索（<3 字自动回退 `LIKE`）、**5 态激活/安装筛选**（全部 / 已可用 / 已安装 / 已临时激活 / 未激活未安装）、多维筛选（分类/格式/脚本/可变/等宽）、300/页「加载更多」分页、静态集合、默认 5 套智能集合、彩色 `#标签`、收藏与 1–5 星评分 |
| **预览与分析** | 双引擎预览（Win2D 硬件加速 + 未安装字体英文名匹配 DirectWrite 直览）、高对比度浅/深双主题、段落/瀑布图、竖排 CJK、基线标尺、行距与字重滑块（100–900）、OpenType 特性开关、QWERTY 键盘视图、Unicode 字形表、GB2312/CJK/Latin/Kana/Cyrillic/Greek 覆盖率与缺字示例、最多 8 款字体并排对比 |
| **多选与跨功能批量中心** | 卡片级复选框多选（全选/反选/清空 + 自动显隐快捷操作条）；支持批量入库 Vault、从磁盘多选导入 Vault、批量激活/停用/开启关闭持久激活、批量用户级安装/卸载、批量收藏/加入字体集/贴标签、批量加入对比、批量转 WOFF 1.0、批量导出 HTML 样张与 CSV 清单 |
| **相似匹配与文档检测** | 离线 QuickMatch 相似度评分与商用安全平替筛选；纯托管解析 `.docx`/`.pptx`/`.xlsx`/`.pdf`（含 PDF 1.5+ Flate `/ObjStm` ZLib 压缩流解压）/ `.svg`/`.html`/`.css` 引用字体并一键激活库中缺失字体 |
| **安装与激活** | 启动先归零残留会话状态再恢复持久激活、会话级临时激活（`AddFontResourceEx` 引用防重）、当前用户免管理员安装（HKCU）、所有用户提权安装（HKLM 经 Broker 保留原始文件名）、占用文件重启延迟删除 |
| **编辑与格式转换** | `name` 表多语言编辑、`OS/2 fsType` 受控修改（默认策略禁用）、自动按规范排序表目录并重算所有表校验和及 `head.checkSumAdjustment`、往返自校验、TTF/OTF ⇄ WOFF 1.0 双向无损转换、TTC/OTC 集合拆包 |
| **企业治理与导出** | 商业厂商与开源协议自动识别、企业授权登记与全库合规重算、HTML5 可打印样张、192 DPI PNG 快照、全量分页 CSV 清单/合规报告、严格只读 HKLM 的 ADMX/ADML 组策略、**SHA-256 防篡改审计哈希链**、12 命令 `zhiti.exe` CLI |

---

## 3. 总体架构与进程模型

### 3.1 分层架构（Clean Architecture + MVVM）

```mermaid
flowchart TD
    subgraph UI["表示层 ZhiTi.App (WinUI 3 + Win2D)"]
        V["MainWindow / ShellPage (Fluent 2 双主题 XAML)"] --> VM["MainViewModel / FontFaceViewModel"]
        C["FontPreviewCanvas (Win2D + DirectWrite 双引擎)"]
    end
    subgraph APP["应用层 ZhiTi.Application"]
        S["FontScanService / FontInstallService / FontEditService<br/>DocumentFontAnalyzer / VaultService / SpecimenExportService / FontWatcherService"]
    end
    subgraph DOMAIN["领域层 ZhiTi.Core"]
        E["实体 / 枚举 (ActivationFilterMode) / 仓储与服务接口 (零外部依赖)"]
    end
    subgraph INFRA["基础设施层"]
        OT["ZhiTi.OpenType (C# 14 Span 解析/校验/词边界分类/写入/WOFF/QuickMatch)"]
        DB["ZhiTi.Data (SQLite WAL + FTS5 trigram + SHA-256 审计哈希链)"]
        OS["ZhiTi.Platform (LibraryImport Win32 / 注册表 / HKLM 组策略 / Broker & Scanner 客户端)"]
    end
    BR["ZhiTi.Broker (UAC 提权进程)"]
    SC["ZhiTi.Scanner (stdio 隔离解析进程)"]
    CLI["ZhiTi.Cli (zhiti.exe 12 命令工具)"]

    VM --> S
    CLI --> S
    S --> E
    S --> OT
    S --> DB
    S --> OS
    OS -- "ACL 命名管道 JSON-RPC" --> BR
    OS -- "stdio JSON-RPC (10s 超时自愈)" --> SC
    SC --> OT
```

### 3.2 多进程安全边界

| 进程 | 权限级别 | 职责与安全机制 |
|---|---|---|
| `ZhiTi.App.exe` | 标准用户（Medium IL） | WinUI 3 桌面界面、本地索引、双引擎预览、会话激活、用户级安装 |
| `ZhiTi.Broker.exe` | 管理员（UAC 按需拉起） | 仅处理 `%WINDIR%\Fonts` 与 HKLM 安装/卸载；启动启用 `LOAD_LIBRARY_SEARCH_SYSTEM32`、限制管道 ACL 仅当前用户与 SYSTEM、复制临时文件防 TOCTOU 并二次校验完整性、通过 `SanitizeFileName` 保留净化后的原始目标文件名，父进程退出时自动终止 |
| `ZhiTi.Scanner.exe` | 独立子进程 | 由 `IsolatedScannerClient` 按需拉起，经 stdio JSON-RPC 隔离解析外部自定义目录中的不可信字体文件，单文件 10 秒超时自动终止重启并安全回退 |
| `zhiti.exe` | 随调用者 | 12 项企业自动化运维与安全审计命令行工具 |

### 3.3 已锁定的生产依赖版本（`Directory.Packages.props`）

| 组件 | NuGet 包 | 版本 |
|---|---|---|
| UI 框架 | `Microsoft.WindowsAppSDK` | `1.8.260921001` |
| Windows SDK 工具 | `Microsoft.Windows.SDK.BuildTools` | `10.0.26100.9457` |
| 硬件加速渲染 | `Microsoft.Graphics.Win2D` | `1.4.0` |
| MVVM 源生成 | `CommunityToolkit.Mvvm` | `8.4.2` |
| 宿主与依赖注入 | `Microsoft.Extensions.Hosting` | `10.0.15` |
| 本地数据库 | `Microsoft.Data.Sqlite` | `10.0.15` |
| 进程间通信 | `StreamJsonRpc` | `2.26.150` |
| 命令行解析 | `System.CommandLine` | `2.0.15` |
| 自动化测试 | `xunit` / `xunit.runner.visualstudio` / `Microsoft.NET.Test.Sdk` | `2.9.3` / `3.1.5` / `18.12.0` |

---

## 4. 解决方案与工程结构

```text
zhiti/
├── ZhiTi.slnx                      # .NET 10 新格式解决方案（Any CPU / x64 / ARM64）
├── Directory.Build.props           # LangVersion=14、Nullable=enable、CPM 与 v1.1.0 产品元数据
├── Directory.Packages.props        # 中央包版本锁定
├── global.json                     # 锁定 .NET 10 SDK
├── LICENSE                         # MIT 开源许可证
├── CHANGELOG.md                    # Keep a Changelog 版本变更记录
├── .github/workflows/ci.yml        # GitHub Actions Windows 自动构建与测试流水线
├── src/
│   ├── ZhiTi.Core/                 # 领域模型与抽象接口
│   ├── ZhiTi.OpenType/             # 纯托管 OpenType 解析、校验、分类、合规、QuickMatch、写入与 WOFF 1.0 转换
│   ├── ZhiTi.Data/                 # SQLite WAL + FTS5 + SHA-256 哈希链审计仓储
│   ├── ZhiTi.Ipc/                  # Broker / Scanner JSON-RPC 契约
│   ├── ZhiTi.Platform/             # Win32 LibraryImport、注册表、HKLM 组策略、Broker 与 IsolatedScanner 客户端
│   ├── ZhiTi.Application/          # 业务服务、文档缺字检测、样张导出、Vault 与互斥防抖目录监听
│   ├── ZhiTi.App/                  # WinUI 3 + Win2D 桌面应用与图标资产（已裁剪多余卫星语言包）
│   ├── ZhiTi.Broker/               # 提权助手进程
│   ├── ZhiTi.Scanner/              # 隔离解析工作进程
│   └── ZhiTi.Cli/                  # zhiti.exe 命令行工具
├── tests/
│   ├── ZhiTi.OpenType.Tests/       # 13 项核心解析/WOFF 压缩炸弹/词边界分类/编辑/QuickMatch/畸形样本测试
│   └── ZhiTi.Application.Tests/    # 10 项 FTS5/5 态筛选/PDF 压缩流/目录边界与白名单策略/审计哈希链/Vault 集成测试
├── policy/                         # ADMX / ADML 组策略模板
├── build/                          # Generate-AppIcons.ps1、Package-Release.ps1、ZhiTiFontManager.iss
└── docs/                           # 技术参考文档与审计优化文档
```

---

## 5. 核心模块实现细节

### 5.1 C# 14 与纯托管 OpenType 引擎（`ZhiTi.OpenType`）
- **C# 14 特性应用**：
  - `extension(ReadOnlySpan<byte>)` / `extension(Span<byte>)` 扩展成员实现零分配大端读写（`U16`/`I16`/`U32`/`Fixed1616`/`Tag`/`CalcOpenTypeChecksum`）。
  - `field` 关键字实现领域实体属性自校验；`CommunityToolkit.Mvvm` 8.4 `partial` 属性实现 AOT 友好的可观察属性。
- **表解析、分类与校验**：
  - 解析 `name`（优先 `zh-CN 0x0804` 展示，同时持久化 `en-US 0x0409` 至 `EnglishFamilyName` 供 DirectWrite 未安装字体精准加载；内置纯托管 `MacRomanDecoder`）、`OS/2`、`head`、`hhea`、`maxp`、`post`、`cmap`（Format 12 + Format 4）、`fvar`、`GSUB`/`GPOS`、`COLR`/`SVG `/`sbix`/`CBDT`。
  - `FontClassifier` 使用词边界（`ContainsWord`）与词尾边界（`ContainsWordOrSuffix`）匹配，避免 `Heidelberg`、`International`、`Monotype`、`Decoder` 子串误判；TTC/OTC 集合自动合成标准 `Face1 & Face2 (TrueType/OpenType)` 注册表名。
  - `FontValidator` 校验必需表、轮廓表、表区间重叠、逐表校验和与整文件 `head.checkSumAdjustment`。
- **二进制编辑与 WOFF 1.0 转换**：
  - `OpenTypeWriter` 按 OpenType 规范对表按 Tag 字典序重排、4 字节零填充对齐、移除失效的 `DSIG` 表、先将 `head.checkSumAdjustment` 清零计算整文件校验和再写回 `0xB1B0AFBA - wholeChecksum`。
  - `WoffConverter` 利用内置 `ZLibStream`（`CompressionLevel.SmallestSize`）实现 TTF/OTF ⇄ WOFF 1.0 双向无损转换。
- **离线 QuickMatch（`FontSimilarityEngine`）**：
  - 权重分配：自动分类 28%、脚本与汉字覆盖重合度 18%、字重接近度 16%、PANOSE 10 维加权距离 16%、斜体/等宽一致性 14%、垂直 Ascender/UPM 与宽度比例 8%。支持按 `ComplianceRisk` 过滤仅推荐免费或已授权商用替代字体。

### 5.2 本地文档缺字检测（`DocumentFontAnalyzer`）
- **OOXML（`.docx`/`.pptx`/`.xlsx`）**：使用 `ZipArchive` + `XDocument` 扫描 `fontTable.xml`、`styles.xml`、`document.xml`、`slide*.xml`、`theme*.xml`，过滤 `+mj-lt` 等主题占位符。
- **PDF（`.pdf`）**：除明文扫描 `/BaseFont /Name` 并剥离 6 字符子集标签（如 `ABCDEF+FZLTHK` → `FZLTHK`）外，还支持对 `stream..endstream` 内的 ZLib（`0x78` 头）FlateDecode 压缩流（`/ObjStm`）进行安全限额解压提取（64 MB 文件上限 + 2 MB 单流防压缩炸弹上限）。
- **SVG / HTML / CSS**：分离匹配 CSS `font-family: ...` 列表与 XML `font-family="..."` 属性，排除通用字体族。
- **全库分页索引匹配**：分页拉取全部本地字体索引（取消 5,000 条截断），同时注册 `DisplayFamily`、`FamilyName`、`EnglishFamilyName`、`FullName`、`PostScriptName` 及其连字符前缀。

### 5.3 托管库（Vault）与实时目录监听
- **Vault 存储**：位于 `%LOCALAPPDATA%\ZhiTiFontManager\Vault`，按 `{sha256[0..2]}\{sha256[2..4]}\{原名}_{sha256[0..8]}{ext}` 分桶存放；若源文件本身已在 Vault 目录内则直接幂等跳过，避免批量入库产生重复文件。
- **目录监听（`FontWatcherService`）**：采用 `ConcurrentDictionary` 800 ms 防抖队列 + `SemaphoreSlim` 非阻塞互斥锁防止 1 秒定时器回调重叠重入。

---

## 6. Windows 字体机制与安全设计

- **字体目录与注册表**：
  - 系统级：`%WINDIR%\Fonts` + `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts`（值数据为净化后的原始文件名）。
  - 当前用户级：`%LOCALAPPDATA%\Microsoft\Windows\Fonts` + `HKCU\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts`（值数据为完整路径）。
- **Win32 互操作（`NativeMethods`）**：全部采用 `[LibraryImport]`，含 `AddFontResourceExW`、`RemoveFontResourceExW`、`SendMessageTimeoutW(HWND_BROADCAST, WM_FONTCHANGE, SMTO_ABORTIFHUNG, 1000ms)` 与 `MoveFileExW(MOVEFILE_DELAY_UNTIL_REBOOT)`。
- **安全纵深防御**：
  - 拒绝安装符号链接/重解析点（`FileAttributes.ReparsePoint`）；
  - 256 MB 单文件解析上限 + 全 Span 边界检查 + 外部目录 `ZhiTi.Scanner` 隔离解析；
  - 提权助手 `ZhiTi.Broker` 强制限制删除路径在 `%WINDIR%\Fonts` 内、先复制临时文件再校验防 TOCTOU、`SanitizeFileName` 防路径穿越、管道 ACL 仅限当前用户与 SYSTEM；
  - `RegistryPolicyProvider` 严格仅从 `HKLM` 读取安全策略（彻底消除 HKCU 绕过），部署 HKLM 策略时默认角色降级为 `Designer`，并兼容 `REG_BINARY` / `REG_QWORD` 检测 `MitigationOptions` 不受信任字体阻止位（bit 48）；
  - 审计日志采用 SHA-256 链式哈希（`prev_hash` + `entry_hash`），任何历史篡改或删行均可被 `VerifyAuditChainAsync` 精确检出首条损坏记录 ID。

---

## 7. 数据库与全文检索设计

数据库位于 `%LOCALAPPDATA%\ZhiTiFontManager\zhiti.db`，开启 `PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;`：

- **核心表与幂等迁移**：
  - `font_sources`、`font_files`、`font_faces`（含 `english_family`、`auto_activate`、`base_compliance_risk`/`compliance_risk`）、`collections`、`collection_faces`、`tags`、`face_tags`、`licenses`、`audit_logs`（含 `prev_hash`、`entry_hash`）。
  - 启动 `InitializeAsync` 自动执行幂等 `ALTER TABLE` 迁移，兼容旧版数据库平滑升级。
- **全文索引与状态筛选**：
  - `CREATE VIRTUAL TABLE font_fts USING fts5(..., tokenize = 'trigram')`，入库时合并中英文家族名，支持中英文 3 字及以上子串高速检索；<3 字回退多列 `LIKE`（含 `english_family`）。
  - 通过 `ActivationFilterMode`（`Available`/`Installed`/`SessionActivated`/`Inactive`）直接生成单条索引 SQL `WHERE` 子句并原生支持分页。
- **启动会话状态校准**：`InitializeAsync` 启动时先调用 `ResetSessionActivationsAsync()` 清零上次进程残留的 `activation_state = 1`，再由 `RestorePersistentActivationsAsync()` 精确重放持久激活列表。

---

## 8. Fluent 2 UI/UX 与双引擎渲染

- **高对比度浅 / 深双主题**：
  - [App.xaml](file:///c:/XMWJJ/zhiti/src/ZhiTi.App/App.xaml) 定义完整的 `Light` / `Dark` / `Default` 三套主题字典，分层配色（浅色外壳 `#F4F6FA` / 工作区 `#ECEFF5` / 纯白卡片 `#FFFFFF` / 深炭黑主文字 `#111318`；深色外壳 `#191B21` / 工作区 `#13151A` / 卡片 `#22252C` / 柔白主文字 `#F3F5F8`）。
  - `ShellPage` 将 `RequestedTheme` 作用于根 `Page` 并订阅 `ActualThemeChanged`，实时联动标题栏按钮前景色、预览画布纸张配色与 `FontFaceViewModel` 的浅/深双套 WCAG 高对比度语义徽章。
- **双引擎预览控件（`FontPreviewCanvas`）**：
  - **已安装 / 已激活字体**：Win2D `CanvasControl` + `CanvasTextLayout`，支持瀑布图、竖排 CJK、OpenType 排版特性、行顶/基线/下行标尺、行距与 100–900 字重调节及 192 DPI PNG 导出，内置 `try/catch` 崩溃隔离。
  - **未安装本地字体**：自动切换 WinUI 3 原生 DirectWrite 路径直览（`filePath#EnglishFamilyName`），避免 Win2D 拒绝驱动器路径抛出 `0x800700A1`。
- **并发与响应式体验**：`QueryFontsAsync` 与 `LoadSelectedFontDetailsAsync` 均采用 `CancellationTokenSource` 取消旧请求防竞态；列表支持 300/页增量分页与卡片勾选多选快捷栏。

---

## 9. 企业组策略、合规与 CLI

- **组策略模板**：`policy/ZhiTiFontManager.admx` + `policy/zh-CN/ZhiTiFontManager.adml`，映射至 `HKLM\SOFTWARE\Policies\ZhiTi\FontManager`。
- **合规分析**：综合 `OS/2 achVendID`、`name` 表与文件路径自动识别方正、汉仪、华康、造字工房、文鼎、Monotype、Adobe、Microsoft 与 SIL OFL/Apache 开源字体；Windows 预装商业字库区分标注为 `Medium` 风险并提示商业出版需确认授权。
- **CLI（`zhiti.exe`）**：基于 `System.CommandLine 2.0.15`，提供 `scan`、`list`（支持 `--installed`/`--activated`/`--inactive`/`--high-risk`）、`verify`、`install`、`activate`、`edit-name`、`unpack-ttc`、`convert`、`check-doc`、`similar`、`report`（全量分页无截断）、`audit-verify`（校验 SHA-256 哈希链）共 12 个子命令。

---

## 10. 测试验证与打包分发

### 10.1 自动化测试覆盖（23/23 全部通过）
- `ZhiTi.OpenType.Tests`（13 项）：合成 TTF 本地化与覆盖率解析、中英文家族名双提取、分类器词边界防误判、WOFF1 400MB 累计压缩炸弹零分配拦截、合规目录边界与 `Id==0` 相似匹配、编辑往返校验和验证、3 类畸形字体抗崩溃测试、真实系统字体 `segoeui.ttf`/`msyh.ttc` 解析与 TTC 拆包、开源协议合规判定、WOFF 1.0 双向无损往返转换、QuickMatch 相似排序与安全替代筛选。
- `ZhiTi.Application.Tests`（10 项）：SQLite FTS5 `trigram` 检索与授权重算、5 态激活/安装筛选模式、启动重置会话状态与 SHA-256 审计哈希链篡改检出、Broker 目录边界严格校验与 `AllowedSources` 白名单策略拦截、文件名净化与 `REG_BINARY`/`QWORD` 不受信任字体阻止位解析、策略与 RBAC 拦截审计、Vault SHA-256 幂等去重与 HTML/CSV 导出、DOCX/PDF/CSS 与 PDF Flate `/ObjStm` 压缩流缺字检测、持久激活与 WOFF 转换服务集成测试。

### 10.2 双模式安装包打包管线（`build/Package-Release.ps1` + `ZhiTiFontManager.iss`）
1. 通过 `SatelliteResourceLanguages` 仅保留 `zh-Hans;zh-CN;en;en-US` 语言资源包。
2. 分别以 `SelfContained=false` 与 `SelfContained=true`（均含 `WindowsAppSDKSelfContained=true`）发布主程序及 `Broker`/`Scanner`/`CLI`，显式校验并同步 `App.xbf`、`MainWindow.xbf`、`Views\ShellPage.xbf` 与 `ZhiTi.App.pri`。
3. 对两种发布模式自动执行 **10 秒实机 UI 启动与渲染冒烟测试**（校验窗口句柄存活且 `crash.log` 不存在）。
4. 通过 SHA-256 三路拆包为 `pkg-common`、`pkg-sc-only`、`pkg-fd-only`，由 Inno Setup 6 编译为单一双模式安装程序（支持自动检测本机 `.NET 10` 运行时、可选完整/精简安装、卸载钩子 `CurUninstallStepChanged` 自动清理用户 `PATH`），并同步产出全自包含绿色便携 ZIP。

---

## 11. 附录：规范参考与厂商特征

### 11.1 OS/2 `fsType` 嵌入权限位

| 位 / 值 | 含义 |
|---|---|
| `0x0000` | 可安装嵌入（Installable） |
| `0x0002` | 禁止嵌入（Restricted License） |
| `0x0004` | 仅限预览与打印（Preview & Print） |
| `0x0008` | 可编辑嵌入（Editable） |
| `0x0100` | 禁止子集化（No Subsetting） |
| `0x0200` | 仅位图嵌入（Bitmap Embedding Only） |

### 11.2 内置识别的常见字库厂商

| 厂商 | 识别线索（`achVendID` / 版权与名称关键词） | 默认风险分级 |
|---|---|---|
| 方正字库 (Founder) | `FZ` / `FND` / `FNDR`、方正 / Founder | High（系统预装目录为 Medium 提示确认商业出版授权） |
| 汉仪字库 (Hanyi) | `HY` / `HANY`、汉仪 / Hanyi | High |
| 华康字库 (DynaComware) | `DF` / `DYNA`、华康 / DynaComware | High |
| 造字工房 (MakeFont) | `MF`、造字工房 / MakeFont | High |
| 文鼎字库 (Arphic) | `ARPH`、文鼎 / Arphic | High |
| Monotype / Linotype | `MT` / `MONO` / `LINO` / `ITC` / `URW` | High |
| Adobe / Google 开源字库 | 含 `SIL Open Font License` / `Apache` / 思源 / Source Han / Noto | Low |

### 11.3 技术规范参考
- OpenType Specification: https://learn.microsoft.com/typography/opentype/spec/
- WOFF 1.0 Specification: https://www.w3.org/TR/WOFF/
- Windows App SDK & WinUI 3: https://learn.microsoft.com/windows/apps/windows-app-sdk/
- Win2D Documentation: https://microsoft.github.io/Win2D/
- C# 14 & .NET 10 Documentation: https://learn.microsoft.com/dotnet/csharp/whats-new/csharp-14
