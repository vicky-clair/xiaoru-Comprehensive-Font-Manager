using System.Security.Cryptography;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;

namespace ZhiTi.Application.Services;

/// <summary>
/// 基于 SHA-256 内容寻址的去重托管字体库（Vault，借鉴 Extensis Suitcase Fusion）：
/// 将导入字体按哈希前缀分桶存储于 VaultDirectory/{sha256[0..2]}/{sha256[2..4]}/，与系统 Fonts 目录彻底隔离。
/// </summary>
public sealed class VaultService : IVaultService
{
    private readonly IAuditLog _auditLog;

    public string VaultDirectory { get; }

    public VaultService(string vaultDirectory, IAuditLog auditLog)
    {
        VaultDirectory = vaultDirectory;
        _auditLog = auditLog;
        Directory.CreateDirectory(VaultDirectory);
    }

    public async Task<(string VaultPath, bool AlreadyExisted)> ImportToVaultAsync(string sourcePath, CancellationToken ct = default)
    {
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("源字体文件不存在。", sourcePath);

        string fullSrc = Path.GetFullPath(sourcePath);
        string fullVault = Path.GetFullPath(VaultDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (fullSrc.StartsWith(fullVault, StringComparison.OrdinalIgnoreCase))
        {
            return (fullSrc, true);
        }

        byte[] data = await File.ReadAllBytesAsync(sourcePath, ct);
        string hash = Convert.ToHexStringLower(SHA256.HashData(data));

        string bucket = Path.Combine(VaultDirectory, hash[..2], hash[2..4]);
        Directory.CreateDirectory(bucket);

        string ext = Path.GetExtension(sourcePath);
        string safeBase = Path.GetFileNameWithoutExtension(sourcePath);
        string destPath = Path.Combine(bucket, $"{safeBase}_{hash[..8]}{ext}");

        if (File.Exists(destPath))
        {
            return (destPath, true);
        }

        await File.WriteAllBytesAsync(destPath, data, ct);
        await _auditLog.WriteAsync(AuditAction.VaultImport, null, Path.GetFileName(sourcePath), new { sourcePath, destPath, sha256 = hash }, ct);
        return (destPath, false);
    }
}
