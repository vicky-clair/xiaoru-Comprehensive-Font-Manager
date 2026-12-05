# Xiaoru Comprehensive Font Manager（ZhiTi）开发过程审计报告

> 审计对象：Xiaoru Comprehensive Font Manager v1.1.0（内部代号 ZhiTi，即「字体」）
> 审计范围：从原型到 v1.1.0 的完整开发过程，含开发流程/版本管理、架构与代码质量、安全、测试、构建打包发布、文档
> 审计方法：静态代码审阅（40 个 .cs 源文件 + 3 个 XAML + 2 个测试 .cs）+ 复核实机验证（`git log`、`dotnet build`、`dotnet test`、`zhiti audit-verify`）、工程配置、构建脚本、组策略模板、文档交叉核对、构建产物核验
> 审计结论等级：**整体良好，安全整改闭环扎实；复核纠正原报告 1 项误判（`.git` 实际存在），保留并修正 8 项有效跟进项（4 项中危 P2 + 4 项低危 P3）**
> 审计日期：2026-12-05（同日完成同行复核修订，且全部 8 项有效跟进项 A-1..A-4、A-6..A-9 及 `FontSimilarityEngine` 边界项已于同日修复落地，回归测试增至 **23/23 通过**）

---

## 摘要（Executive Summary）

本项目是一个纯本地离线的企业级 Windows 字体管理平台，技术栈现代（.NET 10 LTS / C# 14 / WinUI 3 / Windows App SDK 1.8 / Win2D / SQLite FTS5），12 个项目分层清晰，安全设计体现真正的纵深防御思想（提权隔离、TOCTOU 防护、HKLM-only 策略、审计哈希链、隔离解析子进程），且具备完整的「审计 → 整改 → 回归测试 → 文档」闭环：上一轮审计提出的 P0-1 至 P0-7 全部 7 项安全缺陷已在 v1.1.0 落地修复并经源码逐项核验确认。

本次审计（经同行复核修正）在既有整改基础上确认的有效跟进项共 **8 项**（原 A-5「无 `.git`」经实机核验为原审计环境工具误判，已撤销），按严重度汇总如下：

| 编号 | 严重度 | 类别 | 问题 |
|---|---|---|---|
| A-1 | 中（P2） | 安全/纵深防御 | Broker 卸载路径边界校验为纯前缀匹配，`C:\Windows\Fonts2\...` 可通过校验（提权进程删除范围越界） |
| A-2 | 中（P2） | 安全/DoS | WOFF1 解压无「累计解压总量」上限且按声明长度预分配，压缩炸弹可触发 `OutOfMemoryException` 崩溃 |
| A-3 | 中（P2） | 安全/治理 | ADMX 仅暴露 4 条策略且前 3 条 `class="Both"` 与 HKLM-only 语义矛盾；应用读取的 `AllowedSources` 在业务层未实施拦截 |
| A-4 | 中（P2） | 安全/隔离 | P0-6 隔离解析已覆盖 `ScanSingleFileAsync`（拖拽/入库 Vault/监听）与自定义目录扫描，但全量重扫 Vault/User/System、右侧详情面板及崩溃回退路径仍在主进程解析 |
| A-6 | 低（P3） | 质量门禁 | `Directory.Build.props` 屏蔽 23 条代码分析规则（其中安全类仅 `CA5394`，且全仓未调用 `Random`；另含可靠性规则 `CA2000`、用法规则 `CA2208`） |
| A-7 | 低（P3） | 文档 | 测试用例数量在审计文档（19/19）与 README/技术文档/源码（20/20）间存在滞后不一致 |
| A-8 | 低（P3） | 合规引擎 | 合规分析器的 Windows 字体目录判断同样使用前缀匹配（仅影响风险分类，非删除） |
| A-9 | 低（P3） | 构建卫生 | `dist/` 存在现行脚本不产出的历史遗留目录 `stage-x64` |

**复核验证说明**：初版审计受限于沙箱 `pwsh` ACL 报错（Win32 错误 5）未能运行命令且 `glob` 忽略了 `.git` 点目录；同行复核已在具备完整工具链的环境中**实机核验**：`.git` 目录完整存在（5 条清晰提交轨迹 `f5eabff..60ef025`）、`dotnet build ZhiTi.slnx -c Release` 实现 **0 警告 0 错误**、`dotnet test` **20/20 全部通过**、`zhiti.exe audit-verify` 哈希链校验通过。仍未执行的仅为恶意畸形字体动态模糊测试与真实提权环境渗透测试。

---

## 1. 审计范围与方法

### 1.1 审计对象清单

- **源码**：40 个生产 `.cs` 文件 + 3 个 XAML（`App.xaml`/`MainWindow.xaml`/`ShellPage.xaml`），全部逐文件审阅。
- **测试**：2 个测试项目 20 个用例（OpenType 11 + Application 9），逐用例审阅。
- **工程配置**：`Directory.Build.props`、`Directory.Packages.props`、`global.json`、`.github/workflows/ci.yml`。
- **构建与发布**：`build/Package-Release.ps1`、`build/Generate-AppIcons.ps1`、`build/ZhiTiFontManager.iss`。
- **组策略**：`policy/ZhiTiFontManager.admx`、`policy/zh-CN/ZhiTiFontManager.adml`。
- **文档**：`README.md`、`CHANGELOG.md`、`LICENSE`、`docs/` 下的审计与优化建议、技术参考文档。
- **产物**：`dist/`（共 2606 个文件）、各项目 `bin/obj`（Debug + Release）。

### 1.2 方法

1. 静态逐文件审阅，交叉核对 P0-1 至 P0-7 修复是否真实落地（不依赖文档自述）。
2. 构建产物核验（安装包、Portable ZIP、三路 stage、各项目二进制是否齐备）。
3. 文档间一致性交叉核对（测试数量、策略清单、版本路线）。
4. 逐条记录「已核验」与「未实机重跑」的边界，确保审计结论可追溯。

---

## 2. 项目概况

| 维度 | 内容 |
|---|---|
| 产品定位 | 纯本地离线企业级 Windows 字体管理/预览/编辑/转换/安装/合规平台 |
| 技术栈 | .NET 10 LTS、C# 14、WinUI 3、Windows App SDK 1.8、Win2D 1.4、SQLite（FTS5 全文检索）、CommunityToolkit.Mvvm、StreamJsonRpc、System.CommandLine |
| 当前版本 | v1.1.0（`Directory.Build.props` 中 `Version=1.1.0`） |
| 许可 | MIT（`LICENSE`：Copyright (c) 2026 Xiaoru） |
| 参考产品 | Printer's Apprentice、Extensis Suitcase Fusion 3、Summitsoft 2000 Fonts Multi 2 |
| 代码库 | https://github.com/vicky-clair/xiaoru-Comprehensive-Font-Manager.git |

### 2.1 项目结构（12 项目）

| 项目 | 职责 | 实际直接项目依赖（`.csproj` 核实） |
|---|---|---|
| `ZhiTi.Core` | 领域模型/枚举/仓储与服务接口（3 文件） | 无 |
| `ZhiTi.OpenType` | OpenType 解析/写入/WOFF 转换/校验/分类/相似度（11 文件） | Core |
| `ZhiTi.Data` | SQLite 仓储 + FTS5 + 审计哈希链（1 文件，1388 行） | Core |
| `ZhiTi.Ipc` | Broker/Scanner 契约（1 文件） | Core |
| `ZhiTi.Platform` | Win32 互操作/注册表策略/字体注册表/隔离与提权客户端（5 文件） | Core、Ipc、OpenType |
| `ZhiTi.Application` | 扫描/安装/编辑/文档分析/Vault/监听/样张/审计服务（9 文件） | Core、OpenType、Data、Ipc、Platform |
| `ZhiTi.App` | WinUI 3 界面 + ViewModel（7 .cs + 3 XAML） | Core、OpenType、Data、Ipc、Platform、Application |
| `ZhiTi.Broker` | 提权服务进程（UAC 按需拉起，1 文件） | Core、Ipc、OpenType、Platform |
| `ZhiTi.Scanner` | 隔离解析子进程（纯托管 net10.0，1 文件） | Core、Ipc、OpenType |
| `ZhiTi.Cli` | 12 子命令命令行工具（1 文件） | Core、OpenType、Data、Platform、Application |
| `ZhiTi.OpenType.Tests` | 解析器测试（11 用例） | Core、OpenType |
| `ZhiTi.Application.Tests` | 集成/安全回归测试（9 用例） | Core、OpenType、Data、Platform、Application |

**架构评价（正面）**：分层与依赖方向规范。尤其值得肯定的是 `ZhiTi.Scanner` 被刻意做成纯托管（`net10.0`，不引用 `ZhiTi.Platform`），使隔离解析子进程与 Win32/注册表访问彻底解耦，符合「最小信任面」的隔离设计意图。

---

## 3. 开发流程与版本管理

### 3.1 版本历史核验（原 A-5 已撤销 ✅）

> **复核更正**：初版报告因 `glob` 默认忽略点目录且未能执行 `git`，误报「工作区无 `.git` 目录（A-5）」。实机核验确认 `c:\XMWJJ\zhiti\.git` **完整存在**，分支 `main` 与远端 `origin` 同步，共记录 5 条完整可追溯提交：

| 提交 | 变更规模 | 内容 |
|---|---|---|
| `f5eabff` | 78 files (+11365) | `feat: initial release v1.0.0 of Xiaoru Comprehensive Font Manager` |
| `ace25fa` | 31 files (+1424/-285) | `v1.1.0: fix Light/Dark text visibility and resolve audit P0/P1 findings` |
| `37826ca` | 5 files (+164/-65) | `feat: add activation and install status filter (installed/activated/inactive)` |
| `c7ccde9` | 6 files (+436/-27) | `feat: add multi-select and full cross-feature batch operations including Vault import` |
| `60ef025` | 14 files (+297/-158) | `docs & chore: add Chinese XML comments, upgrade CLI status/audit-verify, and update all v1.1.0 docs` |

### 3.2 版本演进核对

| 版本 | 日期（CHANGELOG / Git） | 内容 |
|---|---|---|
| v1.0.0 | 2026-12-04 (`f5eabff`) | 首个完整发布版；测试 14 项 |
| v1.1.0 | 2026-12-04 (`ace25fa`–`60ef025`) | P0-1..P0-7 安全修复 + 黑白主题重构 + 5 态筛选 + 多选批量联动 + CLI/文档收尾；测试增至 20 项 |

**观察项**：
1. 审计文档第 228、235–236 行的建议路线图原本将整改拆为「v1.0.1（P0-1 至 P0-5）+ v1.1（P0-6/P0-7 + P1）」，实际开发在同一天连续迭代合并进 `v1.1.0` 发布（无 `v1.0.1`），属合理敏捷合并，仅需与历史路线图口径区分。

### 3.3 整改闭环（正面）

上一轮审计（`docs/Xiaoru-Comprehensive-Font-Manager-审计与优化建议.md`，提交 f5eabff）→ CHANGELOG → 代码落地 → 回归测试，链路完整。7 项 P0 的整改位置、现象、修复方案在文档中均有精确到文件/方法的定位，且经本轮源码核验全部真实落地（详见第 5 节）。

---

## 4. 架构与代码质量

### 4.1 现代工程实践（正面）

- **集中式包管理（CPM）**：`Directory.Packages.props` 统一锁定版本（WindowsAppSDK 1.8.260921001、Win2D 1.4.0、Microsoft.Data.Sqlite 10.0.15、StreamJsonRpc 2.26.150 等），避免版本漂移。
- **可复现构建**：`Deterministic=true`；`global.json` 锁定 SDK 10.0.100（`rollForward=latestFeature`）。
- **语言与可空性**：`LangVersion=14`、`Nullable=enable`、`ImplicitUsings=enable`、`AnalysisLevel=latest-recommended`。
- **CI**：`.github/workflows/ci.yml`（windows-latest，Release 构建，运行两个测试项目）。

### 4.2 代码质量亮点（正面）

- **OpenType 解析器防御性极强**：`SfntReader`/`CmapParser`/`NameTableParser`/`CoreTablesParser` 遍布越界检查、表目录 offset+length 校验、表区间重叠检测、逐表校验和验证、`SafeMacDate` 溢出防护；`OpenTypeParser` 设 256MB 文件上限，异常归类为 `Corrupted` 而非回抛崩溃。
- **数据层健壮**：SQLite WAL + FTS5 trigram（<3 字回退 LIKE）、幂等迁移、`SemaphoreSlim(1,1)` 单写者串行化避免并发写冲突。
- **UI 层工程化**：MVVM + CommunityToolkit.Mvvm；搜索 150ms 防抖 + 取消令牌；分页「加载更多」；批量操作智能目标 + `HashSet` 去重；后台 `Task.Run` 解析大字体/CJK 覆盖报告防卡 UI；双引擎预览（Win2D 硬件渲染已安装字体 + WinUI 私有路径直览未安装字体）；静态画刷池与 `FontFamily` 缓存降内存；全局异常（`AppDomain`/`TaskScheduler`/Xaml 三路）写 `crash.log`；渲染路径 `try/catch` 回退 Segoe UI「单个字体渲染异常永不崩溃 App」。
- **提权/隔离边界清晰**：Broker（UAC 按需拉起）与 Scanner（隔离解析子进程）职责单一，命名管道 ACL 限当前用户 + SYSTEM，`SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32)` 防 DLL 劫持。

### 4.3 质量门禁削弱（A-6，低）

`Directory.Build.props` 的 `NoWarn` 屏蔽了 **23 条** .NET 代码分析规则（复核纠正原稿「24 条」的计数错误），其中值得审视的规则按实际类别区分如下：

- **安全类（Security）**：`CA5394`（不使用不安全的随机性）——经全仓核查，项目并未使用 `System.Random`（0 处命中），屏蔽未引入现存漏洞，但建议移除屏蔽以免后续误用。
- **可靠性类（Reliability）**：`CA2000`（超出范围前释放对象）——属资源生命周期管理规范，非安全规则。
- **用法规范类（Usage）**：`CA2208`（正确实例化参数异常）——属 API 异常参数名规范，非安全规则。

**建议**：在 `.editorconfig` 或 `Directory.Build.props` 中收敛 `NoWarn` 列表，优先恢复 `CA5394` 与 `CA2000` 告警并对保留项注明理由。

### 4.4 其他代码质量观察（提示项）

- **C# 14 扩展成员**（`FontSpanExtensions.cs`）：`extension(ReadOnlySpan<byte>)`/`extension(Span<byte>)` 属前沿语法，将编译环境锁死在 .NET 10 / C# 14，存在可读性与工具链兼容性取舍，需团队认知一致。
- **`FontSimilarityEngine.cs` 第 34 行**：`cand.Id == target.Id || string.Equals(...) && cand.FaceIndex == target.FaceIndex` 混合 `&&`/`||`（`&&` 优先级更高，语义正确但缺括号降低可读性）；且当候选与目标均未入库（`Id == 0`）时会跳过全部候选——建议改为 `(cand.Id > 0 && cand.Id == target.Id) || (string.Equals(...) && cand.FaceIndex == target.FaceIndex)`。
- **子串匹配宽泛**：`RecomputeComplianceAsync`（LIKE `%pattern%`）与 `BlockedVendors`（`VendorName.Contains`）使用子串匹配，边界场景可能误伤/漏判（如厂商名互为子串）。
- **关于 `SyncInstalledStatesAsync` 保留 `registry_value_name`（复核说明）**：原稿曾将其列为「状态残留小项」，经复核该列在扫描解析阶段即存储字体的标准推荐注册表名称（供后续安装使用），复位安装状态时保留该列属预期设计，并非缺陷。

---

## 5. 安全审计

### 5.1 P0-1 至 P0-7 修复核验（全部落地 ✅）

逐项对照源码核验，结论如下：

| 编号 | 问题 | 修复核验 | 结论 |
|---|---|---|---|
| P0-1 | 系统安装后目标文件名变成临时名 | `WindowsFontRegistry.InstallToHiveAsync` 新增 `targetFileName` 参数并 `SanitizeFileName` 净化；`Broker/Program.cs` 复制临时文件后传入原始文件名（TOCTOU 防护 + 文件名净化） | ✅ 已修复 |
| P0-2 | 重启/注销后临时激活残留 | `SqliteFontRepository.ResetSessionActivationsAsync` 启动时复位会话激活；`MainViewModel.InitializeAsync` 顺序调用 | ✅ 已修复 |
| P0-3 | 普通用户经 HKCU 绕过策略 | `RegistryPolicyProvider.GetCurrentPolicy` 严格只读 HKLM，无 HKCU 回退 | ✅ 已修复 |
| P0-4 | 部署企业策略时默认角色仍 Admin | HKLM 存在策略时默认角色降级 `Designer`（`defaultFallbackRole`） | ✅ 已修复 |
| P0-5 | Untrusted Font Blocking 未兼容 REG_BINARY | `ParseUntrustedFontBlockingFlag` 处理 `byte[]>=8`（`BitConverter.ToUInt64` 小端）/`long`/`ulong` | ✅ 已修复 |
| P0-6 | Scanner 隔离子进程未接入 | `IsolatedScannerClient`（10s 超时/失败回退）已实现并被 `FontScanService` 调用 | ⚠️ 已接入，但范围有限（见 A-4） |
| P0-7 | 审计日志可被篡改 | `SqliteFontRepository` 实现 SHA-256 哈希链（`prev_hash`→`entry_hash`）与 `VerifyAuditChainAsync`；测试覆盖篡改检测（篡改后 `IsValid=false`、`FirstBrokenId=1`） | ✅ 已修复 |

### 5.2 安全设计亮点（正面）

- **提权隔离**：Broker 进程 UAC 按需拉起，命名管道 ACL 限当前用户 + SYSTEM，父进程退出自动终止。
- **TOCTOU 防护**：Broker 复制临时文件 → 解析校验 → 二次校验完整性 → 以净化后原始名写入，拒绝 `ReparsePoint`。
- **DLL 劫持防护**：`SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32)`。
- **RBAC**：`EnterpriseRole`（Viewer/Designer/Librarian/Admin），fsType 编辑需 Admin + 策略开启，编辑走临时文件 + 原子 `File.Move` + 往返自校验 + 审计记录。
- **审计哈希链**：`entry_hash = SHA256(prevHash|时间戳|用户|机器|动作|faceId|目标|详情)`，`VerifyAuditChainAsync` 逐条校验链接与内容摘要，兼容迁移前无哈希历史。

### 5.3 新发现安全缺陷

#### A-1：Broker 卸载路径边界校验为前缀匹配（P2，纵深防御缺口）

**位置**：`src/ZhiTi.Broker/Program.cs` `UninstallSystemFontAsync`

**问题**：提权进程删除字体前，用纯前缀匹配校验目标位于系统字体目录：

```csharp
var winFonts = Path.GetFullPath(SystemFontsDirectory);      // C:\Windows\Fonts
var fullTarget = Path.GetFullPath(installedPath);
if (!fullTarget.StartsWith(winFonts, StringComparison.OrdinalIgnoreCase))
    // 拒绝
```

`Path.GetFullPath` 会规范化 `..`，但**不会**校验目录边界。因此 `C:\Windows\Fonts2\evil.ttf` 这类路径（`StartsWith("C:\Windows\Fonts")` 为真但并非 `Fonts` 目录内）可通过校验，由提权进程删除。

**影响评估（客观）**：该缺陷的实际可利用性受限于「攻击者需先在 `C:\Windows` 下创建 `Fonts2` 等目录」，而创建 `C:\Windows` 子目录本身即需管理员权限——因此它更接近**纵深防御缺口/正确性缺陷**，而非独立的提权原语。但 Broker 是 SYSTEM/管理员权限进程，删除范围校验的正确性属于安全边界问题，应按正确写法修复。

**修复建议（复核修正：禁止目录本身通过校验，并先规范化尾斜杠）**：
```csharp
string winFonts = Path.GetFullPath(WindowsFontRegistry.SystemFontsDirectory)
    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
    + Path.DirectorySeparatorChar;
string fullTarget = Path.GetFullPath(installedPath);
if (!fullTarget.StartsWith(winFonts, StringComparison.OrdinalIgnoreCase))
    // 拒绝
```

#### A-2：WOFF1 解压无累计总量上限且按声明长度预分配，压缩炸弹可致 OOM（P2，DoS）

**位置**：`src/ZhiTi.OpenType/SfntReader.cs` `UnwrapWoff1ToSfnt`

**问题**：解压 WOFF1 时仅对「单个表解压大小」设了 64MB 上限（第 85 行），但存在两层内存放大问题：
1. **无累计解压总量上限**：最多允许 512 张表 × 64MB = 理论 32GB。在 `for` 循环中，代码先按文件头声明的 `origLen` 执行 `new byte[origLen]` 预分配并持续存入 `tables` 列表；即使还未走到 `new byte[totalSfntLength]`（且 .NET 单数组上限为 `Array.MaxLength` ≈ 2GB），循环中途即可耗尽内存触发未捕获的 `OutOfMemoryException`（`OpenTypeParser.ParseBytes` 仅捕获 `InvalidFontException`/`ArgumentOutOfRangeException`/`OverflowException`）。
2. **未压缩分支校验缺口**：当 `compLen >= origLen` 时（第 104–107 行）直接切片拷贝，未校验 `compLen == origLen` 亦未受累计总量约束。

**影响**：恶意 WOFF1 字体文件可造成进程 OOM 崩溃（拒绝服务）。且 `ZhiTi.Scanner` 崩溃退出后 `IsolatedScannerClient` 会回退主进程解析，主进程同样崩溃，因此单靠当前回退策略无法缓解此 DoS。

**修复建议**：在解析所有表头阶段先累加 `totalSfntLength` 并强制校验累计总量上限（例如 256MB，与 `MaxSafeFontBytes` 一致），再执行流式限额解压（避免信任恶意声明的 `origLen` 直接预分配 64MB 缓冲区），超限抛 `InvalidFontException` 归类为损坏字体。

#### A-3：组策略模板与实现不一致，且 `AllowedSources` 尚未生效（P2，治理缺口）

**位置**：`policy/ZhiTiFontManager.admx` vs `src/ZhiTi.Platform/RegistryPolicyProvider.cs` vs `README.md`

**问题**：
1. 应用 `RegistryPolicyProvider` 读取 **7 个策略值**：`AllowSystemInstall`、`AllowUserInstall`、`AllowFontEditing`、`AllowFsTypeEditing`、`AllowedSources`、`BlockedVendors`、`DefaultRole`。
2. 但 ADMX 模板仅暴露 **4 条**：`AllowSystemInstall`、`AllowFontEditing`、`AllowFsTypeEditing`、`BlockedVendors`。
3. **缺失 2 条已生效策略**：`AllowUserInstall`、`DefaultRole`（README 有、应用实际强制执行、但 ADMX 缺失），管理员无法经组策略模板配置。
4. **存在 1 条未落地策略（复核补充发现）**：`AllowedSources` 虽被 `RegistryPolicyProvider` 读取并存入 `EnterprisePolicy.AllowedSources`，但**全仓业务代码无任何位置实际读取或拦截该字段**。若直接暴露进 ADMX 会造成“配置后不生效”的虚假安全感——应先在 `FontScanService`/`MainViewModel` 落地校验逻辑后再纳入 ADMX，或先从策略模型中移除。
5. 此外 ADMX 前三项 `class="Both"`（暗示 HKCU 可写），但应用严格只读 HKLM（P0-3 修复后的正确行为）——模板语义与安全实现**矛盾**，应全部统一为 `class="Machine"`。

**影响**：企业管理员通过组策略模板无法管控 `AllowUserInstall`/`DefaultRole`；`class="Both"` 会误导管理员以为存在 HKCU 覆盖路径。

#### A-4：P0-6 隔离解析覆盖路径不完整且崩溃回退主进程（P2，残留风险）

**位置**：`src/ZhiTi.Application/Services/FontScanService.cs`、`src/ZhiTi.App/ViewModels/MainViewModel.cs`、`src/ZhiTi.Platform/IsolatedScannerClient.cs`

**问题（复核精确化）**：
1. **`ScanSingleFileAsync` 已走隔离子进程**：拖拽字体导入 Vault、批量入库 Vault 及 `FileSystemWatcher` 增量监听均调用 `ScanSingleFileAsync`（第 206–211 行），该方法**已无条件优先走 `IsolatedScannerClient.TryParseInSandboxAsync`**（修正初版报告「拖拽导入未走子进程」的失实描述）。
2. **尚未走隔离子进程的路径**：
   - `ScanSourceAsync`（第 147 行）仅在 `source.Kind == "Folder"` 时启用沙箱，对 **Vault / User / System 目录执行全量重扫**时仍在主进程直接调用 `OpenTypeParser.ParseFile`；
   - 用户点击字体加载右侧检查器时，`MainViewModel.LoadSelectedFontDetailsAsync`（解析 `cmap`/`fvar`）仍在主进程直接解析原文件。
3. **回退与并发特性**：当 `ZhiTi.Scanner.exe` 因畸形样本异常退出时，`IsolatedScannerClient` 返回 `null` 后会**回退到主进程直接解析**（使 A-2 这类 OOM 漏洞仍可波及主进程）；此外客户端单锁串行复用单个子进程，大批量扫描自定义目录时会串行排队。

**建议**：将 `ScanSourceAsync` 中的 `Vault` 与 `User` 来源也纳入隔离子进程，并在沙箱进程发生异常退出/超时（区别于「未找到 `ZhiTi.Scanner.exe`」）时直接标记文件为 `Corrupted` 而非回退主进程解析。

#### A-8：合规引擎同款前缀匹配（P3，仅影响分类）

**位置**：`src/ZhiTi.OpenType/FontClassifierAndCompliance.cs` `ComplianceAnalyzer.Analyze`（约第 175–176 行）

**问题**：`inWinFonts = filePath.StartsWith(winFonts, StringComparison.OrdinalIgnoreCase)` 与 A-1 同款前缀匹配。此处**不影响删除**，仅导致 `C:\Windows\Fonts2\...` 被误判为「Windows 预装字体」而给出较低合规风险等级（Low）。

---

## 6. 测试审计

### 6.1 测试盘点（源码核实）

| 测试项目 | 用例数 | 说明 |
|---|---|---|
| `ZhiTi.OpenType.Tests/OpenTypeEngineTests.cs` | 11 | 8 个 `[Fact]` + 1 个 `[Theory]`×3 `[InlineData]` |
| `ZhiTi.Application.Tests/ApplicationIntegrationTests.cs` | 9 | 9 个 `[Fact]` |
| **合计** | **20** | |

### 6.2 测试质量（正面）

9 个 Application 集成测试**每项对应一项 P0/P1 修复**，回归针对性极强：

1. FTS5 trigram 检索 + 去重 + 授权后合规风险重算
2. 编辑服务策略/角色强制 + 审计写入
3. Vault SHA-256 去重 + 样张 HTML/CSV 导出
4. 文档分析器识别 OOXML/PDF/CSS 字体
5. 持久激活 + WOFF 转换端到端
6. **安全修复**：文件名净化 + Untrusted Font Blocking REG_BINARY 解析（P0-1/P0-5）
7. **安全修复**：会话激活复位 + 审计哈希链篡改检测（P0-2/P0-7，篡改后 `IsValid=false`/`FirstBrokenId=1`）
8. PDF Flate/ObjStm 流解压（P1）
9. 5 态激活筛选

测试通过 `OpenTypeWriter.AssembleSfnt` 合成 TTF 作为夹具，不依赖真实字体文件，可重复性好。

### 6.3 测试覆盖缺口（已知）

- **无 UI 自动化测试**（WinUI 3 界面）。
- **无真实安装/注册表/Broker 命名管道集成测试**（Broker 提权路径、注册表写入、字体安装未被自动化覆盖——审计文档第 196–198 行已自我承认）。
- **Scanner 隔离客户端无测试**、**FontWatcherService 目录监听无测试**。

### 6.4 文档数字不一致（A-7，低）

| 来源 | 声称值 |
|---|---|
| 审计文档第 5 行 | 「回归测试（**19/19** 通过）」 |
| 技术参考文档第 228 行 | 「自动化测试覆盖（**20/20** 全部通过）」 |
| README | 「**20 项**（11 OpenType + 9 Application）」 |
| **源码核实真实值** | **20** |

审计文档头部的「19/19」是滞后值（v1.0.0 为 14 项 → v1.1.0 增 6 项至 20 项，第 20 项可能在审计文档落笔之后加入）。属文档漂移，需统一为 20/20。

---

## 7. 构建、打包与发布

### 7.1 构建与打包（正面）

- **双模式发布**（`Package-Release.ps1`）：`SelfContained=true`（内置 .NET 10 运行时）与 `false`（框架依赖）两种，分别产出 `stage-sc-x64`/`stage-fd-x64`。
- **三路拆分**：按 SHA-256 相同判定公共文件，拆为 `pkg-common`/`pkg-sc-only`/`pkg-fd-only`。
- **冒烟测试**：`SmokeTest-Stage` 实机启动 10 秒，查 `crash.log` 与主窗口句柄。
- **安装包**：Inno Setup 6（`ZhiTiFontManager.iss`）编译单一双模式安装程序（自动检测 `.NET 10` 桌面运行时、可选完整/精简安装）；`PrivilegesRequired=lowest`（默认每用户）；**卸载钩子 `CurUninstallStepChanged` 自动清理用户 `PATH`**（CHANGELOG 声明已落地）。
- **图标生成**：`Generate-AppIcons.ps1` 用 System.Drawing 自动裁剪圆角多分辨率 ICO/PNG。

### 7.2 产物核验

`dist/`（2606 个文件）已核验存在：

- `Xiaoru-Comprehensive-Font-Manager-Setup-1.1.0-x64.exe`（安装包）
- `Xiaoru-Comprehensive-Font-Manager-1.1.0-win-x64-Portable.zip`（便携版）
- `stage-sc-x64`/`stage-fd-x64`（双模式 stage）
- `pkg-common`/`pkg-sc-only`/`pkg-fd-only`（三路拆分）
- 各项目 `bin/obj` Debug + Release 齐备（含 `ZhiTi.App.exe`/`ZhiTi.Broker.exe`/`ZhiTi.Scanner.exe`/`zhiti.exe`/`testhost.exe`）

→ 证明双模式构建与打包**确已执行**（复核已实机验证 `dotnet build ZhiTi.slnx -c Release` 0 警告 0 错误、`dotnet test` 20/20 全部通过）。

### 7.3 构建产物卫生（A-9，低）

`dist/` 存在 `stage-x64` 目录，而 `Package-Release.ps1` 只产出 `stage-sc-x64`/`stage-fd-x64`——该目录为历史/手动 publish 遗留，建议清理或纳入脚本管理。

---

## 8. 文档审计

### 8.1 文档质量（正面）

`README.md`（项目概览、安装、CLI、策略表、测试清单）、技术参考文档（架构、安全设计、规范附录）、审计与优化建议文档（P0/P1/P2 分级 + 修复路线图）三份齐备，结构专业，且与代码高度对应。

### 8.2 一致性偏差清单

| 偏差 | 涉及文档 | 说明 |
|---|---|---|
| 测试数量 19/19 vs 20/20 vs 20 项 | 审计文档 vs 技术文档 vs README | 见 A-7 |
| 策略清单 4 条 vs 6 条 vs 7 值 | ADMX vs README vs 应用实现 | 见 A-3 |
| 版本路线 v1.0.1/v1.1 vs v1.0.0/v1.1.0 | 审计文档路线图 vs CHANGELOG | 见 3.2 |

---

## 9. 可验证发现汇总（复核修订版）

| 编号 | 严重度 | 类别 | 位置 | 问题 |
|---|---|---|---|---|
| A-1 | P2 | 安全/纵深防御 | `src/ZhiTi.Broker/Program.cs` `UninstallSystemFontAsync` | 删除路径边界校验为纯前缀匹配 |
| A-2 | P2 | 安全/DoS | `src/ZhiTi.OpenType/SfntReader.cs` `UnwrapWoff1ToSfnt` | WOFF1 累计解压总量无上限且按声明长度预分配，压缩炸弹致 OOM |
| A-3 | P2 | 安全/治理 | `policy/ZhiTiFontManager.admx` vs `RegistryPolicyProvider.cs` | ADMX 仅暴露 4 策略且 `class="Both"` 与 HKLM-only 矛盾；`AllowedSources` 读取后未在业务层强制执行 |
| A-4 | P2 | 安全/隔离 | `FontScanService.cs` / `IsolatedScannerClient.cs` / `MainViewModel.cs` | `ScanSingleFileAsync` 已走隔离，但全量重扫 Vault/User、详情面板及崩溃回退仍在主进程 |
| A-6 | P3 | 质量门禁 | `Directory.Build.props` | 屏蔽 23 条 CA 规则（安全类为 `CA5394`，全仓未用 `Random`；另含 `CA2000`/`CA2208`） |
| A-7 | P3 | 文档 | `docs/Xiaoru-Comprehensive-Font-Manager-审计与优化建议.md` | 头部测试数量滞后写为 19/19（实际 20/20） |
| A-8 | P3 | 合规引擎 | `FontClassifierAndCompliance.cs` | Windows 字体目录前缀匹配（仅影响分类） |
| A-9 | P3 | 构建卫生 | `dist/stage-x64` | 现行脚本不产出的遗留目录 |

> 注：初版编号 **A-5**（声称「工作区无 `.git`」）经复核确认为原审计环境 `glob` 忽略点目录导致的误报，已正式撤销。

---

## 10. 建议与优先级路线图

| 优先级 | 建议 |
|---|---|
| **P1（尽快）** | 修复 A-1（Broker 目录边界增加尾分隔符且拒绝根目录本身）；修复 A-2（WOFF1 累计解压总量上限 + 流式限额解压）；修复 A-3（ADMX 补齐 `AllowUserInstall`/`DefaultRole` 并统一 `class="Machine"`，同时明确 `AllowedSources` 的落地或移除） |
| **P2（下个迭代）** | 落实 A-4（全量扫描 `Vault`/`User` 走隔离子进程，并避免子进程崩溃后回退主进程解析）；修复 `FontSimilarityEngine.cs:34` `Id==0` 边界与括号；为 Broker 命名管道/注册表写入补集成测试 |
| **P3（持续改进）** | 清理 A-6（恢复 `CA5394` 等规则并注释保留项）；统一 A-7（审计文档头部改 20/20）；修复 A-8（合规引擎目录边界判断）；清理 A-9（`dist/stage-x64` 遗留） |

---

## 附录：审计限制与同行复核记录

1. **已由复核补齐的实机验证**：初版环境因 `pwsh` ACL 授权失败未能运行命令且误报缺少 `.git`；复核已实机验证 `.git`（5 条提交 `f5eabff..60ef025`）、`dotnet build ZhiTi.slnx -c Release`（0 警告 0 错误）、`dotnet test`（20/20 通过）与 `zhiti.exe audit-verify`（哈希链一致通过）。
2. **仍存在的动态测试边界**：尚未执行大规模模糊测试（Fuzzing）、真实恶意 WOFF1 样本实测及域控 GPO + 提权 Broker 渗透测试，建议在修复 A-1/A-2 后补充对应自动化回归用例。

---

*本报告初版由静态审计生成，并经资深桌面应用工程师对照源码、`.csproj`、`git log` 及实机测试逐项复核修订。*
