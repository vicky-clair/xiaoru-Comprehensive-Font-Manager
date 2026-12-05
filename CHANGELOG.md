# 更新日志 (Changelog)

本文件遵循 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/) 规范记录 **Xiaoru Comprehensive Font Manager** 的所有重要变更。

## [1.1.0] - 2026-12-04

### 安全与稳定性修复 (P0)
- **修复系统级提权安装目标文件名缺陷**：`ZhiTi.Broker` 在执行 TOCTOU 临时副本拷贝后，现通过 `WindowsFontRegistry.SanitizeFileName` 显式保留净化后的原始字体文件名（不再写入 `zhiti_broker_<guid>.ttf`）。
- **修复重启后会话激活状态漂移**：启动初始化时先调用 `ResetSessionActivationsAsync` 清理上次进程遗留的 `SessionActivated` 脏状态，再精确重放用户标记的持久激活列表。
- **消除 HKCU 策略越权绕过**：`RegistryPolicyProvider` 严格限定仅从受管理员 ACL 保护的 `HKLM\SOFTWARE\Policies\ZhiTi\FontManager` 读取企业策略，普通用户无法通过 `HKCU` 覆盖；并在部署了企业策略但未显式指定 `DefaultRole` 时默认降级为 `Designer`（最小权限原则）。
- **修复 Untrusted Font Blocking 注册表类型兼容**：支持解析 `REG_BINARY`（8 字节 `byte[]`）、`QWORD` 与 `DWORD` 位标志。
- **接入隔离沙箱解析进程**：新增 `IsolatedScannerClient`，扫描外部不可信自定义目录时优先通过 `ZhiTi.Scanner.exe` stdio JSON-RPC 隔离解析，10 秒超时自动复位并平滑回退。
- **审计日志防篡改哈希链**：`audit_logs` 新增 `prev_hash` / `entry_hash` SHA-256 哈希链，支持一键校验与在审计日志页顶部实时展示校验状态。
- **二轮深度安全加固（A-1..A-4 / A-6 / A-8）**：
  - `WindowsFontRegistry.IsPathInsideDirectory` 严格校验目录分隔符边界，同时加固 `ZhiTi.Broker` 卸载边界（拒绝 `Fonts2` 前缀伪造、根目录本身与 `..` 穿越）与 `ComplianceAnalyzer` 系统字体目录判断；
  - `SfntReader.UnwrapWoff1ToSfnt` 先汇总校验全部表头与 256 MB 累计解压上限，改为 64 KB 流式限额解压防恶意 `origLen` 预分配与 WOFF1 压缩炸弹 OOM；
  - `policy/ZhiTiFontManager.admx` 与 `adml` 统一 `class="Machine"` 并补齐全部 7 项策略（`AllowUserInstall`/`DefaultRole`/`AllowedSources` 等），且在 `FontScanService` 中正式强制执行 `AllowedSources` 目录白名单拦截并记录审计事件；
  - 隔离解析子进程扫描扩展至所有非系统来源（Folder / Vault / User），且子进程崩溃或超时时直接隔离标记为 `Corrupted` 而不再回退主进程解析；
  - `Directory.Build.props` 恢复启用 `CA5394` 安全分析器；修复 `FontSimilarityEngine` 未入库对象（`Id == 0`）过滤边界；自动化回归测试扩充至 23/23 全部通过。

### 界面体验与核心功能优化 (P1)
- **彻底重构浅色 / 深色双主题对比度**：修复切换浅色模式时白底上文字不可见问题——将 `RequestedTheme` 作用于根 `ShellPage` 并监听 `ActualThemeChanged` 联动窗口标题栏与预览画布；为所有卡片、列表项、徽章与元数据行配置高对比度 `AppTextPrimaryBrush` / `AppTextSecondaryBrush` 与动态双色 WCAG 徽章画刷。
- **激活 / 安装 5 态自由筛选**：新增 `ActivationFilterMode`，在顶部筛选栏与左侧导航栏均支持一键区分「全部状态 / 已可用（安装+激活）/ 已安装（系统+用户）/ 已临时激活 / 未激活（未安装）」，可与分类、搜索、收藏和托管库自由组合。
- **卡片多选与全功能跨模块批量联动**：每张字体卡片支持勾选多选（自动浮现多选快捷条）；批量操作全面打通**批量入库托管库 Vault（自动去重与幂等防重）**、从本地多选字体文件导入 Vault、批量临时激活/停用、批量开启/关闭持久激活、批量用户级安装/卸载、批量收藏/取消收藏、批量加入指定自定义字体集（动态子菜单）、批量贴指定 `#标签`（动态子菜单）、批量加入并排比较、批量转 WOFF 1.0 及批量导出 HTML 样张与 CSV 清单。
- **中文字体未安装预览增强**：解析并持久化 `english_family`，未安装本地中文字体直接预览优先按英文家族名匹配 DirectWrite。
- **万级字体库分页与全量导出**：字体列表支持 300/页增量「加载更多」，同时取消 CSV/合规报告导出和文档缺字检测的 5,000 条硬上限。
- **可变字体预览字重调节**：预览栏新增 100–900 字重滑块，实时联动 Win2D / DirectWrite 渲染。
- **PDF 1.5+ Flate 压缩对象流缺字扫描**：`DocumentFontAnalyzer` 支持对 PDF 内 `stream..endstream` 的 ZLib 压缩流（`/ObjStm`）进行安全限额解压并提取 `/BaseFont`。
- **分类器词边界与 TTC 注册表名优化**：避免 `Heidelberg` / `International` / `Monotype` / `Decoder` 等名称被子串误分类；TTC/OTC 集合自动生成标准 `Face1 & Face2 (TrueType)` 联合注册名；Windows 预装商业字库区分标注为需确认商业出版授权。
- **命令行工具增强（12 命令）**：`zhiti list` 新增 `--installed`（系统+用户）、`--activated`、`--inactive`；`zhiti report` 支持全量分页导出；新增 `zhiti audit-verify` 校验审计日志 SHA-256 哈希链。
- **并发健壮性**：为 `QueryFontsAsync` 引入取消令牌防旧结果回写，为 `FontWatcherService.FlushPendingAsync` 增加非阻塞互斥锁防止重入，为 `ScanSingleFileAsync` 直接按返回的 `faceId` 精确回查。

### 工程化与打包
- 裁剪非中英 WinUI 3 卫星语言资源包（`SatelliteResourceLanguages`），显著减小安装包体积。
- Inno Setup 卸载钩子 `CurUninstallStepChanged` 自动清理安装时写入的用户级 `PATH`。
- 新增 MIT `LICENSE`、`CHANGELOG.md` 与 GitHub Actions Windows 自动构建测试流水线（`.github/workflows/ci.yml`）。

## [1.0.0] - 2026-12-04

### 初始发布
- 完整的纯本地离线企业级综合字体管理与合规平台（WinUI 3 + Win2D + .NET 10 + SQLite FTS5）。
- 支持多格式 OpenType/TrueType/TTC/OTC/WOFF/WOFF2 解析、实时预览、可视化键盘、字形表、QuickMatch 相似字体平替、本地文档缺字检测、会话/持久激活、元数据无损编辑与 WOFF 互转、企业合规中心与双模式（Self-Contained / Framework-Dependent）Windows 安装包。
