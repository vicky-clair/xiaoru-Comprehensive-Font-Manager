# Xiaoru Comprehensive Font Manager — 审计报告与优化建议

> 初始审计对象：v1.0.0（提交 `f5eabff`）  
> 审计日期：2026-12-04  
> **v1.1.0 整改状态**：以下 P0 全部 7 项、高影响 P1 核心项以及二轮同行审计发现（A-1 至 A-4、A-6 至 A-9）均已于 **v1.1.0** 完成代码落地、回归测试（23/23 通过）与双模式安装包验证。

### v1.1.0 整改完成清单

| 编号 | 问题摘要 | 状态 | 实现位置 |
|---|---|---|---|
| **UI 对比度** | 浅色模式白底黑字不可见 / 徽章不随主题刷新 | ✅ 已修复 | `App.xaml`、`ShellPage.xaml(.cs)`、`FontFaceViewModel.cs` |
| **P0-1** | 系统级安装后目标文件名变成临时文件名 | ✅ 已修复 | `WindowsFontRegistry.cs`、`ZhiTi.Broker/Program.cs` |
| **P0-2** | 重启/注销后临时激活状态残留不准 | ✅ 已修复 | `SqliteFontRepository.ResetSessionActivationsAsync`、`MainViewModel.cs` |
| **P0-3** | 普通用户通过 HKCU 绕过安全策略 | ✅ 已修复 | `RegistryPolicyProvider.cs`（安全项严格仅读 HKLM） |
| **P0-4** | 部署企业策略时默认角色仍为 Admin | ✅ 已修复 | `RegistryPolicyProvider.cs`（HKLM 存在策略时默认降级 `Designer`） |
| **P0-5** | Untrusted Font Blocking 未兼容 `REG_BINARY` | ✅ 已修复 | `RegistryPolicyProvider.ParseUntrustedFontBlockingFlag` |
| **P0-6** | 隔离解析子进程 `ZhiTi.Scanner` 未接入 | ✅ 已修复 | `IsolatedScannerClient.cs`、`FontScanService.cs` |
| **P0-7** | 审计日志缺少防篡改校验机制 | ✅ 已修复 | `SqliteFontRepository` SHA-256 哈希链与 `VerifyAuditChainAsync` |
| **P1-1** | 未安装中文字体 DirectWrite 预览回退 | ✅ 已修复 | `OpenTypeParser.cs`、`SqliteFontRepository.cs`、`FontFaceViewModel.cs` |
| **P1-3 / P1-4** | 分类器子串误判与 Windows 预装商用字库标注 | ✅ 已修复 | `FontClassifierAndCompliance.cs`（词边界匹配） |
| **P1-5** | PDF 1.5+ Flate `/ObjStm` 压缩流缺字检测 | ✅ 已修复 | `DocumentFontAnalyzer.cs`（ZLib 流解压 + 64MB/2MB 保护） |
| **P1-7** | 预览页缺少可变字体字重交互滑块 | ✅ 已修复 | `MainViewModel.cs`、`ShellPage.xaml` |
| **P1-9** | 字体列表 500 条上限与 CSV 5000 条截断 | ✅ 已修复 | `MainViewModel.cs`（300/页分页加载 + 全量分页导出） |
| **P1-12 / P1-13** | 异步查询竞态、目录监听重入、单文件扫描回查 | ✅ 已修复 | `MainViewModel.cs`、`FontWatcherService.cs`、`FontScanService.cs` |
| **P1-14** | TTC/OTC 联合注册表名称格式 | ✅ 已修复 | `OpenTypeParser.cs`（`Face1 & Face2 (TrueType)`） |
| **P1-15 / P1-16** | 安装包卫星语言裁剪与卸载自动清理 PATH | ✅ 已修复 | `ZhiTi.App.csproj`、`build/ZhiTiFontManager.iss` |
| **P1-17** | 缺少 LICENSE、CI、CHANGELOG | ✅ 已修复 | `LICENSE`、`.github/workflows/ci.yml`、`CHANGELOG.md` |

---

> 以下为 v1.0.0 原始审计记录（保留供对照与后续 P2 演进参考）：
> 审计方式：通读源码，结合开发过程中的实际运行与崩溃记录做静态分析。**本报告没有做渗透测试，也没有在大字体库（1 万款以上）上做性能压测**，所以性能相关结论是推断，需要实测确认。

优先级说明：
- **P0**：已确认的缺陷或安全问题，会导致功能出错或策略被绕过，建议尽快修复。
- **P1**：明显影响体验、准确性或可维护性。
- **P2**：增强项与长期改进。

---

## 一、总览

| 维度 | 评价 | 主要问题 |
|---|---|---|
| 功能正确性 | 中 | 系统级安装后文件名错误；临时激活状态重启后不准；未安装中文字体预览可能回退成默认字体 |
| 安全与策略 | 中偏弱 | 普通用户可通过 HKCU 绕过组策略；默认角色为 Admin；审计日志可被篡改；隔离解析进程实际没有用上 |
| 准确性 | 中 | GB2312 覆盖率是估算值；部分分类和厂商规则误判；PDF 压缩对象流里的字体检测不到 |
| 性能与扩展性 | 中 | 列表最多显示 500 条；相似字体每次加载 3000 条；大字体整文件读入内存 |
| 代码质量 | 中 | `MainViewModel` 约 1000 行，`ShellPage.xaml` 约 1100 行；多处 fire-and-forget 异步调用存在竞态 |
| 测试 | 弱 | 只有 14 项测试；安装、注册表、Broker、目录监听、界面均无测试 |
| 打包与发布 | 中 | 未签名；卸载不清理 PATH；独立运行时包里带了无用的 WPF 资源；无自动更新、无 ARM64 包 |
| 项目工程 | 弱 | 无 LICENSE、无 CI、无 CHANGELOG；命名空间与产品名不一致 |

---

## 二、P0：已确认的缺陷与安全问题

### P0-1 系统级安装后，字体文件名变成临时文件名
- **位置**：[ZhiTi.Broker/Program.cs](../src/ZhiTi.Broker/Program.cs) `InstallSystemFontAsync`
- **现象**：Broker 为防 TOCTOU，先把字体复制成 `zhiti_broker_<GUID>.ttf`，再把这个临时路径传给 `WindowsFontRegistry.InstallToHiveAsync`。后者用 `Path.GetFileName(sourcePath)` 决定目标文件名，所以 `C:\Windows\Fonts` 里出现的是 `zhiti_broker_xxxx.ttf`，而不是原文件名。
- **影响**：系统字体目录里留下难以识别的文件；同一字体重复安装时冲突检测失效（每次文件名都不同），会产生重复文件。
- **建议**：给 `InstallToHiveAsync` 增加 `targetFileName` 参数，Broker 传入原始文件名（并做文件名清洗，去掉路径分隔符和非法字符）。

### P0-2 临时激活状态在重启/注销后仍显示“已临时激活”
- **位置**：[SqliteFontRepository.cs](../src/ZhiTi.Data/SqliteFontRepository.cs) `SyncInstalledStatesAsync`、[MainViewModel.cs](../src/ZhiTi.App/ViewModels/MainViewModel.cs) `InitializeAsync`
- **现象**：会话激活状态 `SessionActivated` 被写进数据库，但 Windows 注销后激活就失效了。启动时 `SyncInstalledStatesAsync` 只重置“已安装”状态，**刻意保留**了 `SessionActivated`；激活计数又只存在内存里。结果是重启后界面显示“已激活”，实际并没有激活，点“停用”还会报“未处于会话激活状态”。
- **建议**：启动时先把所有 `activation_state = 1` 重置为 0，再执行持久激活恢复（`RestorePersistentActivationsAsync`），由它重新写入真实状态。

### P0-3 普通用户可以通过 HKCU 绕过组策略
- **位置**：[RegistryPolicyProvider.cs](../src/ZhiTi.Platform/RegistryPolicyProvider.cs)
- **现象**：读取策略时 HKLM 没有值就回退读 HKCU，而 `HKCU\SOFTWARE\Policies\...` 普通用户可以自己写。管理员如果只配置了部分策略项，用户就能自己写 `AllowFsTypeEditing=1`、`DefaultRole=3` 来解锁 fsType 编辑。
- **建议**：
  1. 安全相关的项（`AllowFsTypeEditing`、`AllowSystemInstall`、`BlockedVendors`、`DefaultRole`）只读 HKLM；
  2. HKCU 只用于界面偏好这类非安全设置；
  3. 在“企业策略与设置”页面标出每一项的来源（HKLM、HKCU 还是默认值）。

### P0-4 默认角色是 Admin，RBAC 形同虚设
- **位置**：`EnterprisePolicy.DefaultRole = EnterpriseRole.Admin`
- **现象**：没有部署组策略的机器上，所有用户都是 Admin。编辑字体元数据、拆包等需要 Librarian 角色的检查实际上永远通过。
- **建议**：分两种模式——单机/个人版保持当前行为但在界面上说明；企业版默认 `Designer`，由 HKLM 策略显式提升权限。最好用 Windows 安全组（例如 `ZhiTi-Admins`）来映射角色，而不是一个注册表数字。

### P0-5 “不受信任字体阻止”检测大概率永远返回 false
- **位置**：`RegistryPolicyProvider.IsUntrustedFontBlockingEnabled`
- **现象**：`MitigationOptions` 在系统中通常以 `REG_BINARY`（字节数组）存储，代码只判断了 `is long`，类型不匹配时直接返回 false。另外，掩码位与微软文档中的取值（`1000000000000` 表示阻止、`2000000000000` 表示审核）需要重新核对。
- **影响**：开启了该策略的企业终端上，临时激活会静默失败，软件也不会给出提示。
- **建议**：同时兼容 `byte[]`（按小端转成 `ulong`）和 `long`，按官方文档核对位定义，并补一个单元测试。

### P0-6 隔离解析进程（Scanner）实际没有使用
- **位置**：[FontScanService.cs](../src/ZhiTi.Application/Services/FontScanService.cs)、[ZhiTi.Scanner](../src/ZhiTi.Scanner/Program.cs)
- **现象**：README 和技术文档写的是“不受信任字体在隔离进程中解析”，但扫描、详情面板、文档分析全部在主进程里直接调用 `OpenTypeParser`。`ZhiTi.Scanner.exe` 虽然打包进去了，但没有任何地方调用它。
- **影响**：文档描述与实现不一致。托管代码解析本身风险较低，但安全声明不准确。
- **建议**：二选一：
  1. 真正接入 Scanner（对来自 Vault、拖拽、自定义目录等非系统来源的文件走子进程，并设置超时与内存上限）；
  2. 删除 Scanner 项目，并修正文档中的相关描述。

### P0-7 审计日志可被普通用户篡改
- **位置**：`audit_logs` 表存放在 `%LOCALAPPDATA%\ZhiTiFontManager\zhiti.db`
- **现象**：数据库对当前用户完全可写，用户可以直接删改审计记录。文档里“不可抵赖”的说法不成立。
- **建议**：短期——修正文档措辞；同时把审计事件写入 Windows 事件日志（自定义 `Application` 源），这样用户无法删改。中期——审计记录做哈希链（每条记录包含上一条的哈希），篡改可被发现。

---

## 三、P1：功能与准确性

### P1-1 未安装中文字体的预览可能回退成默认字体
- **位置**：`FontFaceViewModel.FontFamilySpec` 返回 `文件路径#FamilyName`
- **原因**：`FamilyName` 是按 `zh-CN` 优先取的本地化名称（例如“方正兰亭黑”）。DirectWrite 用 `#` 后面的名字在文件里查找家族，对某些字体只认英文名或 typographic family。名字匹配不上时会悄悄回退到默认字体，看起来像是“预览不准”。
- **建议**：解析时额外保存 `en-US` 的 Family / TypographicFamily，专门用于 `FontFamilySpec`，界面显示仍用中文名。

### P1-2 GB2312 覆盖率是估算值，不是真实统计
- **位置**：[CmapParser.cs](../src/ZhiTi.OpenType/Tables/CmapParser.cs) `CommonSimplifiedSample`
- **现象**：只用了约 400 个常用字做抽样，再结合 CJK 总数推算。字体刚好缺少不在样本里的字时，仍会显示 100%。
- **建议**：内置完整的 GB2312 6763 字、《通用规范汉字表》8105 字、GBK、Big5 码表（压缩成位图资源，约几十 KB），给出真实的覆盖率和缺字清单。界面上将“估算”字样改为准确统计后再去掉。

### P1-3 分类与厂商识别存在误判
- **位置**：[FontClassifierAndCompliance.cs](../src/ZhiTi.OpenType/FontClassifierAndCompliance.cs)
- **问题举例**：
  - 用 `Contains` 做子串匹配：`"hei"` 会命中 Heidelberg、Theia；`"inter"` 会命中 International；`"mono"` 会命中 Monotype；`"code"` 会命中 Decoder。
  - 厂商 ID `"MT"` 很短，容易误伤。
  - 规则按顺序匹配，Windows 自带字体如果版权字段里含 Founder，就会先命中“方正”规则被标成高风险。实测本机系统字体中出现了较多高风险标记，需要核对误报率。
- **建议**：关键词改为按词边界匹配；厂商规则优先使用 `achVendID` 精确匹配；为 Windows 自带字体单独维护白名单和说明（例如“微软雅黑：Windows 系统使用授权，商业出版需另行确认”），而不是笼统标成高风险。整理一份真实字体样本集作为回归测试。

### P1-4 授权匹配规则过宽
- **位置**：`RecomputeComplianceAsync` 使用 `LIKE %pattern%` 同时匹配厂商名、厂商 ID、家族名、全名
- **现象**：登记一个匹配词为 `FZ` 的授权，可能把家族名中恰好含 “fz” 的无关字体也标成“已授权”。
- **建议**：匹配方式分为“厂商 ID 精确匹配”“家族名前缀匹配”“正则匹配”三种，登记时让用户选择，并预览命中数量后再确认。

### P1-5 PDF 文档缺字检测有盲区
- **位置**：[DocumentFontAnalyzer.cs](../src/ZhiTi.Application/Services/DocumentFontAnalyzer.cs)
- **现象**：把整个 PDF 当作 Latin-1 文本用正则搜索 `/BaseFont`。PDF 1.5 及以上版本常把字体字典放在压缩的对象流（`/ObjStm`，Flate 压缩）里，这种情况下检测不到任何字体。另外，大 PDF 会被整个读入内存。
- **建议**：对 `stream ... endstream` 中 `/Type /ObjStm` 的内容先做 Flate 解压再搜索；或者引入轻量 PDF 解析库（需评估许可证，PdfPig 为 Apache 2.0）。同时设置文件大小上限。

### P1-6 WOFF2 只能识别、不能解析
- WOFF2 文件显示的名字只是文件名，没有元数据，也无法预览、转换。
- **建议**：实现 WOFF2 解码（Brotli 解压可用 .NET 内置的 `BrotliDecoder`，难点在 `glyf`/`loca` 变换的逆向还原），或者通过 P/Invoke 调用 Google 的 `woff2` 原生库。

### P1-7 预览能力还不完整
- 可变字体只显示轴范围，**没有轴滑块**，无法实时调节字重、宽度等。
- OpenType 特性只有固定的 4 个开关，而字体实际支持的特性已经解析出来了（`OpenTypeFeatures` 字段），应该动态生成开关。
- 未安装字体走 XAML 预览模式，**基线标尺、竖排、特性开关都不生效**，界面上只有一行小字提示，用户容易困惑。可改用 Win2D 的 `CanvasFontSet` 从文件加载字体，实现统一渲染。
- 字形表每个区块最多显示 600 个字形，CJK 区块（约 2 万字）被截断，且没有提示。需要改为虚拟化分页加载。

### P1-8 TTC 中个别字面编辑、注册表名称的细节
- `RegistryValueName` 对 TTC 只用了第一个字面的全名，Windows 惯例是 `A & B & C (TrueType)`。
- 编辑 TTC 中的某个字面会输出单字面 TTF/OTF，这一点界面上没有说明。

---

## 四、P1：性能与并发

### P1-9 列表加载上限与分页
- 主列表固定 `Take = 500`，超过的部分**看不到也没有提示**（状态栏显示了命中总数，但列表不能继续加载）。
- 导出清单和合规报告固定 `Take = 5000`，字体库更大时数据会被截断，**报表不完整**。
- **建议**：列表实现增量加载（`ISupportIncrementalLoading`）；导出改为流式分页读取全部数据。

### P1-10 相似字体计算开销偏大
- 每次切换选中字体，都会从数据库读 3000 条完整记录，再在内存中全部打分。快速切换字体时会频繁触发。
- **建议**：只在“相似”页签可见时才计算；把候选特征（分类、字重、PANOSE 等）缓存在内存里；先按分类和脚本预筛选，再做精细打分。

### P1-11 大字体整文件读入内存
- `OpenTypeParser.ParseFile` 使用 `File.ReadAllBytes`。扫描时并行度最高 8，同时处理多个 20–80 MB 的 CJK 字体时，内存峰值可能达到数百 MB。选中字体时又会整个文件重新解析一次。
- **建议**：改用 `MemoryMappedFile` 只读映射；扫描时把 cmap 区间等数据存入数据库，详情页直接读库，不再重复解析。

### P1-12 异步竞态
- 多处 `partial void On...Changed(...) => _ = QueryFontsAsync();` 是 fire-and-forget 调用。连续切换筛选条件时，多个查询并发执行，都会 `Fonts.Clear()` 再添加，可能出现结果错乱或重复项。
- `FontWatcherService` 的 `Timer` 每秒触发一次异步回调，上一轮未结束时下一轮就会开始，可能并发执行 `FlushPendingAsync`。
- **建议**：所有查询统一走一个带 `CancellationToken` 的入口，新查询发起时取消旧查询，只有最后一次的结果写回列表；Watcher 的刷新加 `SemaphoreSlim` 互斥。

### P1-13 扫描后取回字体的方式不可靠
- `ScanSingleFileAsync` 写库后，通过“按家族名搜索 + 比对路径”取回刚写入的记录，家族名特殊时可能取不到。
- **建议**：`UpsertFileWithFacesAsync` 直接返回写入后的 face ID。

---

## 五、P1：代码质量与可维护性

| 问题 | 位置 | 建议 |
|---|---|---|
| ViewModel 过于庞大（约 1000 行，混合 10 余项职责） | `MainViewModel.cs` | 拆分为 `LibraryViewModel`、`InspectorViewModel`、`DocCheckViewModel`、`ComplianceViewModel`、`SettingsViewModel` 等 |
| 单个 XAML 文件约 1100 行 | `ShellPage.xaml` | 每个功能区改为独立的 `Page` 或 `UserControl`，用 `Frame` 导航 |
| 界面文字全部硬编码为中文 | XAML 与 ViewModel | 迁移到 `Strings/zh-CN/Resources.resw` 和 `en-US`，为国际化做准备 |
| 主题配色写死在 C# 里 | `FontFaceViewModel` 的静态画刷 | 徽章颜色在深色模式下对比度不足，应改为 ThemeResource |
| 分析器警告大量被屏蔽，未开启“警告视为错误” | `Directory.Build.props` 中的 `NoWarn` 列表 | 逐步恢复规则，开启 `TreatWarningsAsErrors` |
| 命名空间（`ZhiTi.*`）、策略注册表键（`Policies\ZhiTi\FontManager`）、数据目录（`ZhiTiFontManager`）与产品名不一致 | 全局 | 大版本时统一更名，并写好数据目录与注册表的迁移逻辑 |
| 版本号写在多处 | `Directory.Build.props`、`.iss`、`Package-Release.ps1` | 统一由一处传入（例如打包脚本读取 props） |
| 崩溃日志无大小限制 | `App.LogCrash` | 接入 `Microsoft.Extensions.Logging` 文件滚动日志，按大小或日期轮转 |
| 无障碍属性缺失 | 纯图标按钮（收藏、定位、主题切换） | 补充 `AutomationProperties.Name`，用讲述人做一次完整测试 |

---

## 六、测试覆盖

当前只有 14 项测试，覆盖了解析、编辑、WOFF、相似度、数据库、文档检测和策略拦截，以下方面**完全没有测试**：

1. 用户级与系统级安装、卸载、冲突处理、回滚（可用临时注册表分支加临时目录来测）；
2. Broker 的命名管道通信与权限校验；
3. 目录监听的防抖与删除同步；
4. 会话激活计数、持久激活恢复（P0-2 这类问题本可以被测试发现）；
5. 界面自动化（WinAppDriver / Appium）；
6. 解析器模糊测试（SharpFuzz）；
7. 性能基准（BenchmarkDotNet，构造 1 万款字体的合成库）；
8. 使用真实字体样本集验证分类与合规规则的准确率。

建议把测试数量提升到能覆盖每个 P0 问题的回归用例，并在 CI 中强制执行。

---

## 七、打包、发布与工程化

| 问题 | 影响 | 建议 |
|---|---|---|
| 安装程序和所有 EXE 都没有代码签名 | 用户下载时会被 SmartScreen 拦截，企业环境可能被安全软件阻止 | 使用 Authenticode 证书或 Azure Trusted Signing 签名 |
| 卸载时不会从 PATH 中移除安装目录 | 卸载后 PATH 中残留无效路径 | 在 `.iss` 的 `[Code]` 中加入 `CurUninstallStepChanged` 清理逻辑 |
| 独立运行时包中混入 WPF / WinForms 的资源文件（约 400 个文件） | 安装包体积偏大（81 MB） | 发布时开启裁剪（`PublishTrimmed`），排除不需要的语言资源（`SatelliteResourceLanguages=zh-Hans;en`） |
| 没有 ARM64 安装包 | ARM 版 Windows 设备只能走模拟运行 | 打包脚本增加 `win-arm64` 构建 |
| 没有自动更新 | 用户需要手动下载新版本 | 接入 GitHub Releases 版本检查（只检查不强制更新，保持离线可用） |
| 打包依赖本地离线 NuGet 源路径 | 其他人在其他机器上不容易复现构建 | 把源参数设为可选，默认使用 nuget.org，并在 README 中说明 |
| 仓库没有 LICENSE 文件 | 法律上他人无权使用代码 | 选择许可证（MIT、Apache-2.0 或保留所有权利）并添加 LICENSE |
| 没有 CI | 提交后无法自动验证构建和测试 | 添加 GitHub Actions：构建、测试、打包、上传构建产物 |
| 没有 CHANGELOG 和 Releases | 用户无法下载安装包或了解版本变化 | 新建 `CHANGELOG.md`，并在 GitHub Releases 发布 v1.0.0 附带安装包 |

---

## 八、建议的修复路线

```mermaid
flowchart LR
    A["v1.0.1 热修复<br/>P0-1 至 P0-5<br/>LICENSE / 卸载清理 PATH"] --> B["v1.1 准确性<br/>P0-6 / P0-7<br/>P1-1 至 P1-5<br/>补全回归测试 + CI"]
    B --> C["v1.2 性能与体验<br/>增量加载 / 并发治理<br/>可变轴滑块 / 动态特性开关<br/>统一 Win2D 渲染"]
    C --> D["v2.0 工程重构<br/>拆分 ViewModel 与页面<br/>多语言资源 / 统一命名<br/>代码签名 / ARM64 / 自动更新检查"]
```

| 版本 | 内容 | 预估工作量 |
|---|---|---|
| v1.0.1 | 修复系统安装文件名、临时激活状态、HKCU 策略绕过、默认角色、字体阻止检测；添加 LICENSE；卸载时清理 PATH | 2–3 天 |
| v1.1 | 接入或删除 Scanner；审计日志写入 Windows 事件日志；预览使用英文家族名；完整汉字码表；修正分类与授权匹配规则；PDF 对象流解析；补充测试并接入 CI | 1.5–2 周 |
| v1.2 | 列表增量加载与流式导出；查询取消与并发互斥；内存映射解析；可变轴滑块；动态 OpenType 特性；WOFF2 解码 | 2–3 周 |
| v2.0 | 架构拆分、多语言、统一命名与数据迁移、代码签名、ARM64、更新检查 | 3–4 周 |

> 工作量按 1 名熟悉该代码库的开发者估算，仅供排期参考。
