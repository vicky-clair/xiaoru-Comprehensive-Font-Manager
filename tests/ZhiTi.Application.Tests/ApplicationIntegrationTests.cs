using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using ZhiTi.Application.Services;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;
using ZhiTi.Data;
using ZhiTi.OpenType;
using ZhiTi.OpenType.Tables;
using ZhiTi.Platform;
using Xunit;

namespace ZhiTi.Application.Tests;

public sealed class ApplicationIntegrationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteFontRepository _repo;
    private readonly AuditLogService _audit;

    public ApplicationIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"zhiti_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _repo = new SqliteFontRepository(Path.Combine(_tempDir, "test.db"));
        _repo.InitializeAsync().GetAwaiter().GetResult();
        _audit = new AuditLogService(_repo);
    }

    private sealed class StubPolicyProvider(EnterprisePolicy policy) : IPolicyProvider
    {
        public EnterprisePolicy GetCurrentPolicy() => policy;
        public bool IsUntrustedFontBlockingEnabled() => false;
    }

    private static byte[] CreateSampleTtf(string family, string vendorId, string copyright, string zhName, ushort fsType = 0x0002)
    {
        var head = new byte[54];
        head.AsSpan().WriteU32(0, 0x00010000);
        head.AsSpan().WriteU16(18, 1000);
        var hhea = new byte[36]; hhea.AsSpan().WriteU32(0, 0x00010000);
        var maxp = new byte[6]; maxp.AsSpan().WriteU32(0, 0x00005000); maxp.AsSpan().WriteU16(4, 64);
        var os2 = new byte[78];
        os2.AsSpan().WriteU16(4, 400);
        os2.AsSpan().WriteU16(6, 5);
        os2.AsSpan().WriteU16(8, fsType);
        System.Text.Encoding.ASCII.GetBytes(vendorId.PadRight(4)[..4]).CopyTo(os2, 58);
        var post = new byte[32]; post.AsSpan().WriteU32(0, 0x00030000);

        var names = new List<NameEntry>
        {
            new(3, 1, 0x0409, NameId.Family, family),
            new(3, 1, 0x0409, NameId.Subfamily, "Regular"),
            new(3, 1, 0x0409, NameId.FullName, $"{family} Regular"),
            new(3, 1, 0x0409, NameId.PostScriptName, $"{family}-Regular"),
            new(3, 1, 0x0409, NameId.Copyright, copyright),
            new(3, 1, 0x0804, NameId.Family, zhName),
            new(3, 1, 0x0804, NameId.FullName, $"{zhName} 常规"),
        };

        return OpenTypeWriter.AssembleSfnt(SfntReader.SfntTrueType, new Dictionary<string, byte[]>
        {
            ["head"] = head,
            ["hhea"] = hhea,
            ["maxp"] = maxp,
            ["OS/2"] = os2,
            ["post"] = post,
            ["cmap"] = new byte[12],
            ["name"] = NameTableParser.Write(names),
            ["glyf"] = new byte[16],
            ["loca"] = new byte[8],
        });
    }

    [Fact]
    public async Task SqliteFts5TrigramSearch_Duplicates_AndComplianceRecomputation()
    {
        long sid = await _repo.UpsertSourceAsync(new FontSource(0, "TestSrc", _tempDir, "Folder", true, true));

        byte[] fzBytes = CreateSampleTtf("FZLTHK", "FZ  ", "Founder Commercial", "方正兰亭黑");
        string path1 = Path.Combine(_tempDir, "fz1.ttf");
        string path2 = Path.Combine(_tempDir, "fz_copy.ttf");
        await File.WriteAllBytesAsync(path1, fzBytes);
        await File.WriteAllBytesAsync(path2, fzBytes);

        var p1 = OpenTypeParser.ParseFile(path1);
        var p2 = OpenTypeParser.ParseFile(path2);

        await _repo.UpsertFileWithFacesAsync(
            new FontFileRecord(0, sid, p1.FilePath, p1.Sha256, p1.FileSize, p1.LastWriteTimeUtc, p1.Format, 1, p1.Status),
            p1.Faces.Select(f => f.Record).ToList());
        await _repo.UpsertFileWithFacesAsync(
            new FontFileRecord(0, sid, p2.FilePath, p2.Sha256, p2.FileSize, p2.LastWriteTimeUtc, p2.Format, 1, p2.Status),
            p2.Faces.Select(f => f.Record).ToList());

        // Trigram FTS5 search (>= 3 CJK chars)
        var ftsRes = await _repo.QueryFacesAsync(new FontQueryFilter { SearchText = "方正兰" });
        Assert.Equal(2, ftsRes.TotalCount);
        Assert.All(ftsRes.Items, f => Assert.Equal(ComplianceRisk.High, f.ComplianceRisk));

        // Short query LIKE fallback (< 3 chars)
        var shortRes = await _repo.QueryFacesAsync(new FontQueryFilter { SearchText = "兰亭" });
        Assert.Equal(2, shortRes.TotalCount);

        // Exact hash duplicate detection
        var dups = await _repo.GetDuplicateGroupsAsync();
        Assert.Contains(dups, g => g.MatchType == "ExactHash" && g.Faces.Count == 2);

        // Register enterprise license for 方正 -> risk should drop from High to Licensed
        await _repo.UpsertLicenseAsync(new LicenseRecord(0, "方正字库", "企业全套", "FZ-2026-888", 200, DateOnly.FromDateTime(DateTime.Today.AddYears(1)), null, "方正"));
        await _repo.RecomputeComplianceAsync();

        var afterLic = await _repo.QueryFacesAsync(new FontQueryFilter { SearchText = "方正兰" });
        Assert.All(afterLic.Items, f => Assert.Equal(ComplianceRisk.Licensed, f.ComplianceRisk));
    }

    [Fact]
    public async Task FontEditService_EnforcesPolicyAndRole_AndWritesAuditLog()
    {
        string src = Path.Combine(_tempDir, "src.ttf");
        string dst = Path.Combine(_tempDir, "dst.ttf");
        await File.WriteAllBytesAsync(src, CreateSampleTtf("CorpSans", "CORP", "Corp", "企业无衬线", fsType: 0x0002));

        // 1. Default policy forbids fsType editing
        var strictPolicy = new StubPolicyProvider(new EnterprisePolicy(AllowFontEditing: true, AllowFsTypeEditing: false));
        var editSvcStrict = new FontEditService(strictPolicy, _audit);

        var blocked = await editSvcStrict.EditFontAsync(
            new FontEditRequest(src, dst, 0, NewFsType: 0x0000),
            EnterpriseRole.Admin);
        Assert.False(blocked.IsSuccess);

        var logs = await _audit.GetRecentAsync(10);
        Assert.Contains(logs, l => l.Action == AuditAction.PolicyBlocked);

        // 2. Policy allows fsType editing + Admin role -> succeeds and passes self-verification
        var openPolicy = new StubPolicyProvider(new EnterprisePolicy(AllowFontEditing: true, AllowFsTypeEditing: true));
        var editSvcOpen = new FontEditService(openPolicy, _audit);

        var ok = await editSvcOpen.EditFontAsync(
            new FontEditRequest(src, dst, 0, new Dictionary<NameId, string> { [NameId.Family] = "CorpSansV2" }, NewFsType: 0x0000),
            EnterpriseRole.Admin);
        Assert.True(ok.IsSuccess);
        Assert.True(File.Exists(dst));

        var verify = OpenTypeParser.ParseFile(dst);
        Assert.Equal(FontFileStatus.Valid, verify.Status);
        Assert.Equal((ushort)0x0000, verify.Faces[0].Record.FsType);
    }

    [Fact]
    public async Task VaultService_DeduplicatesBySha256_AndSpecimenExportsHtmlAndCsv()
    {
        string src = Path.Combine(_tempDir, "sample.ttf");
        await File.WriteAllBytesAsync(src, CreateSampleTtf("SampleFont", "GOOG", "SIL Open Font License", "测试样例字体", 0));

        var vault = new VaultService(Path.Combine(_tempDir, "Vault"), _audit);
        var (p1, existed1) = await vault.ImportToVaultAsync(src);
        var (p2, existed2) = await vault.ImportToVaultAsync(src);
        var (p3, existed3) = await vault.ImportToVaultAsync(p1); // 已在 Vault 内的文件再次批量入库应直接幂等跳过

        Assert.False(existed1);
        Assert.True(existed2);
        Assert.True(existed3);
        Assert.Equal(p1, p2);
        Assert.Equal(p1, p3);

        var parsed = OpenTypeParser.ParseFile(p1);
        var exporter = new SpecimenExportService(_audit);

        string htmlPath = Path.Combine(_tempDir, "specimen.html");
        await exporter.ExportHtmlSpecimenAsync(htmlPath, [parsed.Faces[0].Record], SpecimenKind.Waterfall, "测试文本", 32);
        string html = await File.ReadAllTextAsync(htmlPath);
        Assert.Contains("Xiaoru Comprehensive Font Manager", html);
        Assert.Contains("@font-face", html);

        string csvPath = Path.Combine(_tempDir, "compliance.csv");
        await exporter.ExportComplianceReportCsvAsync(csvPath, [parsed.Faces[0].Record], []);
        Assert.True(File.Exists(csvPath));
    }

    [Fact]
    public async Task DocumentFontAnalyzer_DetectsOoxmlPdfAndCssFonts_AndMatchesLocalLibrary()
    {
        long sid = await _repo.UpsertSourceAsync(new FontSource(0, "LocalLib", _tempDir, "Folder", true, true));
        string fzPath = Path.Combine(_tempDir, "fzlthk.ttf");
        await File.WriteAllBytesAsync(fzPath, CreateSampleTtf("FZLTHK", "FZ  ", "Founder", "方正兰亭黑"));
        var parsed = OpenTypeParser.ParseFile(fzPath);
        await _repo.UpsertFileWithFacesAsync(
            new FontFileRecord(0, sid, parsed.FilePath, parsed.Sha256, parsed.FileSize, parsed.LastWriteTimeUtc, parsed.Format, 1, parsed.Status),
            parsed.Faces.Select(f => f.Record).ToList());

        var analyzer = new DocumentFontAnalyzer(_repo);

        // 1. Synthetic DOCX (OOXML ZIP with word/fontTable.xml)
        string docxPath = Path.Combine(_tempDir, "sample.docx");
        using (var zip = System.IO.Compression.ZipFile.Open(docxPath, System.IO.Compression.ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("word/fontTable.xml");
            await using var writer = new StreamWriter(entry.Open());
            await writer.WriteAsync("""
                <w:fonts xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:font w:name="方正兰亭黑" />
                  <w:font w:name="NonExistentDesignerFont" />
                </w:fonts>
                """);
        }

        var docxRes = await analyzer.AnalyzeDocumentAsync(docxPath);
        Assert.Equal(1, docxRes.ActivatableCount);
        Assert.Equal(1, docxRes.MissingCount);
        Assert.Contains(docxRes.Usages, u => u.ReferencedName == "方正兰亭黑" && u.Status == DocumentFontStatus.ActivatableFromLibrary);
        Assert.Contains(docxRes.Usages, u => u.ReferencedName == "NonExistentDesignerFont" && u.Status == DocumentFontStatus.Missing);

        // 2. Synthetic PDF with subset prefix ABCDEF+FZLTHK
        string pdfPath = Path.Combine(_tempDir, "sample.pdf");
        await File.WriteAllTextAsync(pdfPath, "%PDF-1.7\n1 0 obj << /Type /Font /BaseFont /ABCDEF+FZLTHK >> endobj\n2 0 obj << /Type /Font /BaseFont /GhostFontPro >> endobj\n");
        var pdfRes = await analyzer.AnalyzeDocumentAsync(pdfPath);
        Assert.Contains(pdfRes.Usages, u => u.ReferencedName == "FZLTHK" && u.Status == DocumentFontStatus.ActivatableFromLibrary);
        Assert.Contains(pdfRes.Usages, u => u.ReferencedName == "GhostFontPro" && u.Status == DocumentFontStatus.Missing);

        // 3. CSS file
        string cssPath = Path.Combine(_tempDir, "styles.css");
        await File.WriteAllTextAsync(cssPath, "body { font-family: '方正兰亭黑', 'MissingWebFont', sans-serif; }");
        var cssRes = await analyzer.AnalyzeDocumentAsync(cssPath);
        Assert.Equal(2, cssRes.Usages.Count); // sans-serif generic excluded
        Assert.Equal(1, cssRes.ActivatableCount);
    }

    [Fact]
    public async Task PersistentAutoActivate_AndWoffConversionService_WorkEndToEnd()
    {
        long sid = await _repo.UpsertSourceAsync(new FontSource(0, "ConvSrc", _tempDir, "Folder", true, true));
        string ttfPath = Path.Combine(_tempDir, "brand.ttf");
        await File.WriteAllBytesAsync(ttfPath, CreateSampleTtf("BrandSans", "GOOG", "SIL OFL", "品牌黑体", 0));

        var parsed = OpenTypeParser.ParseFile(ttfPath);
        await _repo.UpsertFileWithFacesAsync(
            new FontFileRecord(0, sid, parsed.FilePath, parsed.Sha256, parsed.FileSize, parsed.LastWriteTimeUtc, parsed.Format, 1, parsed.Status),
            parsed.Faces.Select(f => f.Record).ToList());

        var face = (await _repo.QueryFacesAsync(new FontQueryFilter { SearchText = "品牌黑体" })).Items[0];
        await _repo.SetAutoActivateAsync(face.Id, true);
        var persisted = await _repo.GetAutoActivateFacesAsync();
        Assert.Single(persisted);
        Assert.True(persisted[0].AutoActivate);

        var editSvc = new FontEditService(new StubPolicyProvider(EnterprisePolicy.Default), _audit);
        string woffPath = Path.Combine(_tempDir, "brand.woff");
        string restoredPath = Path.Combine(_tempDir, "brand_restored.ttf");

        var toWoff = await editSvc.ConvertFormatAsync(ttfPath, woffPath);
        Assert.True(toWoff.IsSuccess);
        Assert.True(File.Exists(woffPath));

        var toTtf = await editSvc.ConvertFormatAsync(woffPath, restoredPath);
        Assert.True(toTtf.IsSuccess);
        Assert.Equal(FontFileStatus.Valid, OpenTypeParser.ParseFile(restoredPath).Status);
    }

    [Fact]
    public void SecurityFixes_SanitizeFileName_AndParseUntrustedFontBlockingFlag()
    {
        // P0-1: Broker 目标文件名净化，防路径遍历并保留真实扩展名
        Assert.Equal("SimHei.ttf", WindowsFontRegistry.SanitizeFileName(@"..\..\evil\SimHei.ttf"));
        Assert.Equal("MyFont.otf", WindowsFontRegistry.SanitizeFileName("MyFont.otf"));

        // P0-5: 支持 REG_BINARY (8-byte little-endian) 与 QWORD 位 48 检测
        ulong bit48 = 1UL << 48;
        byte[] binaryEnabled = BitConverter.GetBytes(bit48);
        byte[] binaryDisabled = BitConverter.GetBytes(0UL);
        Assert.True(RegistryPolicyProvider.ParseUntrustedFontBlockingFlag(binaryEnabled));
        Assert.False(RegistryPolicyProvider.ParseUntrustedFontBlockingFlag(binaryDisabled));
        Assert.True(RegistryPolicyProvider.ParseUntrustedFontBlockingFlag(unchecked((long)bit48)));
        Assert.False(RegistryPolicyProvider.ParseUntrustedFontBlockingFlag(0L));
        Assert.False(RegistryPolicyProvider.ParseUntrustedFontBlockingFlag(null));
    }

    [Fact]
    public async Task ResetSessionActivations_AndAuditHashChainIntegrity_DetectTampering()
    {
        // P0-2: 启动时重置会话临时激活状态，保留已安装状态
        long sid = await _repo.UpsertSourceAsync(new FontSource(0, "SessSrc", _tempDir, "Folder", true, true));
        string p = Path.Combine(_tempDir, "sess.ttf");
        await File.WriteAllBytesAsync(p, CreateSampleTtf("SessSans", "GOOG", "SIL OFL", "会话测试体", 0));
        var parsed = OpenTypeParser.ParseFile(p);
        var ids = await _repo.UpsertFileWithFacesAsync(
            new FontFileRecord(0, sid, parsed.FilePath, parsed.Sha256, parsed.FileSize, parsed.LastWriteTimeUtc, parsed.Format, 1, parsed.Status),
            parsed.Faces.Select(f => f.Record).ToList());
        Assert.Single(ids);

        await _repo.UpdateActivationStateAsync(ids[0], ActivationState.SessionActivated, InstallScope.None, null);
        Assert.Equal(ActivationState.SessionActivated, (await _repo.GetFaceByIdAsync(ids[0]))!.ActivationState);

        await _repo.ResetSessionActivationsAsync();
        Assert.Equal(ActivationState.Inactive, (await _repo.GetFaceByIdAsync(ids[0]))!.ActivationState);

        // P0-7: 审计日志 SHA-256 哈希链正常校验与篡改检出
        await _audit.WriteAsync(AuditAction.Scan, ids[0], "Scan1", new { count = 1 });
        await _audit.WriteAsync(AuditAction.Activate, ids[0], "SessSans", new { path = p });
        var intact = await _repo.VerifyAuditChainAsync();
        Assert.True(intact.IsValid);
        Assert.Equal(2, intact.VerifiedEntries);

        // 模拟外部恶意修改 SQLite audit_logs 表的 target_name 字段
        await using (var conn = new SqliteConnection($"Data Source={Path.Combine(_tempDir, "test.db")}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE audit_logs SET target_name = 'TamperedName' WHERE id = 1;";
            await cmd.ExecuteNonQueryAsync();
        }

        var tampered = await _repo.VerifyAuditChainAsync();
        Assert.False(tampered.IsValid);
        Assert.Equal(1, tampered.FirstBrokenId);
    }

    [Fact]
    public async Task DocumentFontAnalyzer_DecompressesPdfFlateObjStmStreams()
    {
        // P1-5: 构造包含 FlateDecode (ZLib) 压缩 /BaseFont 流对象的 PDF 1.5+ 文件
        long sid = await _repo.UpsertSourceAsync(new FontSource(0, "PdfSrc", _tempDir, "Folder", true, true));
        string fPath = Path.Combine(_tempDir, "flate.ttf");
        await File.WriteAllBytesAsync(fPath, CreateSampleTtf("CompressedPro", "GOOG", "SIL OFL", "压缩流字体", 0));
        var parsed = OpenTypeParser.ParseFile(fPath);
        await _repo.UpsertFileWithFacesAsync(
            new FontFileRecord(0, sid, parsed.FilePath, parsed.Sha256, parsed.FileSize, parsed.LastWriteTimeUtc, parsed.Format, 1, parsed.Status),
            parsed.Faces.Select(f => f.Record).ToList());

        byte[] innerPayload = Encoding.Latin1.GetBytes("<< /Type /Font /BaseFont /XYZABC+CompressedPro-Regular >> << /Type /Font /BaseFont /MissingCompressedFont >>");
        byte[] compressed;
        using (var ms = new MemoryStream())
        {
            using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(innerPayload, 0, innerPayload.Length);
            }
            compressed = ms.ToArray();
        }

        string pdfPath = Path.Combine(_tempDir, "compressed.pdf");
        using (var fs = File.Create(pdfPath))
        {
            fs.Write(Encoding.Latin1.GetBytes("%PDF-1.7\n1 0 obj << /Type /ObjStm /Filter /FlateDecode >>\nstream\n"));
            fs.Write(compressed);
            fs.Write(Encoding.Latin1.GetBytes("\nendstream\nendobj\n%%EOF\n"));
        }

        var analyzer = new DocumentFontAnalyzer(_repo);
        var res = await analyzer.AnalyzeDocumentAsync(pdfPath);
        Assert.Contains(res.Usages, u => u.ReferencedName == "CompressedPro-Regular" && u.Status == DocumentFontStatus.ActivatableFromLibrary);
        Assert.Contains(res.Usages, u => u.ReferencedName == "MissingCompressedFont" && u.Status == DocumentFontStatus.Missing);
    }

    [Fact]
    public async Task ActivationFilterMode_DistinguishesInstalledSessionActivatedAndInactiveFonts()
    {
        long sid = await _repo.UpsertSourceAsync(new FontSource(0, "ActSrc", _tempDir, "Folder", true, true));

        async Task<long> InsertFontAsync(string fileName, string family, string zhName, ActivationState state, InstallScope scope)
        {
            string p = Path.Combine(_tempDir, fileName);
            await File.WriteAllBytesAsync(p, CreateSampleTtf(family, "GOOG", "SIL OFL", zhName, 0));
            var parsed = OpenTypeParser.ParseFile(p);
            var ids = await _repo.UpsertFileWithFacesAsync(
                new FontFileRecord(0, sid, parsed.FilePath, parsed.Sha256, parsed.FileSize, parsed.LastWriteTimeUtc, parsed.Format, 1, parsed.Status),
                parsed.Faces.Select(f => f.Record).ToList());
            await _repo.UpdateActivationStateAsync(ids[0], state, scope, null);
            return ids[0];
        }

        long idInactive = await InsertFontAsync("f_inactive.ttf", "InactiveFont", "未激活体", ActivationState.Inactive, InstallScope.None);
        long idSession = await InsertFontAsync("f_session.ttf", "SessionFont", "临时激活体", ActivationState.SessionActivated, InstallScope.None);
        long idUser = await InsertFontAsync("f_user.ttf", "UserFont", "用户安装体", ActivationState.InstalledUser, InstallScope.CurrentUser);
        long idMachine = await InsertFontAsync("f_machine.ttf", "MachineFont", "系统安装体", ActivationState.InstalledMachine, InstallScope.AllUsers);

        var allRes = await _repo.QueryFacesAsync(new FontQueryFilter { SourceId = sid, ActivationFilter = ActivationFilterMode.All });
        Assert.Equal(4, allRes.TotalCount);

        var availRes = await _repo.QueryFacesAsync(new FontQueryFilter { SourceId = sid, ActivationFilter = ActivationFilterMode.Available });
        Assert.Equal(3, availRes.TotalCount);
        Assert.DoesNotContain(availRes.Items, f => f.Id == idInactive);

        var instRes = await _repo.QueryFacesAsync(new FontQueryFilter { SourceId = sid, ActivationFilter = ActivationFilterMode.Installed });
        Assert.Equal(2, instRes.TotalCount);
        Assert.Contains(instRes.Items, f => f.Id == idUser);
        Assert.Contains(instRes.Items, f => f.Id == idMachine);

        var sessRes = await _repo.QueryFacesAsync(new FontQueryFilter { SourceId = sid, ActivationFilter = ActivationFilterMode.SessionActivated });
        Assert.Single(sessRes.Items);
        Assert.Equal(idSession, sessRes.Items[0].Id);

        var inactRes = await _repo.QueryFacesAsync(new FontQueryFilter { SourceId = sid, ActivationFilter = ActivationFilterMode.Inactive });
        Assert.Single(inactRes.Items);
        Assert.Equal(idInactive, inactRes.Items[0].Id);
    }

    private sealed class NoopScannerClient : IIsolatedScannerClient
    {
        public bool IsAvailable => false;
        public Task<ZhiTi.Ipc.ScannedFontDto?> TryParseInSandboxAsync(string filePath, CancellationToken ct = default) =>
            Task.FromResult<ZhiTi.Ipc.ScannedFontDto?>(null);
        public void Dispose() { }
    }

    private sealed class NoopInstallService : IFontInstallService
    {
        public Task<InstallResult> InstallAsync(string filePath, string registryValueName, InstallScope scope, bool overwrite = false, CancellationToken ct = default) =>
            Task.FromResult(InstallResult.Failed("noop"));
        public Task<InstallResult> UninstallAsync(string installedPath, string registryValueName, InstallScope scope, CancellationToken ct = default) =>
            Task.FromResult(InstallResult.Failed("noop"));
        public Task<ActivationResult> ActivateAsync(string filePath, long? faceId = null, CancellationToken ct = default) =>
            Task.FromResult(ActivationResult.Failed("noop"));
        public Task<ActivationResult> DeactivateAsync(string filePath, long? faceId = null, CancellationToken ct = default) =>
            Task.FromResult(ActivationResult.Failed("noop"));
        public IReadOnlyDictionary<string, (InstallScope Scope, string RegistryName)> EnumerateInstalledFonts() =>
            new Dictionary<string, (InstallScope, string)>();
        public bool IsSessionActivated(string filePath) => false;
    }

    [Fact]
    public async Task BrokerPathBoundary_AndAllowedSourcesPolicy_BlockUnauthorizedDirectories()
    {
        // A-1: 严格校验目录边界，拦截 Fonts2 前缀伪造、根目录本身与 .. 路径穿越
        string winFonts = WindowsFontRegistry.SystemFontsDirectory;
        Assert.True(WindowsFontRegistry.IsPathInsideDirectory(Path.Combine(winFonts, "arial.ttf"), winFonts));
        Assert.False(WindowsFontRegistry.IsPathInsideDirectory(winFonts, winFonts));
        Assert.False(WindowsFontRegistry.IsPathInsideDirectory(winFonts + "2\\evil.ttf", winFonts));
        Assert.False(WindowsFontRegistry.IsPathInsideDirectory(Path.Combine(winFonts, "..", "System32", "cmd.exe"), winFonts));

        // A-3: AllowedSources 策略真实拦截白名单之外的自定义字体目录并写入审计日志
        string allowedDir = Path.Combine(_tempDir, "ApprovedFonts");
        string blockedDir = Path.Combine(_tempDir, "UntrustedFonts");
        Directory.CreateDirectory(allowedDir);
        Directory.CreateDirectory(blockedDir);
        await File.WriteAllBytesAsync(Path.Combine(allowedDir, "ok.ttf"), CreateSampleTtf("OkFont", "GOOG", "SIL OFL", "白名单体", 0));
        await File.WriteAllBytesAsync(Path.Combine(blockedDir, "no.ttf"), CreateSampleTtf("NoFont", "GOOG", "SIL OFL", "黑名单体", 0));

        var policy = new StubPolicyProvider(new EnterprisePolicy(AllowedSources: [allowedDir]));
        var vault = new VaultService(Path.Combine(_tempDir, "VaultPolicy"), _audit);
        using var scanner = new NoopScannerClient();
        var scanSvc = new FontScanService(
            _repo,
            new NoopInstallService(),
            vault,
            _audit,
            policy,
            scanner,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<FontScanService>.Instance);

        long blockedSrcId = await _repo.UpsertSourceAsync(new FontSource(0, "Blocked", blockedDir, "Folder", true, true));
        var blockedRes = await scanSvc.ScanSourceAsync(new FontSource(blockedSrcId, "Blocked", blockedDir, "Folder", true, true));
        Assert.Equal(0, blockedRes.TotalDiscovered);

        long allowedSrcId = await _repo.UpsertSourceAsync(new FontSource(0, "Allowed", allowedDir, "Folder", true, true));
        var allowedRes = await scanSvc.ScanSourceAsync(new FontSource(allowedSrcId, "Allowed", allowedDir, "Folder", true, true));
        Assert.Equal(1, allowedRes.TotalDiscovered);

        var logs = await _audit.GetRecentAsync(10);
        Assert.Contains(logs, l => l.Action == AuditAction.PolicyBlocked && l.TargetName == "Blocked");
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}
