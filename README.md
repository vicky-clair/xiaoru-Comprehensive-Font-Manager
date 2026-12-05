# Xiaoru Comprehensive Font Manager

<p align="center">
  <img src="src/ZhiTi.App/Assets/AppIcon_256.png" width="108" height="108" alt="Xiaoru Comprehensive Font Manager Icon" />
</p>

> 一款基于 **C# 14 / .NET 10 (LTS) / WinUI 3 / Windows App SDK 1.8 / Win2D** 开发的**纯本地离线、企业级 Windows 综合字体管理、预览、修改、转换、安装与合规平台**（v1.1.0）。

综合借鉴 **Printer's Apprentice**、**Extensis Suitcase Fusion 3** 与 **Summitsoft 2000 Fonts Multi 2** 三款经典字体工具的核心理念，并面向中文排版与现代企业安全治理做了深度增强——**零云端依赖、零订阅锁定、全部数据与字体资产完全保存在本地**。

---

## 核心特性总览

| 维度 | 经典工具借鉴 | Xiaoru Comprehensive Font Manager 实现 |
|---|---|---|
| **浏览与预览** | Printer's Apprentice | 双引擎预览（Win2D 硬件加速 + 未安装字体英文名精确匹配 DirectWrite 直览）、高对比度浅/深双主题、段落/瀑布图、竖排 CJK、基线/上下行标尺、行距与字重滑块（100–900）、OpenType 特性（`liga`/`smcp`/`onum`/`ss01`）、192 DPI 高清 PNG 快照 |
| **状态区分与分页** | 高效选字工作流 | 左侧导航与顶部筛选栏均支持 **5 态激活/安装筛选**（全部 / 已可用 / 已安装 / 已临时激活 / 未激活未安装），可与搜索、分类、收藏、Vault 自由叠加；支持 300/页「加载更多」轻松应对万级字体库 |
| **键盘与字形** | Printer's Apprentice | 可视化 QWERTY 键盘布局（常规 / Shift 两层，点击即追加预览文本）、18 个 Unicode 区块字形映射表（含 `U+XXXX` / UTF-8 编码与一键复制） |
| **托管库与激活** | Extensis Suitcase Fusion 3 | SHA-256 去重托管字体库（Vault，独立存放不污染系统）、**会话级临时激活**与**启动自动恢复的持久激活**、静态集合 / 5 套内置智能集合 / 彩色 `#标签` / 星级评分、实时目录变更监听（`FileSystemWatcher`） |
| **多选与全功能批量** | Suitcase + Summitsoft 融合 | 每张字体卡片支持勾选多选（全选 / 反选 / 清空 + 自动浮现快捷条）；支持**批量入库 Vault**、**从磁盘多选文件导入 Vault**、批量激活/停用/持久激活、批量安装/卸载、批量收藏/加入字体集/贴标签、批量加入对比、批量转 WOFF 1.0、批量导出样张与 CSV |
| **相似字体与平替** | Extensis Suitcase Fusion 3 | **离线 QuickMatch 相似字体引擎**（PANOSE 10 维加权 + 分类/字重/脚本/垂直比例），支持勾选 **“仅推荐免费/已授权商用替代字体”** 一键寻找高风险商用字体的安全平替 |
| **文档缺字检测** | 排版工作流增强 | 纯本地解析 `.docx` / `.pptx` / `.xlsx` / `.pdf`（支持 PDF 1.5+ Flate `/ObjStm` 压缩对象流）/ `.svg` / `.html` / `.css` 引用的全部字体（支持直接拖放文件进窗口），一键会话激活库中缺失字体 |
| **字体编辑与转换** | 专业字体工程工具 | 修改 `name` 表（含中英文多语言名称）与受策略保护的 `OS/2 fsType` 嵌入权限位（自动重算全部表校验和与 `head.checkSumAdjustment` 并往返自校验）、**TTF/OTF ⇄ WOFF 1.0 无损转换**、**TTC/OTC 集合拆包** |
| **企业安全与合规** | 企业 IT 与法务治理 | 商业厂商识别（方正、汉仪、华康、造字工房、Monotype 等）与开源协议识别（SIL OFL/Apache）、企业授权登记与全库风险重算、可打印 HTML/PDF 样张与全量分页 CSV 报表、仅限 HKLM 的 ADMX/ADML 组策略、隔离解析子进程、UAC 独立提权助手、**SHA-256 防篡改审计哈希链**、12 命令企业 CLI |

---

## 安装与启动

### 方式一：使用 Windows 安装程序（推荐）
下载或构建生成 `dist\Xiaoru-Comprehensive-Font-Manager-Setup-1.1.0-x64.exe` 后直接双击安装：
- **免管理员默认安装**：默认安装到当前用户目录（`%LOCALAPPDATA%\Programs\XiaoruComprehensiveFontManager`），也可按需选择为所有用户安装。
- **可选内置 .NET 10 独立运行时**：
  - 安装向导会自动检测本机是否已安装 `.NET 10` 桌面运行时。
  - **完整安装（默认）**：勾选 **“内置 .NET 10 独立运行时”**（`SelfContained=true`），无需预先安装任何 .NET 环境，开箱即用。
  - **精简安装**：若目标电脑已安装 `.NET 10 Desktop Runtime (x64)`，取消勾选内置运行时可显著减小磁盘占用。
- **可选集成项**：创建桌面快捷方式、将命令行工具 `zhiti.exe` 自动加入当前用户 `PATH` 环境变量。
- **干净卸载**：可通过 Windows「设置 → 应用 → 已安装的应用」完整卸载，卸载程序会自动清理安装时写入的用户级 `PATH` 条目。

### 方式二：绿色便携版（免安装）
解压 `dist\Xiaoru-Comprehensive-Font-Manager-1.1.0-win-x64-Portable.zip`（内置 .NET 10 + Windows App SDK 1.8 全自包含运行时），直接双击 `ZhiTi.App.exe` 即可在任意 Windows 10 1809+ / Windows 11 (x64) 电脑上运行。

### 方式三：从源码构建与运行
**环境要求**：Windows 10 (1809 / 17763) 及以上或 Windows 11、[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（10.0.100+）、Windows 10/11 SDK (`10.0.26100.0`)。

```powershell
# 1. 克隆仓库
git clone https://github.com/vicky-clair/xiaoru-Comprehensive-Font-Manager.git
cd xiaoru-Comprehensive-Font-Manager

# 2. 构建整个解决方案（12 个项目，0 警告 0 错误）
dotnet build ZhiTi.slnx -c Release

# 3. 运行全部自动化测试（23 项单元与安全集成测试）
dotnet test ZhiTi.slnx -c Release --no-build

# 4. 启动 WinUI 3 桌面应用
dotnet run --project src/ZhiTi.App/ZhiTi.App.csproj

# 5. 一键打包双模式安装程序（需安装 Inno Setup 6）与便携 ZIP（含双模式 10 秒实机冒烟测试）
pwsh -ExecutionPolicy Bypass -File build/Package-Release.ps1
```

---

## 详细使用指南

### 1. 字体浏览、状态区分与多维筛选
- **首次启动**：软件会自动扫描 Windows 系统字体（`C:\Windows\Fonts`）、当前用户字体与托管库 Vault，建立本地 SQLite + FTS5 `trigram` 全文索引；若之前存在会话临时激活记录，启动时会自动校准清零并精确恢复用户开启了「持久激活」的字体。
- **一键区分已安装 / 已激活 / 未激活字体**：
  - 左侧导航栏可直接点击 **全部字体 / 已安装字体 / 已临时激活 / 未激活 / 未安装**；
  - 顶部筛选栏第一个 **状态下拉框** 支持在任意分类、收藏、托管库或搜索结果中叠加筛选：**全部状态 / 已可用 (安装+激活) / 已安装 (系统/用户) / 已临时激活 / 未激活 / 未安装**。
- **全文检索与分类**：顶部搜索框支持中英文子串模糊检索（3 字及以上走 FTS5 `trigram`，少于 3 字自动回退 `LIKE`），覆盖中英文家族名、PostScript 名、厂商、设计师与版权声明；支持按中英文分类、文件格式、文字脚本、仅可变、仅等宽、排序方式、字体集和 `#标签` 组合过滤，结果超过 300 条时可在列表底部点击「加载更多字体」。
- **实时预览与黑白双主题**：拖动字号滑块（14–72 pt）或在样例框输入任意文本，全列表实时同步预览；点击标题栏右侧 **浅色 / 深色** 按钮可一键切换高对比度双主题（自动同步窗口标题栏、所有语义徽章与预览纸张）。

### 2. 四种字体使用状态（避免污染系统）
| 操作 | 生效范围 | 持久性 | 所需权限 |
|---|---|---|---|
| **直接预览** | 仅本软件内 | 实时读取（优先按英文家族名匹配 DirectWrite） | 无 |
| **临时激活** | 本机所有应用 | 当前 Windows 会话（注销/重启后自动释放，不写入系统目录） | 标准用户 |
| **持久激活** | 本机所有应用 | 保留在 Vault/原目录，下次启动本软件时自动重新会话激活 | 标准用户 |
| **安装（当前用户 / 所有用户）** | 当前用户或所有用户 | 永久写入用户或系统 Fonts 目录与注册表 | 当前用户免提权；所有用户经 UAC 提权助手完成 |

### 3. 托管字体库（Vault）工作原理
- **独立存放路径**：`%LOCALAPPDATA%\ZhiTiFontManager\Vault`（即 `C:\Users\<用户名>\AppData\Local\ZhiTiFontManager\Vault`）。
- **SHA-256 分桶去重**：导入时按文件 SHA-256 前 4 位分两级目录存放（如 `Vault\ab\cd\MyFont_abcd1234.ttf`）；只复制不移动/不删除原文件，重复文件自动跳过。
- **三种入库方式**：
  1. 直接将本地 `.ttf`/`.otf`/`.ttc`/`.otc`/`.woff`/`.woff2` 文件拖入软件窗口；
  2. 选中单款字体点击右侧检查器 **入库 Vault**；
  3. 勾选多款字体后点击 **批量入 Vault**，或通过 **批量操作 ▾ → 从本地多选字体文件导入 Vault...** 一次导入多个磁盘文件。

### 4. 多选勾选与全功能批量联动
- **如何精准多选**：勾选每张字体卡片左侧的复选框即可加入批量选集（顶部会自动浮现蓝底快捷条，支持 **批量入 Vault / 批量激活 / 加入对比 / 全选 / 清空**）。
- **智能作用范围**：
  - 当勾选了 1 款及以上字体时，**批量操作 (已选 N) ▾** 仅精准作用于**已勾选的字体**；
  - 未勾选任何字体时，默认作用于**当前筛选结果列表**。
- **支持的全部批量联动能力**：
  - **托管库**：批量入库 Vault（自动去重）、从本地多选字体文件导入 Vault；
  - **激活与安装**：批量临时激活、批量停用、批量开启/关闭持久激活、批量用户级安装、批量卸载已安装字体；
  - **整理归类**：批量收藏/取消收藏、批量加入指定自定义字体集（动态子菜单）、批量贴指定 `#标签`（动态子菜单）；
  - **对比、转换与导出**：批量加入并排比较（最多 8 款并自动跳转对比页）、批量转换为 WOFF 1.0 网页字体、批量导出 HTML/PDF 样张、批量导出 CSV 清单。

### 5. 检查器 7 大工作页签
1. **预览**：段落/瀑布图切换、竖排 CJK、基线/行顶/下行辅助标尺、行距滑块、**字重滑块（100–900，支持可变字体 `wght` 实时预览）**、OpenType 特性开关（`liga`/`smcp`/`onum`/`ss01`）、白纸/暗房/米黄纸张切换、192 DPI 高清 PNG 快照导出。
2. **键盘**：可视化 QWERTY 键盘键位（常规 / Shift 两层），点击键帽直接追加字符到样例文本。
3. **字形**：浏览 18 个 Unicode 区块内实际覆盖的字形，查看 `U+XXXX` 与 UTF-8 编码并一键复制。
4. **相似（QuickMatch）**：离线推荐视觉与度量最相近的本地字体；勾选 **“仅推荐免费/已授权商用替代字体”** 一键查找高风险商用字体的合规平替并加入对比。
5. **详情**：完整 OpenType 元数据、持久激活开关、1–5 星评分、`#标签` 管理、可变轴范围与「在资源管理器中定位文件」。
6. **覆盖**：GB2312 核心汉字、ASCII、Latin-1、CJK 全集、假名、西里尔、希腊文覆盖率进度条与缺字示例。
7. **编辑**：修改中英文家族名/子族名/全名/版本号/版权及受策略控制的 `fsType`，另存为新文件并自动重算校验和与往返校验；同时支持 **TTF/OTF ⇄ WOFF 1.0 无损转换** 与 **TTC/OTC 拆包**。

### 6. 本地文档缺字检测、重复检测与企业治理
- **文档缺字检测**：将 `.docx` / `.pptx` / `.xlsx` / `.pdf`（支持 PDF 1.5+ Flate 压缩对象流）/ `.svg` / `.html` / `.css` 拖入窗口或在「文档缺字检测」页选择文件，离线识别全部引用字体，并一键激活库中匹配到的未激活字体。
- **重复与损坏检测**：自动分组显示 SHA-256 完全相同副本、PostScript 同名冲突与结构损坏文件。
- **授权与合规中心**：登记企业已采购授权编号及匹配关键词（如 `方正`、`汉仪`、`FZ`），自动全库重算风险级别并导出全量合规报表 CSV。
- **防篡改审计日志**：所有扫描、安装、卸载、激活、编辑、转换、策略拦截均写入带 **SHA-256 哈希链** 的审计日志表，打开「安全审计日志」页自动执行完整性校验并在顶部展示校验状态。

---

## 命令行工具 (`zhiti.exe`) 参考

安装时勾选“添加到 PATH”后（或在安装目录/构建输出目录中）可直接使用 12 个企业运维子命令：

```powershell
# 1. 扫描指定目录（留空则扫描所有已启用字体源）
zhiti scan D:\TeamFonts --recursive
zhiti scan

# 2. 查询已索引字体（支持关键词、已安装/已激活/未激活状态、高风险过滤及 JSON 输出）
zhiti list --search "思源"
zhiti list --installed
zhiti list --activated
zhiti list --inactive
zhiti list --high-risk --format json > high_risk.json

# 3. 校验单个字体文件的表结构、校验和、汉字覆盖率与商业风险
zhiti verify C:\Windows\Fonts\msyh.ttc

# 4. 安装字体（user 当前用户免提权，machine 触发 UAC 全机安装）
zhiti install .\BrandSans.otf --scope user
zhiti install .\BrandSans.otf --scope machine --overwrite

# 5. 会话级临时激活字体
zhiti activate .\DisplayFont.ttf

# 6. 编辑 name 表元数据并另存为新文件（自动重算校验和）
zhiti edit-name .\in.ttf --out .\out.ttf --family "CorpSans" --zh-family "企业无衬线"

# 7. 将 TTC/OTC 集合拆包为独立 TTF/OTF 文件
zhiti unpack-ttc C:\Windows\Fonts\msyh.ttc --out-dir .\unpacked

# 8. TTF/OTF/TTC 与 WOFF 1.0 双向无损转换
zhiti convert .\BrandSans.ttf --out .\BrandSans.woff
zhiti convert .\BrandSans.woff --out .\BrandSans_restored.ttf

# 9. 离线检测文档缺字（加 --activate 自动临时激活库中匹配字体）
zhiti check-doc .\proposal.docx --activate
zhiti check-doc .\poster.pdf

# 10. 离线相似字体推荐（加 --safe-only 仅推荐免费/已授权替代字体）
zhiti similar "微软雅黑" --safe-only

# 11. 导出全库企业商业字体合规报告（全量分页，无 5000 条截断）
zhiti report --out .\compliance_report.csv

# 12. 校验本地安全审计日志 SHA-256 哈希链完整性（完整性受损返回退出码 1）
zhiti audit-verify
```

---

## 企业组策略（ADMX / ADML）部署

模板位于 `policy/ZhiTiFontManager.admx` 与 `policy/zh-CN/ZhiTiFontManager.adml`，复制到域控 `PolicyDefinitions` 或本机 `C:\Windows\PolicyDefinitions\` 后即可通过组策略统一管控。  
为防止普通用户绕过，所有安全敏感策略**严格仅从管理员权限保护的 `HKLM\SOFTWARE\Policies\ZhiTi\FontManager` 读取**：

| 策略项 | 类型 | 默认值 | 说明 |
|---|---|---|---|
| `AllowUserInstall` | DWORD | `1` | 是否允许当前用户级安装 |
| `AllowSystemInstall` | DWORD | `1` | 是否允许经 Broker 提权的系统级安装 |
| `AllowFontEditing` | DWORD | `1` | 是否允许编辑字体 `name` 表元数据 |
| `AllowFsTypeEditing` | DWORD | `0` | 是否允许修改 `OS/2 fsType` 嵌入权限位（默认禁用） |
| `DefaultRole` | DWORD | 未部署策略时 `3 (Admin)`；已部署 HKLM 策略时默认降级 `1 (Designer)` | RBAC 默认角色（`0=Viewer, 1=Designer, 2=Librarian, 3=Admin`） |
| `BlockedVendors` | MULTI_SZ | 空 | 禁止安装的厂商 ID 或厂商名称列表（如 `FZ`、`HY`） |
| `AllowedSources` | MULTI_SZ | 空 | 允许扫描的自定义字体目录根路径白名单（留空不限制，越界目录将被拦截并记入审计日志） |

---

## 注意事项与常见问题（FAQ）

1. **法律与版权合规提醒**：
   - 修改字体元信息（尤其是 `OS/2 fsType` 嵌入许可位、版权字段、厂商名）可能违反商业字体的最终用户许可协议（EULA）。本工具默认禁用 `fsType` 编辑，所有修改均另存为新文件并写入防篡改审计哈希链，请仅在拥有合法授权的前提下使用编辑功能。
   - Windows 预装的部分商业厂商字体（例如方正设计的系统字库）用于商业印刷/平面广告仍可能需要字库厂商商业授权，合规引擎会标注提醒以便法务核查。
2. **临时激活与重启/注销后的状态**：
   - 「临时激活」依托 Windows GDI `AddFontResourceEx`，仅在当前 Windows 会话有效，重启或注销系统后会自动释放。软件下次启动时会自动清理残留的会话状态，并只重新激活您显式开启了「持久激活」的字体。
   - 若企业终端开启了 Windows 内核级 **不受信任字体阻止（Untrusted Font Blocking）** 策略，会话级临时激活会被系统拒绝，软件会在「企业策略与设置」页给出明确告警，此时请改用用户级或系统级安装。
3. **第三方设计软件刷新字体列表**：
   - 激活或安装字体后，软件会广播 `WM_FONTCHANGE`。绝大多数现代软件（Word、Photoshop、Illustrator、Figma 桌面版等）会自动感知；少数老旧软件若未立即显示，重新打开文档或重启该软件即可。
4. **卸载正在被占用的字体**：
   - 若目标已安装字体正被其他软件锁定无法立即删除，卸载服务会自动调用 `MoveFileEx(MOVEFILE_DELAY_UNTIL_REBOOT)`，在下次重启 Windows 时自动完成删除。
5. **本地数据与故障排查路径**：
   - SQLite 索引与审计库：`%LOCALAPPDATA%\ZhiTiFontManager\zhiti.db`
   - 托管字体库（Vault）：`%LOCALAPPDATA%\ZhiTiFontManager\Vault\`
   - 运行异常诊断日志：`%LOCALAPPDATA%\ZhiTiFontManager\crash.log`（如遇异常请优先查看该日志）
6. **源码命名空间说明**：
   - 本项目在原型期采用内部代号 `ZhiTi`，现已正式定名为 **Xiaoru Comprehensive Font Manager**；为保持工程与向下兼容稳定，C# 内部命名空间、数据库文件名与注册表策略路径保留 `ZhiTi`。

---

## 工程目录结构

```text
├── ZhiTi.slnx                          # .NET 10 解决方案（12 个项目）
├── Directory.Build.props               # C# 14、Nullable、分析器与统一版本/产品元数据
├── Directory.Packages.props            # 中央 NuGet 包版本管理（CPM）
├── global.json                         # 锁定 .NET 10 SDK
├── LICENSE                             # MIT 开源许可证
├── CHANGELOG.md                        # 版本变更日志
├── .github/workflows/ci.yml            # GitHub Actions Windows 自动构建与测试流水线
├── src/
│   ├── ZhiTi.Core/                     # 领域实体、枚举（含 ActivationFilterMode）与服务接口
│   ├── ZhiTi.OpenType/                 # 纯托管 OpenType 解析/校验/词边界分类/合规/QuickMatch/写入/WOFF 转换
│   ├── ZhiTi.Data/                     # SQLite WAL + FTS5 trigram 全文检索与 SHA-256 哈希链审计仓储
│   ├── ZhiTi.Ipc/                      # Broker / Scanner 进程间 JSON-RPC 契约
│   ├── ZhiTi.Platform/                 # LibraryImport Win32 互操作、字体注册表、HKLM 组策略、隔离解析与提权客户端
│   ├── ZhiTi.Application/              # 并行扫描、安装激活、受控编辑、Vault、文档缺字检测、样张导出、目录监听
│   ├── ZhiTi.App/                      # WinUI 3 + Win2D 桌面应用（高对比度浅/深双主题 + 多选批量联动）
│   ├── ZhiTi.Broker/                   # UAC 按需提权助手（ACL 管道 + TOCTOU 防护 + 文件名净化）
│   ├── ZhiTi.Scanner/                  # 隔离解析子进程（stdio JSON-RPC）
│   └── ZhiTi.Cli/                      # 企业命令行工具 zhiti.exe（12 个子命令）
├── tests/
│   ├── ZhiTi.OpenType.Tests/           # OpenType 引擎、WOFF 压缩炸弹、分类边界、QuickMatch 与畸形样本测试（13 项）
│   └── ZhiTi.Application.Tests/        # SQLite FTS5、5 态筛选、PDF 压缩流、路径边界与白名单策略、审计哈希链测试（10 项）
├── policy/                             # Active Directory / Intune ADMX & ADML 组策略模板
├── build/                              # 图标生成脚本、双模式打包脚本与 Inno Setup 安装脚本
└── docs/                               # 技术参考文档与审计整改记录
```

- 详细底层协议、数据库表结构与安全架构请参阅 [docs/Xiaoru-Comprehensive-Font-Manager-技术参考文档.md](docs/Xiaoru-Comprehensive-Font-Manager-技术参考文档.md)。
- 安全审计与整改追踪记录请参阅 [docs/Xiaoru-Comprehensive-Font-Manager-审计与优化建议.md](docs/Xiaoru-Comprehensive-Font-Manager-审计与优化建议.md)。
- 本项目采用 [MIT License](LICENSE) 开源许可。
