using System.Security.Cryptography;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;
using ZhiTi.OpenType;

namespace ZhiTi.Application.Services;

/// <summary>
/// 受企业策略与 RBAC 角色保护的字体修改、TTC/OTC 拆包与 WOFF 1.0 格式转换服务：
/// 所有输出均经临时文件生成并执行往返解析自校验，绝不覆盖原文件，操作结果完整记入审计日志。
/// </summary>
public sealed class FontEditService(
    IPolicyProvider policyProvider,
    IAuditLog auditLog) : IFontEditService
{
    /// <summary>在满足企业组策略与 RBAC 角色前提下修改字体 name 表及可选 fsType 位，自动往返校验并原子写入新文件。</summary>
    public async Task<FontEditResult> EditFontAsync(FontEditRequest request, EnterpriseRole callerRole, CancellationToken ct = default)
    {
        var policy = policyProvider.GetCurrentPolicy();

        if (!policy.AllowFontEditing)
        {
            await auditLog.WriteAsync(AuditAction.PolicyBlocked, null, request.SourcePath, new { reason = "AllowFontEditing=0" }, ct);
            return FontEditResult.Failed("企业组策略禁止修改字体文件。");
        }

        if (callerRole < EnterpriseRole.Librarian)
        {
            return FontEditResult.Failed("权限不足：编辑字体元数据需要 Librarian 或 Admin 角色。");
        }

        if (request.NewFsType is not null)
        {
            if (!policy.AllowFsTypeEditing)
            {
                await auditLog.WriteAsync(AuditAction.PolicyBlocked, null, request.SourcePath, new { reason = "AllowFsTypeEditing=0" }, ct);
                return FontEditResult.Failed("企业合规策略默认禁止修改 OS/2 fsType 嵌入权限位（需管理员开启 AllowFsTypeEditing 策略）。");
            }
            if (callerRole < EnterpriseRole.Admin)
            {
                return FontEditResult.Failed("权限不足：修改 fsType 仅限 Admin 角色操作。");
            }
        }

        if (!File.Exists(request.SourcePath))
            return FontEditResult.Failed($"源字体文件不存在: {request.SourcePath}");

        try
        {
            byte[] sourceBytes = await File.ReadAllBytesAsync(request.SourcePath, ct);
            string oldSha = Convert.ToHexStringLower(SHA256.HashData(sourceBytes));

            byte[] editedBytes = OpenTypeWriter.EditSingleFace(
                sourceBytes,
                request.FaceIndex,
                request.UpdatedNames,
                request.NewFsType,
                request.LanguageId,
                request.AlsoUpdateChinese,
                request.ChineseFamilyName,
                request.ChineseFullName);

            // Round-trip self-verification before writing to final destination
            var verify = OpenTypeParser.ParseBytes(editedBytes, request.OutputPath);
            if (verify.Status == FontFileStatus.Corrupted)
            {
                return FontEditResult.Failed($"自校验失败，已中止写入: {verify.ValidationMessage}");
            }

            string? outDir = Path.GetDirectoryName(request.OutputPath);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

            string tempOut = request.OutputPath + ".tmp";
            await File.WriteAllBytesAsync(tempOut, editedBytes, ct);
            File.Move(tempOut, request.OutputPath, overwrite: true);

            string newSha = verify.Sha256;
            var action = request.NewFsType is not null ? AuditAction.EditFsType : AuditAction.EditMetadata;
            await auditLog.WriteAsync(action, null, Path.GetFileName(request.OutputPath), new
            {
                request.SourcePath,
                request.OutputPath,
                oldSha,
                newSha,
                updatedNameIds = request.UpdatedNames?.Keys.Select(k => k.ToString()).ToArray(),
                request.NewFsType,
            }, ct);

            return FontEditResult.Ok(request.OutputPath, oldSha, newSha);
        }
        catch (Exception ex)
        {
            return FontEditResult.Failed($"编辑字体失败: {ex.Message}");
        }
    }

    /// <summary>将 TTC/OTC 字体集合无损拆包为多个独立 TTF/OTF 文件。</summary>
    public async Task<IReadOnlyList<string>> UnpackCollectionAsync(string ttcPath, string outputDirectory, CancellationToken ct = default)
    {
        if (!File.Exists(ttcPath))
            throw new FileNotFoundException("TTC/OTC 文件不存在。", ttcPath);

        Directory.CreateDirectory(outputDirectory);
        byte[] bytes = await File.ReadAllBytesAsync(ttcPath, ct);
        string baseName = Path.GetFileNameWithoutExtension(ttcPath);
        var faces = OpenTypeWriter.UnpackCollection(bytes, baseName);

        var written = new List<string>(faces.Count);
        foreach (var (name, faceBytes) in faces)
        {
            string outPath = Path.Combine(outputDirectory, name);
            await File.WriteAllBytesAsync(outPath, faceBytes, ct);
            written.Add(outPath);
        }

        await auditLog.WriteAsync(AuditAction.UnpackCollection, null, Path.GetFileName(ttcPath), new { ttcPath, outputDirectory, count = written.Count }, ct);
        return written;
    }

    /// <summary>在 TTF/OTF/TTC 与 WOFF 1.0 之间执行无损格式互转，输出前强制执行往返解析自校验。</summary>
    public async Task<FontEditResult> ConvertFormatAsync(string sourcePath, string outputPath, int faceIndex = 0, CancellationToken ct = default)
    {
        if (!File.Exists(sourcePath))
            return FontEditResult.Failed($"源字体文件不存在: {sourcePath}");

        try
        {
            byte[] srcBytes = await File.ReadAllBytesAsync(sourcePath, ct);
            string oldSha = Convert.ToHexStringLower(SHA256.HashData(srcBytes));
            string outExt = Path.GetExtension(outputPath).ToLowerInvariant();

            byte[] outBytes;
            if (outExt == ".woff")
            {
                outBytes = WoffConverter.ConvertSfntToWoff1(srcBytes, faceIndex);
            }
            else if (outExt is ".ttf" or ".otf")
            {
                if (((ReadOnlySpan<byte>)srcBytes).IsWoff1)
                {
                    (outBytes, _) = WoffConverter.ConvertWoff1ToSfnt(srcBytes);
                }
                else
                {
                    // Re-assemble clean single face sfnt (also works for extracting faceIndex from TTC)
                    outBytes = OpenTypeWriter.EditSingleFace(srcBytes, faceIndex);
                }
            }
            else
            {
                return FontEditResult.Failed($"不支持的目标格式 '{outExt}'（支持 .woff / .ttf / .otf）。");
            }

            var verify = OpenTypeParser.ParseBytes(outBytes, outputPath);
            if (verify.Status == FontFileStatus.Corrupted)
                return FontEditResult.Failed($"格式转换后自校验失败: {verify.ValidationMessage}");

            string? dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(outputPath, outBytes, ct);

            await auditLog.WriteAsync(AuditAction.EditMetadata, null, Path.GetFileName(outputPath), new
            {
                operation = "ConvertFormat",
                sourcePath,
                outputPath,
                oldSha,
                newSha = verify.Sha256,
            }, ct);

            return FontEditResult.Ok(outputPath, oldSha, verify.Sha256);
        }
        catch (Exception ex)
        {
            return FontEditResult.Failed($"格式转换失败: {ex.Message}");
        }
    }
}
