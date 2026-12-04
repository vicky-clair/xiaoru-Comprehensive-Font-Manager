# Xiaoru Comprehensive Font Manager — 企业级 Windows 字体管理工具技术参考文档

> 版本：v1.0.0（正式实现版） · 日期：2026-12-04  
> 技术栈：**C# 14 / .NET 10 (LTS) / WinUI 3 / Windows App SDK 1.8 / Win2D 1.4 / SQLite FTS5**  
> 运行模式：**纯本地离线架构（零云端依赖）**  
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

**Xiaoru Comprehensive Font Manager** 面向平面/UI 设计师、出版印刷团队与企业 IT/法务人员，将三款老牌工具的强项融合进一套原生现代 Windows 11 桌面应用中，并彻底去除云端绑定与订阅限制：

| 参考软件 | 借鉴的核心设计 | 本项目的增强与落地 |
|---|---|---|
| **Printer's Apprentice** | 未安装字体直接浏览、字符映射表、键盘布局视图、样张打印、多字体对比 | 增加 Win2D 基线标尺、竖排 CJK、192 DPI PNG 快照导出、18 区块 Unicode 字形表与可点击追加字符的 QWERTY 双层键盘 |
| **Extensis Suitcase Fusion 3** | Font Vault 托管库、临时/持久激活、集合与标签、损坏与重复检测、QuickMatch 相似字体 | Vault 采用 SHA-256 分桶去重；QuickMatch 支持纯离线 10 维 PANOSE 匹配并可筛选 **免费/已授权商用替代字体**；新增本地 Office/PDF/SVG/CSS 缺字一键激活 |
| **Summitsoft 2000 Fonts Multi 2** | 预设字体分类与按类别批量安装 | 对任意本地字体自动归类（含中文黑体/宋体/楷体/仿宋/手写），并支持按分类/集合批量激活、停用与用户级安装 |

---

## 2. 已落地功能矩阵

| 模块 | 已实现核心能力 |
|---|---|
| **扫描与索引** | 并行有界 Channel 增量扫描（mtime+size 判定）、`FileSystemWatcher` 防抖实时热更新、系统/用户/Vault/自定义目录源管理 |
| **格式支持** | TTF、OTF (CFF/CFF2)、TTC、OTC、WOFF 1.0（完整解析与双向转换）、WOFF 2.0（只读容器识别）、可变字体 `fvar`、彩色字体（`COLR`/`SVG `/`sbix`/`CBDT`） |
| **检索与组织** | SQLite FTS5 `trigram` 中英文子串全文检索（<3 字自动回退 `LIKE`）、多维筛选（分类/格式/脚本/可变/等宽）、静态集合、默认 5 套智能集合、彩色 `#标签`、收藏与 1–5 星评分 |
| **预览与分析** | 双引擎预览（Win2D 硬件加速 + 未安装字体 DirectWrite 直览）、段落/瀑布图、竖排 CJK、基线标尺、行距调节、OpenType 特性开关、QWERTY 键盘视图、Unicode 字形表、GB2312/CJK/Latin/Kana/Cyrillic/Greek 覆盖率与缺字示例、最多 8 款字体并排对比 |
| **相似匹配与文档检测** | 离线 QuickMatch 相似度评分与商用安全平替筛选；纯托管解析 `.docx`/`.pptx`/`.xlsx`/`.pdf`/`.svg`/`.html`/`.css` 引用字体并一键激活库中缺失字体 |
| **安装与激活** | 会话级临时激活（`AddFontResourceEx` 引用防重）、启动自动恢复的持久激活（`auto_activate`）、当前用户免管理员安装（HKCU）、所有用户提权安装（HKLM 经 Broker）、占用文件重启延迟删除、按列表批量激活/停用/安装 |
| **编辑与格式转换** | `name` 表多语言编辑、`OS/2 fsType` 受控修改（默认策略禁用）、自动按规范排序表目录并重算所有表校验和及 `head.checkSumAdjustment`、往返自校验、TTF/OTF ⇄ WOFF 1.0 双向无损转换、TTC/OTC 集合拆包 |
| **企业治理与导出** | 商业厂商与开源协议自动识别、企业授权登记与全库合规降险、HTML5 可打印样张（目录/瀑布图/字符表/详情页）、192 DPI PNG 快照、清单/合规报告 Excel CSV、ADMX/ADML 组策略、本地审计日志、11 命令 `zhiti.exe` CLI |

---

## 3. 总体架构与进程模型

### 3.1 分层架构（Clean Architecture + MVVM）

```mermaid
flowchart TD
    subgraph UI["表示层 ZhiTi.App (WinUI 3 + Win2D)"]
        V["MainWindow / ShellPage (Fluent 2 XAML)"] --> VM["MainViewModel / FontFaceViewModel"]
        C["FontPreviewCanvas (Win2D + DirectWrite 双引擎)"]
    end
    subgraph APP["应用层 ZhiTi.Application"]
        S["FontScanService / FontInstallService / FontEditService<br/>DocumentFontAnalyzer / VaultService / SpecimenExportService / FontWatcherService"]
    end
    subgraph DOMAIN["领域层 ZhiTi.Core"]
        E["实体 / 枚举 / 仓储与服务接口 (零外部依赖)"]
    end
    subgraph INFRA["基础设施层"]
        OT["ZhiTi.OpenType (C# 14 Span 解析/校验/写入/WOFF/QuickMatch)"]
        DB["ZhiTi.Data (SQLite WAL + FTS5 trigram)"]
        OS["ZhiTi.Platform (LibraryImport Win32 / 注册表 / 组策略 / Broker 客户端)"]
    end
    BR["ZhiTi.Broker (UAC 提权进程)"]
    SC["ZhiTi.Scanner (stdio 隔离解析进程)"]
    CLI["ZhiTi.Cli (zhiti.exe 命令行工具)"]

    VM --> S
    CLI --> S
    S --> E
    S --> OT
    S --> DB
    S --> OS
    OS -- "ACL 命名管道 JSON-RPC" --> BR
    SC --> OT
```

### 3.2 多进程安全边界

| 进程 | 权限级别 | 职责 |
|---|---|---|
| `ZhiTi.App.exe` | 标准用户（Medium IL） | WinUI 3 桌面界面、本地索引、双引擎预览、会话激活、用户级安装 |
| `ZhiTi.Broker.exe` | 管理员（UAC 按需拉起） | 仅处理 `%WINDIR%\Fonts` 与 HKLM 安装/卸载；启动启用 `LOAD_LIBRARY_SEARCH_SYSTEM32`、限制管道 ACL、复制临时文件防 TOCTOU 并二次校验字体完整性，父进程退出时自动终止 |
| `ZhiTi.Scanner.exe` | 独立子进程 | 通过 stdio JSON-RPC 隔离解析不受信任字体文件 |
| `zhiti.exe` | 随调用者 | 11 项企业自动化运维命令行工具 |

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
├── Directory.Build.props           # LangVersion=14、Nullable=enable、CPM 与统一产品元数据
├── Directory.Packages.props        # 中央包版本锁定
├── global.json                     # 锁定 .NET 10 SDK
├── src/
│   ├── ZhiTi.Core/                 # 领域模型与抽象接口
│   ├── ZhiTi.OpenType/             # 纯托管 OpenType 解析、校验、分类、合规、QuickMatch、写入与 WOFF 1.0 转换
│   ├── ZhiTi.Data/                 # SQLite WAL + FTS5 仓储
│   ├── ZhiTi.Ipc/                  # Broker / Scanner JSON-RPC 契约
│   ├── ZhiTi.Platform/             # Win32 LibraryImport、注册表、组策略与 Broker 客户端
│   ├── ZhiTi.Application/          # 业务服务、文档缺字检测、样张导出、Vault 与目录监听
│   ├── ZhiTi.App/                  # WinUI 3 + Win2D 桌面应用与图标资产
│   ├── ZhiTi.Broker/               # 提权助手进程
│   ├── ZhiTi.Scanner/              # 隔离解析工作进程
│   └── ZhiTi.Cli/                  # zhiti.exe 命令行工具
├── tests/
│   ├── ZhiTi.OpenType.Tests/       # 9 项核心解析/编辑/WOFF/QuickMatch/畸形样本测试
│   └── ZhiTi.Application.Tests/    # 5 项 FTS5/文档缺字/策略审计/Vault/持久激活集成测试
├── policy/                         # ADMX / ADML 组策略模板
├── build/                          # Generate-AppIcons.ps1、Package-Release.ps1、ZhiTiFontManager.iss
└── docs/                           # 本文档
```

---

## 5. 核心模块实现细节

### 5.1 C# 14 与纯托管 OpenType 引擎（`ZhiTi.OpenType`）
- **C# 14 特性应用**：
  - `extension(ReadOnlySpan<byte>)` / `extension(Span<byte>)` 扩展成员实现零分配大端读写（`U16`/`I16`/`U32`/`Fixed1616`/`Tag`/`CalcOpenTypeChecksum`）。
  - `field` 关键字实现领域实体属性自校验；`CommunityToolkit.Mvvm` 8.4 `partial` 属性实现 AOT 友好的可观察属性。
- **表解析与校验**：
  - 解析 `name`（优先 `zh-CN 0x0804`，次选 `en-US 0x0409`，内置纯托管 `MacRomanDecoder`）、`OS/2`、`head`、`hhea`、`maxp`、`post`、`cmap`（Format 12 + Format 4 区间合并）、`fvar`、`GSUB`/`GPOS`、`COLR`/`SVG `/`sbix`/`CBDT`。
  - `FontValidator` 校验必需表、轮廓表、表区间重叠、逐表校验和与整文件 `head.checkSumAdjustment`。
- **二进制编辑与 WOFF 1.0 转换**：
  - `OpenTypeWriter` 按 OpenType 规范对表按 Tag 字典序重排、4 字节零填充对齐、移除因修改失效的 `DSIG` 表、先将 `head.checkSumAdjustment` 清零计算整文件校验和再写回 `0xB1B0AFBA - wholeChecksum`。
  - `WoffConverter` 利用内置 `ZLibStream`（`CompressionLevel.SmallestSize`）实现 TTF/OTF ⇄ WOFF 1.0 双向无损转换（仅当压缩后严格小于原始表长时存储压缩流，严格遵循 WOFF 1.0 规范）。
- **离线 QuickMatch（`FontSimilarityEngine`）**：
  - 权重分配：自动分类 28%、脚本与汉字覆盖重合度 18%、字重接近度 16%、PANOSE 10 维加权距离 16%、斜体/等宽一致性 14%、垂直 Ascender/UPM 与宽度比例 8%。支持按 `ComplianceRisk` 过滤仅推荐免费或已授权商用替代字体。

### 5.2 本地文档缺字检测（`DocumentFontAnalyzer`）
- **OOXML（`.docx`/`.pptx`/`.xlsx`）**：使用 `System.IO.Compression.ZipArchive` + `XDocument` 扫描 `fontTable.xml`、`styles.xml`、`document.xml`、`slide*.xml`、`theme*.xml` 中的 `w:font`、`w:rFonts`、`a:latin`/`a:ea`/`a:cs`，过滤 `+mj-lt` 等主题占位符。
- **PDF（`.pdf`）**：扫描 `/BaseFont /Name`，解码 `#XX` 十六进制转义并剥离 6 字符子集标签（如 `ABCDEF+FZLTHK` → `FZLTHK`）。
- **SVG / HTML / CSS**：分离匹配 CSS `font-family: ...` 列表与 XML `font-family="..."` 属性，排除 `sans-serif`/`serif`/`monospace` 等通用字体族。
- **智能索引匹配**：同时注册 `DisplayFamily`、`FamilyName`、`FullName`、`PostScriptName` 以及 PostScript 连字符前缀（如 `FZLTHK-Regular` → `FZLTHK`），精准区分 `Ready`、`ActivatableFromLibrary` 与 `Missing`。

---

## 6. Windows 字体机制与安全设计

- **字体目录与注册表**：
  - 系统级：`%WINDIR%\Fonts` + `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts`（值数据为文件名）。
  - 当前用户级：`%LOCALAPPDATA%\Microsoft\Windows\Fonts` + `HKCU\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts`（值数据为完整路径）。
- **Win32 互操作（`NativeMethods`）**：全部使用 `[LibraryImport]`，包括 `AddFontResourceExW`、`RemoveFontResourceExW`、`SendMessageTimeoutW(HWND_BROADCAST, WM_FONTCHANGE, SMTO_ABORTIFHUNG, 1000ms)`（防止挂起窗口卡死）与 `MoveFileExW(MOVEFILE_DELAY_UNTIL_REBOOT)`。
- **安全纵深防御**：
  - 拒绝安装符号链接/重解析点（`FileAttributes.ReparsePoint`）；
  - 256 MB 单文件安全解析上限与全 Span 边界校验，畸形字体不抛未处理异常；
  - 提权助手 `ZhiTi.Broker` 强制限制删除路径位于 `%WINDIR%\Fonts` 内、先复制临时文件再校验防 TOCTOU、限制管道 ACL 仅当前用户与 SYSTEM 可访问；
  - 组策略默认关闭 `AllowFsTypeEditing`，所有敏感操作均写入本地不可抵赖审计表。

---

## 7. 数据库与全文检索设计

数据库位于 `%LOCALAPPDATA%\ZhiTiFontManager\zhiti.db`，开启 `PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;`：

- 核心表：`font_sources`、`font_files`、`font_faces`（含 `auto_activate` 持久激活列与 `base_compliance_risk`/`compliance_risk` 双列以支持授权增删无损重算）、`collections`、`collection_faces`、`tags`、`face_tags`、`licenses`、`audit_logs`。
- 全文索引：`CREATE VIRTUAL TABLE font_fts USING fts5(..., tokenize = 'trigram')`——原生支持中文任意 3 字以上子串匹配；查询词少于 3 字符时自动回退多列 `LIKE` 查询。
- 预置 5 套智能集合（可变字体、等宽编程字体、中文字体、高风险商业字体、彩色字体），通过序列化 `FontQueryFilter` JSON 与用户当前筛选条件实时合并。

---

## 8. Fluent 2 UI/UX 与双引擎渲染

- **层次化浅/深色主题**：
  - `MainWindow` 采用 `MicaBackdrop Kind="BaseAlt"`，主工作区使用 `AppWorkspaceBgBrush`（浅色 `#F3F5F9` / 深色 `#181A1F`），卡片采用 `AppCardBgBrush`（浅色纯白 `#FFFFFF` + `#E1E5EE` 描边 / 深色 `#23262D` + `#343843` 描边）。
  - 列表状态与风险徽章采用静态共享半透明淡彩画刷（零额外 GC 分配）；检查器采用 7 项紧凑分段式标签栏替代旧式 `Pivot`；标题栏一键切换浅/深色并同步更新原生窗口控制按钮前景色。
- **双引擎预览控件（`FontPreviewCanvas`）**：
  - **已安装 / 已激活字体**：通过 Win2D `CanvasControl` + `CanvasTextLayout` 渲染，支持瀑布图、竖排 CJK、OpenType 排版特性、基于 `LineMetrics` 的行顶/基线/下行辅助标尺、行距调节与 192 DPI `CanvasRenderTarget` PNG 导出，内置 `try/catch` 安全回退避免任何单款异常字体导致崩溃。
  - **未安装本地字体**：自动切换至 WinUI 3 原生 XAML DirectWrite 文件加载渲染（`filePath#FamilyName`），避免 Win2D 不支持本地驱动器 URI 抛出 `COMException (0x800700A1)`。
- **非阻塞加载**：选中字体后的 `cmap` 覆盖率、字形表与 QuickMatch 计算均在 `Task.Run` 后台线程执行并支持取消令牌，点击 40 MB+ CJK 字体依然顺滑响应。

---

## 9. 企业组策略、合规与 CLI

- **组策略模板**：`policy/ZhiTiFontManager.admx` + `policy/zh-CN/ZhiTiFontManager.adml`，映射至 `HKLM\SOFTWARE\Policies\ZhiTi\FontManager`。
- **合规分析**：综合 `OS/2 achVendID`、`name` 表（版权/厂商/许可证）与文件路径自动识别方正、汉仪、华康、造字工房、文鼎、Monotype、Adobe、Microsoft 与 SIL OFL/Apache 开源字体。
- **CLI（`zhiti.exe`）**：基于 `System.CommandLine 2.0.15`，提供 `scan`、`list`、`verify`、`install`、`activate`、`edit-name`、`unpack-ttc`、`convert`、`check-doc`、`similar`、`report` 共 11 个子命令。

---

## 10. 测试验证与打包分发

### 10.1 自动化测试覆盖（14/14 全部通过）
- `ZhiTi.OpenType.Tests`（9 项）：合成 TTF 本地化与覆盖率解析、编辑往返校验和验证、3 类畸形字体抗崩溃测试、真实系统字体 `segoeui.ttf` / `msyh.ttc` 解析与 TTC 拆包、开源协议合规判定、WOFF 1.0 双向无损往返转换、QuickMatch 相似排序与安全替代筛选。
- `ZhiTi.Application.Tests`（5 项）：SQLite FTS5 `trigram` 中英文检索与重复检测、企业授权登记合规重算、组策略与 RBAC 拦截审计、Vault SHA-256 去重与 HTML/CSV 导出、DOCX/PDF/CSS 文档缺字检测、持久激活与 WOFF 转换服务集成测试。

### 10.2 双模式安装包打包管线（`build/Package-Release.ps1` + `ZhiTiFontManager.iss`）
1. 分别以 `SelfContained=false` 与 `SelfContained=true`（均内置 `WindowsAppSDKSelfContained=true`）发布主程序及 `Broker`/`Scanner`/`CLI`，并显式同步 WinUI 3 编译产物 `App.xbf`、`MainWindow.xbf`、`Views\ShellPage.xbf` 与 `ZhiTi.App.pri`。
2. 对两种模式自动执行 **10 秒实机 UI 启动与渲染冒烟测试**（校验窗口句柄且 `crash.log` 不存在）。
3. 通过 SHA-256 三路分包拆分为 `pkg-common`（公共文件）、`pkg-sc-only`（独立 .NET 10 运行时与配置）、`pkg-fd-only`（框架依赖配置），由 Inno Setup 6 编译为单一安装程序：
   - 安装向导自动检测系统 `.NET 10` 运行时，允许用户自由选择 **完整安装（内置 .NET 10 独立运行时）** 或 **精简安装（复用本机 .NET 10）**。
   - 同时输出全自包含绿色便携 ZIP，解压即可在任意 Win10/11 (x64) 机器运行。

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
| 方正字库 (Founder) | `FZ` / `FND` / `FNDR`、方正 / Founder（含微软雅黑） | High（未登记授权时） |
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
