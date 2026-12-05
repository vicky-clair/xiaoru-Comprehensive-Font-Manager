using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;
using ZhiTi.OpenType;
using ZhiTi.Platform;

namespace ZhiTi.Application.Services;

/// <summary>
/// 多阶段并行增量字体扫描与索引管道：
/// 通过有界 System.Threading.Channels 将文件枚举、mtime/size 增量比对、并行 OpenType 解析与单写者批量入库解耦。
/// </summary>
public sealed class FontScanService(
    IFontRepository repository,
    IFontInstallService installService,
    IVaultService vaultService,
    IAuditLog auditLog,
    IPolicyProvider policyProvider,
    IIsolatedScannerClient scannerClient,
    ILogger<FontScanService> logger) : IFontScanService
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ttf", ".otf", ".ttc", ".otc", ".woff", ".woff2",
    };

    /// <summary>确保默认字体源存在（Windows 系统字体、当前用户字体、Xiaoru 托管库 Vault）。</summary>
    public async Task EnsureDefaultSourcesAsync(CancellationToken ct = default)
    {
        var existing = await repository.GetSourcesAsync(ct);
        if (existing.Count > 0) return;

        await repository.UpsertSourceAsync(new FontSource(
            0, "Windows 系统字体", WindowsFontRegistry.SystemFontsDirectory, "System", Recursive: false, Enabled: true), ct);

        Directory.CreateDirectory(WindowsFontRegistry.UserFontsDirectory);
        await repository.UpsertSourceAsync(new FontSource(
            0, "当前用户字体", WindowsFontRegistry.UserFontsDirectory, "User", Recursive: false, Enabled: true), ct);

        Directory.CreateDirectory(vaultService.VaultDirectory);
        await repository.UpsertSourceAsync(new FontSource(
            0, "Xiaoru 托管字体库 (Vault)", vaultService.VaultDirectory, "Vault", Recursive: true, Enabled: true), ct);
    }

    /// <summary>增量扫描全部已启用字体源，随后同步 Windows 注册表安装状态并重算全库合规风险。</summary>
    public async Task<ScanProgress> ScanAllEnabledSourcesAsync(IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        await EnsureDefaultSourcesAsync(ct);
        var sources = await repository.GetSourcesAsync(ct);

        int totalDisc = 0, totalProc = 0, totalUpdated = 0, totalSkipped = 0, totalCorrupted = 0;
        foreach (var src in sources.Where(s => s.Enabled))
        {
            var res = await ScanSourceAsync(src, progress, ct);
            totalDisc += res.TotalDiscovered;
            totalProc += res.ProcessedFiles;
            totalUpdated += res.NewOrUpdatedFiles;
            totalSkipped += res.SkippedUnchangedFiles;
            totalCorrupted += res.CorruptedFiles;
        }

        // Synchronize Windows registry installed flags and license compliance
        var installed = installService.EnumerateInstalledFonts();
        await repository.SyncInstalledStatesAsync(installed, ct);
        await repository.RecomputeComplianceAsync(ct);

        return new ScanProgress(totalDisc, totalProc, totalUpdated, totalSkipped, totalCorrupted, "扫描完成");
    }

    /// <summary>并行增量扫描单个字体源：跳过未变更文件、清理已删除索引、不可信自定义目录优先经隔离进程解析。</summary>
    public async Task<ScanProgress> ScanSourceAsync(FontSource source, IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        // 若企业 HKLM 组策略配置了 AllowedSources 白名单，自定义目录必须在白名单根路径内才允许扫描
        if (string.Equals(source.Kind, "Folder", StringComparison.OrdinalIgnoreCase))
        {
            var policy = policyProvider.GetCurrentPolicy();
            if (policy.AllowedSources is { Count: > 0 } && !IsPathAllowedByPolicy(source.Path, policy.AllowedSources))
            {
                logger.LogWarning("Blocked scanning custom font source {Path} by AllowedSources policy.", source.Path);
                await auditLog.WriteAsync(AuditAction.PolicyBlocked, null, source.Name,
                    new { reason = "AllowedSources", source.Path }, ct);
                return new ScanProgress(0, 0, 0, 0, 0, $"已按企业策略拦截未授权目录: {source.Path}");
            }
        }

        if (!Directory.Exists(source.Path))
        {
            logger.LogWarning("Font source directory does not exist: {Path}", source.Path);
            return new ScanProgress(0, 0, 0, 0, 0, source.Path);
        }

        var existingFiles = (await repository.GetFilesBySourceAsync(source.Id, ct))
            .ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);

        var enumOpts = new EnumerationOptions
        {
            RecurseSubdirectories = source.Recursive,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint,
        };

        var discoveredPaths = new List<string>();
        foreach (string file in Directory.EnumerateFiles(source.Path, "*.*", enumOpts))
        {
            if (SupportedExtensions.Contains(Path.GetExtension(file)))
            {
                discoveredPaths.Add(file);
            }
        }

        // Remove deleted files from index
        var presentSet = new HashSet<string>(discoveredPaths, StringComparer.OrdinalIgnoreCase);
        foreach (var stale in existingFiles.Values.Where(f => !presentSet.Contains(f.Path)))
        {
            await repository.DeleteFileAsync(stale.Id, ct);
        }

        var channel = Channel.CreateBounded<(FontFileRecord File, IReadOnlyList<FontFaceRecord> Faces)>(
            new BoundedChannelOptions(64) { SingleReader = true, SingleWriter = false });

        int processed = 0, updated = 0, skipped = 0, corrupted = 0;
        int total = discoveredPaths.Count;

        // Writer task (single writer to SQLite)
        Task writerTask = Task.Run(async () =>
        {
            await foreach (var (fileRec, faces) in channel.Reader.ReadAllAsync(ct))
            {
                await repository.UpsertFileWithFacesAsync(fileRec, faces, ct);
            }
        }, ct);

        // Parallel parser workers
        var parallelOpts = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8),
            CancellationToken = ct,
        };

        try
        {
            await Parallel.ForEachAsync(discoveredPaths, parallelOpts, async (path, token) =>
            {
                try
                {
                    var fi = new FileInfo(path);
                    if (existingFiles.TryGetValue(path, out var prev) &&
                        prev.Size == fi.Length &&
                        Math.Abs((prev.LastWriteTimeUtc - fi.LastWriteTimeUtc).TotalSeconds) < 1.0)
                    {
                        Interlocked.Increment(ref skipped);
                        int p = Interlocked.Increment(ref processed);
                        if (p % 20 == 0 || p == total)
                        {
                            progress?.Report(new ScanProgress(total, p, updated, skipped, corrupted, path));
                        }
                        return;
                    }

                    // 所有非系统目录来源（Folder / Vault / User）均优先通过隔离解析子进程扫描，降低主进程暴露面
                    bool useSandbox = !string.Equals(source.Kind, "System", StringComparison.OrdinalIgnoreCase) && scannerClient.IsAvailable;
                    FontFileRecord fileRec;
                    IReadOnlyList<FontFaceRecord> faces;
                    FontFileStatus status;

                    if (useSandbox && await scannerClient.TryParseInSandboxAsync(path, token) is { } dto)
                    {
                        status = dto.Status;
                        fileRec = new FontFileRecord(
                            0, source.Id, dto.FilePath, dto.Sha256, dto.FileSize,
                            dto.LastWriteTimeUtc, dto.Format, dto.Faces.Count,
                            dto.Status, dto.ValidationMessage);
                        faces = dto.Faces;
                    }
                    else
                    {
                        var parsed = OpenTypeParser.ParseFile(path);
                        status = parsed.Status;
                        fileRec = new FontFileRecord(
                            0, source.Id, parsed.FilePath, parsed.Sha256, parsed.FileSize,
                            parsed.LastWriteTimeUtc, parsed.Format, parsed.Faces.Count,
                            parsed.Status, parsed.ValidationMessage);
                        faces = parsed.Faces.Select(f => f.Record).ToList();
                    }

                    if (status == FontFileStatus.Corrupted)
                        Interlocked.Increment(ref corrupted);

                    await channel.Writer.WriteAsync((fileRec, faces), token);
                    Interlocked.Increment(ref updated);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to parse font {Path}", path);
                    Interlocked.Increment(ref corrupted);
                }
                finally
                {
                    int p = Interlocked.Increment(ref processed);
                    if (p % 10 == 0 || p == total)
                    {
                        progress?.Report(new ScanProgress(total, p, updated, skipped, corrupted, path));
                    }
                }
            });
        }
        finally
        {
            channel.Writer.Complete();
        }

        await writerTask;
        await repository.UpdateSourceScannedAsync(source.Id, DateTimeOffset.UtcNow, ct);
        await auditLog.WriteAsync(AuditAction.Scan, null, source.Name, new { source.Path, total, updated, skipped, corrupted }, ct);

        return new ScanProgress(total, processed, updated, skipped, corrupted, source.Path);
    }

    /// <summary>解析单个字体文件并精确回查其主字面记录（用于实时目录监听与 Vault 入库增量索引）。</summary>
    public async Task<FontFaceRecord?> ScanSingleFileAsync(string path, long sourceId, CancellationToken ct = default)
    {
        FontFileRecord fileRec;
        IReadOnlyList<FontFaceRecord> faces;

        if (scannerClient.IsAvailable && await scannerClient.TryParseInSandboxAsync(path, ct) is { } dto)
        {
            fileRec = new FontFileRecord(
                0, sourceId, dto.FilePath, dto.Sha256, dto.FileSize,
                dto.LastWriteTimeUtc, dto.Format, dto.Faces.Count,
                dto.Status, dto.ValidationMessage);
            faces = dto.Faces;
        }
        else
        {
            var parsed = OpenTypeParser.ParseFile(path);
            fileRec = new FontFileRecord(
                0, sourceId, parsed.FilePath, parsed.Sha256, parsed.FileSize,
                parsed.LastWriteTimeUtc, parsed.Format, parsed.Faces.Count,
                parsed.Status, parsed.ValidationMessage);
            faces = parsed.Faces.Select(f => f.Record).ToList();
        }

        var upsertedIds = await repository.UpsertFileWithFacesAsync(fileRec, faces, ct);
        await repository.RecomputeComplianceAsync(ct);
        return upsertedIds.Count > 0 ? await repository.GetFaceByIdAsync(upsertedIds[0], ct) : null;
    }

    private static bool IsPathAllowedByPolicy(string candidatePath, IReadOnlyList<string> allowedRoots)
    {
        try
        {
            string fullCand = Path.GetFullPath(candidatePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string rawRoot in allowedRoots)
            {
                if (string.IsNullOrWhiteSpace(rawRoot)) continue;
                string fullRoot = Path.GetFullPath(rawRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(fullCand, fullRoot, StringComparison.OrdinalIgnoreCase) ||
                    WindowsFontRegistry.IsPathInsideDirectory(fullCand, fullRoot))
                {
                    return true;
                }
            }
        }
        catch
        {
            return false;
        }
        return false;
    }
}
