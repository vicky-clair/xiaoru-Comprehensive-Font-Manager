# Xiaoru Comprehensive Font Manager

<p align="center">
  <img src="src/ZhiTi.App/Assets/AppIcon_256.png" width="108" height="108" alt="Xiaoru Comprehensive Font Manager Icon" />
</p>

> 一款基于 **C# 14 / .NET 10 (LTS) / WinUI 3 / Windows App SDK 1.8 / Win2D** 开发的**纯本地离线、企业级 Windows 综合字体管理、预览、修改、转换、安装与合规平台**。

综合借鉴 **Printer's Apprentice**、**Extensis Suitcase Fusion 3** 与 **Summitsoft 2000 Fonts Multi 2** 三款经典字体工具的核心理念，并面向中文排版与现代企业治理做了深度增强——**零云端依赖、零订阅锁定、全部数据保存在本地**。

---

## 核心特性总览

| 维度 | 经典工具借鉴 | Xiaoru Comprehensive Font Manager 实现 |
|---|---|---|
| **浏览与预览** | Printer's Apprentice | 双引擎预览（Win2D 硬件加速 + 未安装字体英文名精确匹配 DirectWrite 直览）、高对比度浅/深双主题、段落/瀑布图、竖排 CJK、基线/上下行标尺、行距与字重滑块（100–900）、OpenType 特性（`liga`/`smcp`/`onum`/`ss01`）、192 DPI 高清 PNG 快照 |
| **键盘与字形** | Printer's Apprentice | 可视化 QWERTY 键盘布局（Normal/Shift 两层，点击即追加样例）、18 个 Unicode 区块字形映射表（含 U+XXXX / UTF-8 编码与一键复制） |
| **托管库与激活** | Extensis Suitcase Fusion 3 | SHA-256 去重托管字体库（Vault）、不污染系统目录的**会话级临时激活**与**启动自动恢复的持久激活**、静态集合/智能集合/彩色 `#标签`/星级评分、实时目录变更监听（`FileSystemWatcher`） |
| **相似字体与平替** | Extensis Suitcase Fusion 3 | **离线 QuickMatch 相似字体引擎**（PANOSE 10 维加权 + 分类/字重/脚本/垂直比例），支持勾选 **“仅推荐免费/已授权商用替代字体”** 一键寻找高风险商用字体的安全平替 |
| **自动分类与批量** | Summitsoft 2000 Fonts Multi 2 | 自动识别中文黑体、宋体/明体、楷体、仿宋、手写/书法，以及西文 Sans/Serif/Mono/Script/Display/Symbol；支持按分类或集合**批量激活 / 批量停用 / 批量用户级安装** |
| **文档缺字检测** | 排版工作流增强 | 纯本地解析 `.docx` / `.pptx` / `.xlsx` / `.pdf`（支持 PDF 1.5+ Flate `/ObjStm` 压缩对象流）/ `.svg` / `.html` / `.css` 引用的全部字体（支持直接拖放文件进窗口），一键会话激活库中缺失字体 |
| **字体编辑与转换** | 专业字体工程工具 | 修改 `name` 表（含中英文多语言名称）与受策略保护的 `OS/2 fsType` 嵌入权限位（自动重算全部表校验和与 `head.checkSumAdjustment` 并自校验）、**TTF/OTF ⇄ WOFF 1.0 无损转换**、**TTC/OTC 集合拆包** |
| **样张与企业合规** | 企业 IT 与法务治理 | 商业厂商识别（方正、汉仪、华康、造字工房、Monotype 等）与开源协议识别（SIL OFL/Apache）、企业授权登记与全库风险重算、可打印 HTML/PDF 样张与全量分页 CSV 报表、仅限 HKLM 的 ADMX/ADML 组策略、隔离解析子进程、UAC 独立提权进程、SHA-256 防篡改审计哈希链、企业 CLI |

---

## 安装与启动

### 方式一：使用 Windows 安装程序（推荐）
下载或编译生成 `dist\Xiaoru-Comprehensive-Font-Manager-Setup-1.1.0-x64.exe` 后直接双击安装：
- **免管理员默认安装**：默认安装到当前用户目录（`%LOCALAPPDATA%\Programs\XiaoruComprehensiveFontManager`），也可按需选择为所有用户安装。
- **可选内置 .NET 10 独立运行时**：
  - 安装向导会自动检测本机是否已安装 `.NET 10` 桌面运行时。
  - **完整安装（默认）**：勾选 **“内置 .NET 10 独立运行时”**（`SelfContained=true`），无需预先安装任何 .NET 环境，开箱即用。
  - **精简安装**：若目标电脑已安装 `.NET 10 Desktop Runtime (x64)`，取消勾选内置运行时可显著减小磁盘占用。
- **可选集成项**：创建桌面快捷方式、将命令行工具 `zhiti.exe` 自动加入当前用户 `PATH` 环境变量。
- **干净卸载**：可通过 Windows “设置 → 应用 → 已安装的应用” 完整卸载，并自动清理安装时写入的用户 `PATH` 条目。

### 方式二：绿色便携版（免安装）
解压 `dist\Xiaoru-Comprehensive-Font-Manager-1.1.0-win-x64-Portable.zip`（内置 .NET 10 + Windows App SDK 1.8 全自包含运行时），直接双击 `ZhiTi.App.exe` 即可在任意 Windows 10 1809+ / Windows 11 (x64) 电脑上运行。

### 方式三：从源码构建与运行
**环境要求**：Windows 10 (1809 / 17763) 及以上或 Windows 11、[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（10.0.100+）、Windows 10/11 SDK (`10.0.26100.0`)。

```powershell
# 1. 克隆仓库
git clone https://github.com/vicky-clair/xiaoru-Comprehensive-Font-Manager.git
cd xiaoru-Comprehensive-Font-Manager

# 2. 构建整个解决方案（12 个项目）
dotnet build ZhiTi.slnx

# 3. 运行全部自动化测试（19 项单元与安全集成测试）
dotnet test ZhiTi.slnx

# 4. 启动 WinUI 3 桌面应用
dotnet run --project src/ZhiTi.App/ZhiTi.App.csproj

# 5. 一键打包安装程序（需安装 Inno Setup 6）与便携 ZIP
pwsh -ExecutionPolicy Bypass -File build/Package-Release.ps1
```

---

## 详细使用指南

### 1. 字体浏览、搜索与筛选
- **首次启动**：软件会自动扫描 Windows 系统字体（`C:\Windows\Fonts`）、当前用户字体与托管库 Vault，建立本地 SQLite + FTS5 `trigram` 全文索引。
- **全文检索**：顶部搜索框支持中英文子串模糊检索（例如输入“方正兰”可命中“方正兰亭黑”），覆盖家族名、PostScript 名、厂商、设计师与版权声明。
- **多维筛选与快捷分类**：左侧导航栏可按中文黑体/宋体/楷体/西文衬线/无衬线/等宽等分类一键浏览；中间工具栏可叠加按格式、脚本（汉字/拉丁/日文/西里尔/希腊/Emoji）、仅可变字体、仅等宽、字体集和 `#标签` 筛选。
- **实时预览**：拖动字号滑块（14–72 pt）或在样例框中输入任意文字（或点击“预设样例”），全列表实时同步预览。
- **浅色 / 深色主题**：点击顶部标题栏右侧的 🌙 / ☀ 按钮即可一键切换浅色 / 深色模式（同步联动预览纸张和窗口标题栏按钮）。

### 2. 四种字体使用状态（避免污染系统）
| 操作 | 生效范围 | 持久性 | 所需权限 |
|---|---|---|---|
| **直接预览** | 仅本软件内 | 实时读取 | 无 |
| **临时激活** | 本机所有应用 | 当前 Windows 会话（注销/重启后自动释放） | 标准用户 |
| **持久激活** | 本机所有应用 | 保留在 Vault/原目录，下次启动软件自动恢复激活 | 标准用户 |
| **安装（当前用户 / 所有用户）** | 当前用户或所有用户 | 永久写入用户或系统 Fonts 目录与注册表 | 当前用户免提权；所有用户经 UAC 提权助手完成 |

> 提示：选中字体后，在右侧检查器顶部即可点击 **激活 / 安装 / 入库 Vault / 加入比较 / 加入集合**；在“详情”页签中可开启“持久激活”、设置 1–5 星评分和增删 `#标签`。

### 3. 检查器 7 大工作页签
1. **预览**：支持段落/瀑布图切换、竖排 CJK、基线/行顶/下行辅助标尺、行距滑块、OpenType 特性开关（`liga`/`smcp`/`onum`/`ss01`）、白纸/暗房/米黄背景切换，以及一键导出 192 DPI 高清 PNG 快照。
2. **键盘**：可视化 QWERTY 键盘键位，支持常规 / Shift 上档符号切换，点击任意键帽可直接把字符追加到当前预览样例文本。
3. **字形**：选择任意 Unicode 区块浏览该字体实际覆盖的所有字形，点击可查看 `U+XXXX`、UTF-8 编码并一键复制字符。
4. **相似（QuickMatch）**：离线列出风格最接近的本地字体及相似度百分比与匹配原因；勾选 **“仅推荐免费/已授权商用替代字体”** 可快速找到商业字体的合规替代方案并一键加入对比。
5. **详情**：完整展示 OpenType 元数据（家族/子族、PostScript 名、PANOSE、可变轴范围、OpenType 特性、`fsType` 嵌入位、SHA-256、文件路径），支持在资源管理器中定位文件。
6. **覆盖**：展示 GB2312 核心简体汉字、ASCII、Latin-1、CJK 统一表意文字、日文假名、西里尔、希腊文覆盖率进度条及缺字示例。
7. **编辑**：修改中英文家族名、子族名、全名、版本号、版权声明及受策略控制的 `fsType`，另存为新文件（自动重算校验和并自校验，不覆盖原件）；同时支持 **TTF/OTF ⇄ WOFF 1.0 转换** 与 **TTC/OTC 拆包**。

### 4. 本地文档缺字检测 & 拖拽快捷操作
- **拖放字体文件**：将 `.ttf` / `.otf` / `.ttc` / `.otc` / `.woff` / `.woff2` 拖入软件窗口，自动按 SHA-256 去重导入 Vault 托管库并完成索引。
- **拖放设计/办公文档**：将 `.docx` / `.pptx` / `.xlsx` / `.pdf` / `.svg` / `.html` / `.css` 拖入窗口（或进入左侧“文档缺字检测”页选择文件），离线扫描文档引用的全部字体，自动比对本地库并支持 **“一键激活全部库中缺失字体”**。

### 5. 批量操作、重复检测与合规报表
- **批量操作**：在当前筛选分类或字体集页面点击工具栏 **批量操作 ▾**，可执行批量临时激活、批量停用或批量用户级安装。
- **重复与损坏检测**：进入左侧“重复与损坏检测”，自动分组显示 SHA-256 完全相同的冗余副本、PostScript 同名版本冲突，以及结构/校验和损坏的字体文件。
- **授权与合规中心**：在左侧“授权与合规中心”登记企业已采购的字体授权编号及匹配关键词（如 `方正`、`汉仪`、`FZ`），系统会立即全库重算风险级别，并可从顶部 **样张/导出 ▾** 导出 HTML 可打印样张、全库清单 CSV 或商业合规报告 CSV。

---

## 命令行工具 (`zhiti.exe`) 参考

安装时勾选“添加到 PATH”后（或在安装目录/构建输出目录中）可直接使用命令行批量运维：

```powershell
# 扫描指定目录（留空则扫描所有已启用字体源）
zhiti scan D:\TeamFonts --recursive
zhiti scan

# 查询已索引字体（支持表格与 JSON 输出）
zhiti list --search "思源"
zhiti list --high-risk --format json > high_risk.json

# 校验单个字体文件的表结构、校验和、汉字覆盖率与商业风险
zhiti verify C:\Windows\Fonts\msyh.ttc

# 安装字体（user 为当前用户免提权，machine 触发 UAC 全机安装）
zhiti install .\BrandSans.otf --scope user
zhiti install .\BrandSans.otf --scope machine --overwrite

# 会话级临时激活字体
zhiti activate .\DisplayFont.ttf

# 编辑 name 表元数据并另存为新文件（自动重算校验和）
zhiti edit-name .\in.ttf --out .\out.ttf --family "CorpSans" --zh-family "企业无衬线"

# 将 TTC/OTC 集合拆包为独立 TTF/OTF 文件
zhiti unpack-ttc C:\Windows\Fonts\msyh.ttc --out-dir .\unpacked

# TTF/OTF/TTC 与 WOFF 1.0 双向无损转换
zhiti convert .\BrandSans.ttf --out .\BrandSans.woff
zhiti convert .\BrandSans.woff --out .\BrandSans_restored.ttf

# 离线检测文档缺字（加 --activate 可自动临时激活库中匹配字体）
zhiti check-doc .\proposal.docx --activate
zhiti check-doc .\poster.pdf

# 离线相似字体推荐（加 --safe-only 仅推荐免费/已授权替代字体）
zhiti similar "微软雅黑" --safe-only

# 导出企业商业字体合规报告（Excel UTF-8 BOM CSV）
zhiti report --out .\compliance_report.csv
```

---

## 企业组策略（ADMX / ADML）部署

模板位于 `policy/ZhiTiFontManager.admx` 与 `policy/zh-CN/ZhiTiFontManager.adml`，复制到域控 `PolicyDefinitions` 或本机 `C:\Windows\PolicyDefinitions\` 后即可在组策略编辑器中管控以下注册表键（`HKLM\SOFTWARE\Policies\ZhiTi\FontManager`）：

| 策略项 | 类型 | 默认值 | 说明 |
|---|---|---|---|
| `AllowUserInstall` | DWORD | `1` | 是否允许当前用户级安装 |
| `AllowSystemInstall` | DWORD | `1` | 是否允许经 Broker 提权的系统级安装 |
| `AllowFontEditing` | DWORD | `1` | 是否允许编辑字体 `name` 表元数据 |
| `AllowFsTypeEditing` | DWORD | `0` | 是否允许修改 `OS/2 fsType` 嵌入权限位（默认禁用） |
| `BlockedVendors` | MULTI_SZ | 空 | 禁止安装的厂商 ID 或厂商名称列表（如 `FZ`、`HY`） |

---

## 注意事项与常见问题

1. **法律与版权合规提醒**：
   - 修改字体元信息（尤其是 `OS/2 fsType` 嵌入许可位、版权字段、厂商名）可能违反商业字体的最终用户许可协议（EULA）。本工具默认通过策略禁用 `fsType` 编辑，且所有修改均另存为新文件并写入本地审计日志，请仅在拥有合法授权的前提下使用编辑功能。
   - Windows 自带的部分中文字体（例如由方正设计的 `微软雅黑 msyh.ttc`）虽预装在系统目录中，但用于商业出版/平面广告仍可能需要字库厂商商业授权，合规引擎会将其标注为高风险以便企业法务核查。
2. **Windows“不受信任字体阻止”策略**：
   - 若企业终端开启了 Windows 内核级 Untrusted Font Blocking 策略，GDI 会拒绝加载 `%WINDIR%\Fonts` 目录之外的字体文件，从而导致“会话级临时激活”失败。可在软件“企业策略与设置”页查看检测结果，此时建议改用用户级或系统级安装。
3. **本地数据与日志路径**：
   - 本地 SQLite 索引库：`%LOCALAPPDATA%\ZhiTiFontManager\zhiti.db`
   - 托管字体库（Vault）：`%LOCALAPPDATA%\ZhiTiFontManager\Vault\`
   - 运行异常诊断日志：`%LOCALAPPDATA%\ZhiTiFontManager\crash.log`（若遇异常请优先查看该文件）
4. **卸载被占用的字体**：
   - 若某款已安装字体正被 Word / Photoshop 等进程占用无法立即删除，卸载服务会自动调用 `MoveFileEx(MOVEFILE_DELAY_UNTIL_REBOOT)` 安排系统在下次重启时自动清理。
5. **代码命名空间说明**：
   - 本项目最初在原型阶段采用内部代号 `ZhiTi`，现已正式定名为 **Xiaoru Comprehensive Font Manager**；为保持工程结构稳定与向下兼容，C# 内部命名空间与项目名仍保留 `ZhiTi.*`。

---

## 工程目录结构

```text
├── ZhiTi.slnx                          # .NET 10 解决方案（12 个项目）
├── Directory.Build.props               # C# 14、Nullable、分析器与统一元数据配置
├── Directory.Packages.props            # 中央 NuGet 包版本管理（CPM）
├── global.json                         # 锁定 .NET 10 SDK
├── src/
│   ├── ZhiTi.Core/                     # 领域实体、枚举与接口（零外部依赖）
│   ├── ZhiTi.OpenType/                 # 纯托管 OpenType 解析/校验/分类/合规/QuickMatch/写入/WOFF 转换
│   ├── ZhiTi.Data/                     # SQLite WAL + FTS5 trigram 全文检索与审计仓储
│   ├── ZhiTi.Ipc/                      # Broker / Scanner 进程间 JSON-RPC 契约
│   ├── ZhiTi.Platform/                 # LibraryImport Win32 互操作、字体注册表、组策略与提权客户端
│   ├── ZhiTi.Application/              # 并行扫描、安装激活、受控编辑、Vault、文档缺字检测、样张导出、目录监听
│   ├── ZhiTi.App/                      # WinUI 3 + Win2D 桌面应用（Fluent 2 浅/深色主题）
│   ├── ZhiTi.Broker/                   # UAC 按需提权助手（ACL 管道 + TOCTOU 防护）
│   ├── ZhiTi.Scanner/                  # 隔离解析子进程（stdio JSON-RPC）
│   └── ZhiTi.Cli/                      # 企业命令行工具 zhiti.exe
├── tests/
│   ├── ZhiTi.OpenType.Tests/           # OpenType 引擎、WOFF 转换、QuickMatch 与畸形样本测试（9 项）
│   └── ZhiTi.Application.Tests/        # SQLite FTS5、文档缺字检测、策略审计与 Vault 测试（5 项）
├── policy/                             # Active Directory / Intune ADMX & ADML 组策略模板
├── build/                              # 图标生成脚本、双模式打包脚本与 Inno Setup 安装脚本
└── docs/                               # 详细技术架构参考文档
```

更深入的底层协议、数据表设计、安全架构与开发细节，请参阅 [docs/Xiaoru-Comprehensive-Font-Manager-技术参考文档.md](docs/Xiaoru-Comprehensive-Font-Manager-技术参考文档.md)。
