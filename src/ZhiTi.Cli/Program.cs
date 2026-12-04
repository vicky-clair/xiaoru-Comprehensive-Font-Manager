using System.CommandLine;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ZhiTi.Application;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;
using ZhiTi.OpenType;

namespace ZhiTi.Cli;

/// <summary>
/// 企业级命令行工具入口（zhiti.exe）：
/// 支持脚本化扫描、按状态/风险检索、完整性校验、静默安装、会话激活、元数据修改、TTC 拆包、WOFF 互转、文档缺字检测、相似字体推荐、全量合规报告与审计哈希链校验。
/// </summary>
internal static class Program
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    public static async Task<int> Main(string[] args)
    {
        using var host = Host.CreateDefaultBuilder()
            .ConfigureServices((_, s) => s.AddZhiTiCoreServices())
            .Build();

        var repo = host.Services.GetRequiredService<IFontRepository>();
        await repo.InitializeAsync();

        var root = new RootCommand("Xiaoru Comprehensive Font Manager — 企业级 Windows 综合字体管理命令行工具");

        // 1. scan
        var scanCmd = new Command("scan", "扫描并索引指定目录（或全部已启用字体源）");
        var scanPathArg = new Argument<string?>("path") { Description = "要扫描的文件夹路径（留空则扫描所有默认源）", DefaultValueFactory = _ => null };
        var scanRecOpt = new Option<bool>("--recursive", "-r") { DefaultValueFactory = _ => true, Description = "递归子目录" };
        scanCmd.Arguments.Add(scanPathArg);
        scanCmd.Options.Add(scanRecOpt);
        scanCmd.SetAction(async (pr, ct) =>
        {
            var scanner = host.Services.GetRequiredService<IFontScanService>();
            string? path = pr.GetValue(scanPathArg);
            bool rec = pr.GetValue(scanRecOpt);
            var prog = new Progress<ScanProgress>(p => Console.Write($"\r扫描进度: {p.ProcessedFiles}/{p.TotalDiscovered} (更新 {p.NewOrUpdatedFiles}, 损坏 {p.CorruptedFiles})   "));

            ScanProgress res;
            if (string.IsNullOrWhiteSpace(path))
            {
                res = await scanner.ScanAllEnabledSourcesAsync(prog, ct);
            }
            else
            {
                string full = Path.GetFullPath(path);
                long sid = await repo.UpsertSourceAsync(new FontSource(0, Path.GetFileName(full), full, "Folder", rec, true), ct);
                res = await scanner.ScanSourceAsync(new FontSource(sid, Path.GetFileName(full), full, "Folder", rec, true), prog, ct);
            }
            Console.WriteLine($"\n完成: 发现 {res.TotalDiscovered}, 新增/更新 {res.NewOrUpdatedFiles}, 跳过 {res.SkippedUnchangedFiles}, 损坏 {res.CorruptedFiles}");
            return 0;
        });
        root.Subcommands.Add(scanCmd);

        // 2. list：支持按关键词、已安装/已激活/未激活状态、高风险过滤及 JSON/表格输出
        var listCmd = new Command("list", "列出已索引的字体");
        var listSearchOpt = new Option<string?>("--search", "-s") { Description = "搜索关键词" };
        var listInstalledOpt = new Option<bool>("--installed") { Description = "仅显示已安装字体（系统级 + 当前用户级）" };
        var listActivatedOpt = new Option<bool>("--activated") { Description = "仅显示已临时激活字体" };
        var listInactiveOpt = new Option<bool>("--inactive") { Description = "仅显示未激活/未安装字体" };
        var listHighRiskOpt = new Option<bool>("--high-risk") { Description = "仅显示高风险未授权商业字体" };
        var listFmtOpt = new Option<string>("--format", "-f") { DefaultValueFactory = _ => "table", Description = "输出格式: table | json" };
        listCmd.Options.Add(listSearchOpt);
        listCmd.Options.Add(listInstalledOpt);
        listCmd.Options.Add(listActivatedOpt);
        listCmd.Options.Add(listInactiveOpt);
        listCmd.Options.Add(listHighRiskOpt);
        listCmd.Options.Add(listFmtOpt);
        listCmd.SetAction(async (pr, ct) =>
        {
            ActivationFilterMode? actFilter = pr.GetValue(listInstalledOpt)
                ? ActivationFilterMode.Installed
                : pr.GetValue(listActivatedOpt)
                    ? ActivationFilterMode.SessionActivated
                    : pr.GetValue(listInactiveOpt)
                        ? ActivationFilterMode.Inactive
                        : null;

            var filter = new FontQueryFilter
            {
                SearchText = pr.GetValue(listSearchOpt),
                ActivationFilter = actFilter,
                ComplianceRisk = pr.GetValue(listHighRiskOpt) ? ComplianceRisk.High : null,
                Take = 1000,
            };
            var res = await repo.QueryFacesAsync(filter, ct);
            if (string.Equals(pr.GetValue(listFmtOpt), "json", StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine(JsonSerializer.Serialize(res.Items, PrettyJson));
            }
            else
            {
                Console.WriteLine($"共 {res.TotalCount} 款字体（显示前 {res.Items.Count} 款）：");
                Console.WriteLine($"{"家族",-28} {"样式",-14} {"格式",-12} {"字形",7} {"风险",-10} {"厂商"}");
                Console.WriteLine(new string('-', 95));
                foreach (var f in res.Items)
                {
                    Console.WriteLine($"{Trunc(f.DisplayFamily, 27),-28} {Trunc(f.DisplaySubfamily, 13),-14} {f.Format,-12} {f.GlyphCount,7} {f.ComplianceRisk,-10} {Trunc(f.VendorName, 24)}");
                }
            }
            return 0;
        });
        root.Subcommands.Add(listCmd);

        // 3. verify
        var verifyCmd = new Command("verify", "校验字体文件结构、必需表、校验和与合规信息");
        var verifyArg = new Argument<string>("file") { Description = "字体文件路径" };
        verifyCmd.Arguments.Add(verifyArg);
        verifyCmd.SetAction(pr =>
        {
            string file = pr.GetValue(verifyArg)!;
            var parsed = OpenTypeParser.ParseFile(file);
            Console.WriteLine($"文件: {parsed.FilePath}");
            Console.WriteLine($"格式: {parsed.Format} | 大小: {parsed.FileSize:N0} B | SHA-256: {parsed.Sha256}");
            Console.WriteLine($"状态: {parsed.Status} {(parsed.ValidationMessage is not null ? $"({parsed.ValidationMessage})" : "")}");
            foreach (var pf in parsed.Faces)
            {
                var r = pf.Record;
                Console.WriteLine($"  [Face {r.FaceIndex}] {r.DisplayName} | PS: {r.PostScriptName} | 类别: {r.Category} | 字形: {r.GlyphCount} | GB2312: {r.Gb2312Coverage:F1}%");
                Console.WriteLine($"    厂商: {r.VendorName} ({r.VendorId}) | 风险: {r.ComplianceRisk} | fsType: {ComplianceAnalyzer.DescribeFsType(r.FsType)}");
                if (pf.VariableAxes.Count > 0)
                    Console.WriteLine($"    可变轴: {string.Join(", ", pf.VariableAxes.Select(a => $"{a.Tag}[{a.MinValue}..{a.MaxValue}]"))}");
            }
            return parsed.Status == FontFileStatus.Corrupted ? 1 : 0;
        });
        root.Subcommands.Add(verifyCmd);

        // 4. install
        var installCmd = new Command("install", "安装字体（支持当前用户或全机提权安装）");
        var instArg = new Argument<string>("file") { Description = "字体文件路径" };
        var instScopeOpt = new Option<string>("--scope") { DefaultValueFactory = _ => "user", Description = "安装范围: user | machine" };
        var instOverOpt = new Option<bool>("--overwrite") { Description = "若已存在则覆盖" };
        installCmd.Arguments.Add(instArg);
        installCmd.Options.Add(instScopeOpt);
        installCmd.Options.Add(instOverOpt);
        installCmd.SetAction(async (pr, ct) =>
        {
            var svc = host.Services.GetRequiredService<IFontInstallService>();
            var scope = string.Equals(pr.GetValue(instScopeOpt), "machine", StringComparison.OrdinalIgnoreCase)
                ? InstallScope.AllUsers
                : InstallScope.CurrentUser;
            var res = await svc.InstallAsync(pr.GetValue(instArg)!, "", scope, pr.GetValue(instOverOpt), ct);
            Console.WriteLine(res.IsSuccess ? $"安装成功: {res.InstalledPath}" : $"安装失败: {res.ErrorMessage}");
            return res.IsSuccess ? 0 : 1;
        });
        root.Subcommands.Add(installCmd);

        // 5. activate / deactivate
        var actCmd = new Command("activate", "会话级临时激活字体（不复制进系统目录）");
        var actArg = new Argument<string>("file");
        actCmd.Arguments.Add(actArg);
        actCmd.SetAction(async (pr, ct) =>
        {
            var svc = host.Services.GetRequiredService<IFontInstallService>();
            var res = await svc.ActivateAsync(pr.GetValue(actArg)!, null, ct);
            Console.WriteLine(res.IsSuccess ? $"激活成功（加载 {res.AddedFaces} 个字面）" : $"激活失败: {res.ErrorMessage}");
            return res.IsSuccess ? 0 : 1;
        });
        root.Subcommands.Add(actCmd);

        // 6. edit-name
        var editCmd = new Command("edit-name", "编辑字体 name 表并另存为新文件（自动重算校验和）");
        var editArg = new Argument<string>("file");
        var editOutOpt = new Option<string>("--out", "-o") { Required = true, Description = "输出文件路径" };
        var editFamOpt = new Option<string?>("--family") { Description = "新家族名 (NameID 1)" };
        var editSubOpt = new Option<string?>("--subfamily") { Description = "新子族名 (NameID 2)" };
        var editFullOpt = new Option<string?>("--full-name") { Description = "新全名 (NameID 4)" };
        var editCopyOpt = new Option<string?>("--copyright") { Description = "新版权信息 (NameID 0)" };
        var editZhFamOpt = new Option<string?>("--zh-family") { Description = "中文家族名 (zh-CN)" };
        editCmd.Arguments.Add(editArg);
        editCmd.Options.Add(editOutOpt);
        editCmd.Options.Add(editFamOpt);
        editCmd.Options.Add(editSubOpt);
        editCmd.Options.Add(editFullOpt);
        editCmd.Options.Add(editCopyOpt);
        editCmd.Options.Add(editZhFamOpt);
        editCmd.SetAction(async (pr, ct) =>
        {
            var svc = host.Services.GetRequiredService<IFontEditService>();
            var updates = new Dictionary<NameId, string>();
            if (pr.GetValue(editFamOpt) is { } fam) updates[NameId.Family] = fam;
            if (pr.GetValue(editSubOpt) is { } sub) updates[NameId.Subfamily] = sub;
            if (pr.GetValue(editFullOpt) is { } full) updates[NameId.FullName] = full;
            if (pr.GetValue(editCopyOpt) is { } copy) updates[NameId.Copyright] = copy;
            string? zhFam = pr.GetValue(editZhFamOpt);

            var req = new FontEditRequest(
                pr.GetValue(editArg)!,
                pr.GetValue(editOutOpt)!,
                FaceIndex: 0,
                UpdatedNames: updates,
                AlsoUpdateChinese: !string.IsNullOrWhiteSpace(zhFam),
                ChineseFamilyName: zhFam,
                ChineseFullName: zhFam);

            var res = await svc.EditFontAsync(req, EnterpriseRole.Admin, ct);
            Console.WriteLine(res.IsSuccess
                ? $"编辑并自校验成功: {res.OutputPath}\n  旧 SHA-256: {res.OldSha256}\n  新 SHA-256: {res.NewSha256}"
                : $"编辑失败: {res.ErrorMessage}");
            return res.IsSuccess ? 0 : 1;
        });
        root.Subcommands.Add(editCmd);

        // 7. unpack-ttc
        var unpackCmd = new Command("unpack-ttc", "将 TTC/OTC 字体集合拆包为独立 TTF/OTF 文件");
        var unpackArg = new Argument<string>("file");
        var unpackDirOpt = new Option<string>("--out-dir", "-o") { Required = true };
        unpackCmd.Arguments.Add(unpackArg);
        unpackCmd.Options.Add(unpackDirOpt);
        unpackCmd.SetAction(async (pr, ct) =>
        {
            var svc = host.Services.GetRequiredService<IFontEditService>();
            var files = await svc.UnpackCollectionAsync(pr.GetValue(unpackArg)!, pr.GetValue(unpackDirOpt)!, ct);
            Console.WriteLine($"已拆包 {files.Count} 个字体文件:");
            foreach (string f in files) Console.WriteLine($"  - {f}");
            return 0;
        });
        root.Subcommands.Add(unpackCmd);

        // 8. convert (TTF/OTF <-> WOFF 1.0)
        var convCmd = new Command("convert", "无损转换字体格式（TTF/OTF/TTC ⇄ WOFF 1.0）");
        var convArg = new Argument<string>("file");
        var convOutOpt = new Option<string>("--out", "-o") { Required = true, Description = "目标路径（.woff / .ttf / .otf）" };
        var convFaceOpt = new Option<int>("--face") { DefaultValueFactory = _ => 0, Description = "TTC 集合内的字面索引" };
        convCmd.Arguments.Add(convArg);
        convCmd.Options.Add(convOutOpt);
        convCmd.Options.Add(convFaceOpt);
        convCmd.SetAction(async (pr, ct) =>
        {
            var svc = host.Services.GetRequiredService<IFontEditService>();
            var res = await svc.ConvertFormatAsync(pr.GetValue(convArg)!, pr.GetValue(convOutOpt)!, pr.GetValue(convFaceOpt), ct);
            Console.WriteLine(res.IsSuccess
                ? $"转换并自校验成功: {res.OutputPath} (SHA-256: {res.NewSha256})"
                : $"转换失败: {res.ErrorMessage}");
            return res.IsSuccess ? 0 : 1;
        });
        root.Subcommands.Add(convCmd);

        // 9. check-doc (local missing-font detector)
        var docCmd = new Command("check-doc", "离线检测 Office/PDF/SVG/HTML/CSS 文档引用字体与缺字情况");
        var docArg = new Argument<string>("document");
        var docActOpt = new Option<bool>("--activate") { Description = "自动会话激活库中匹配到的未激活字体" };
        docCmd.Arguments.Add(docArg);
        docCmd.Options.Add(docActOpt);
        docCmd.SetAction(async (pr, ct) =>
        {
            var analyzer = host.Services.GetRequiredService<IDocumentFontAnalyzer>();
            var installer = host.Services.GetRequiredService<IFontInstallService>();
            var res = await analyzer.AnalyzeDocumentAsync(pr.GetValue(docArg)!, ct);
            Console.WriteLine($"文档: {res.DocumentPath} ({res.DocumentType}) | 就绪 {res.ReadyCount} · 可激活 {res.ActivatableCount} · 缺失 {res.MissingCount}");
            foreach (var u in res.Usages)
            {
                Console.WriteLine($"  [{u.Status,-22}] {u.ReferencedName,-28} ({u.SourceDetail}) {(u.MatchedFace is not null ? $"-> {u.MatchedFace.DisplayName}" : "")}");
                if (pr.GetValue(docActOpt) && u.Status == DocumentFontStatus.ActivatableFromLibrary && u.MatchedFace is not null)
                {
                    var act = await installer.ActivateAsync(u.MatchedFace.FilePath, u.MatchedFace.Id, ct);
                    Console.WriteLine($"      ↳ 自动激活: {(act.IsSuccess ? "成功" : act.ErrorMessage)}");
                }
            }
            return res.MissingCount > 0 ? 2 : 0;
        });
        root.Subcommands.Add(docCmd);

        // 10. similar (offline QuickMatch)
        var simCmd = new Command("similar", "离线相似字体推荐 (QuickMatch)，支持寻找免费/已授权商用替代字体");
        var simArg = new Argument<string>("query");
        var simSafeOpt = new Option<bool>("--safe-only") { Description = "仅推荐低风险或已登记企业授权的替代字体" };
        simCmd.Arguments.Add(simArg);
        simCmd.Options.Add(simSafeOpt);
        simCmd.SetAction(async (pr, ct) =>
        {
            string q = pr.GetValue(simArg)!;
            var hitList = (await repo.QueryFacesAsync(new FontQueryFilter { SearchText = q, Take = 1 }, ct)).Items;
            var hit = hitList.Count > 0 ? hitList[0] : null;
            if (hit is null)
            {
                Console.WriteLine($"未在索引库中找到匹配 '{q}' 的字体（请先运行 zhiti scan）。");
                return 1;
            }
            var all = (await repo.QueryFacesAsync(new FontQueryFilter { Take = 3000 }, ct)).Items;
            var matches = FontSimilarityEngine.FindSimilar(hit, all, topK: 10, onlySafeOrLicensed: pr.GetValue(simSafeOpt));
            Console.WriteLine($"基准字体: {hit.DisplayName} ({hit.Category}, 风险: {hit.ComplianceRisk})");
            foreach (var m in matches)
            {
                Console.WriteLine($"  {m.SimilarityScore,5:F1}% | {Trunc(m.Face.DisplayName, 26),-27} | {m.Face.ComplianceRisk,-9} | {m.MatchReasons}");
            }
            return 0;
        });
        root.Subcommands.Add(simCmd);

        // 11. report compliance（全量分页拉取，无 5000 条截断）
        var reportCmd = new Command("report", "导出全库企业商业字体合规报告 CSV");
        var reportOutOpt = new Option<string>("--out", "-o") { Required = true, Description = "输出 CSV 路径" };
        reportCmd.Options.Add(reportOutOpt);
        reportCmd.SetAction(async (pr, ct) =>
        {
            var exp = host.Services.GetRequiredService<ISpecimenExportService>();
            var allFaces = new List<FontFaceRecord>();
            int skip = 0;
            const int batch = 2000;
            while (true)
            {
                var page = await repo.QueryFacesAsync(new FontQueryFilter { Skip = skip, Take = batch }, ct);
                allFaces.AddRange(page.Items);
                skip += page.Items.Count;
                if (page.Items.Count < batch || allFaces.Count >= page.TotalCount) break;
            }
            var licenses = await repo.GetLicensesAsync(ct);
            await exp.ExportComplianceReportCsvAsync(pr.GetValue(reportOutOpt)!, allFaces, licenses, ct);
            Console.WriteLine($"合规报告已导出: {pr.GetValue(reportOutOpt)} (共 {allFaces.Count} 款字体)");
            return 0;
        });
        root.Subcommands.Add(reportCmd);

        // 12. audit-verify（校验审计日志 SHA-256 防篡改哈希链）
        var auditVerifyCmd = new Command("audit-verify", "校验本地安全审计日志的 SHA-256 哈希链完整性");
        auditVerifyCmd.SetAction(async (_, ct) =>
        {
            var res = await repo.VerifyAuditChainAsync(ct);
            Console.WriteLine(res.IsValid ? $"[通过] {res.Message}" : $"[告警] {res.Message}");
            return res.IsValid ? 0 : 1;
        });
        root.Subcommands.Add(auditVerifyCmd);

        return await root.Parse(args).InvokeAsync();
    }

    private static string Trunc(string s, int max) =>
        s.Length <= max ? s : s[..(max - 1)] + "…";
}
