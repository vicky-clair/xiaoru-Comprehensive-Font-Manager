using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;
using ZhiTi.Ipc;
using ZhiTi.OpenType;
using ZhiTi.Platform;

namespace ZhiTi.Application.Services;

/// <summary>
/// Windows 字体安装与激活服务：
/// 严格区分会话级临时激活（AddFontResourceEx，带引用防重）、当前用户免管理员安装（HKCU）与系统级提权安装（HKLM 经 Broker），
/// 并统一执行企业组策略校验、禁用厂商拦截、完整性预校验与审计记录。
/// </summary>
public sealed class FontInstallService(
    IElevatedBrokerClient broker,
    IPolicyProvider policyProvider,
    IFontRepository repository,
    IAuditLog auditLog) : IFontInstallService
{
    private readonly ConcurrentDictionary<string, int> _sessionActivationCounts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>执行策略与完整性校验后安装字体（用户级直接写入 HKCU，系统级经独立 UAC 提权代理写入 HKLM）。</summary>
    public async Task<InstallResult> InstallAsync(
        string filePath,
        string registryValueName,
        InstallScope scope,
        bool overwrite = false,
        CancellationToken ct = default)
    {
        var policy = policyProvider.GetCurrentPolicy();

        if (scope == InstallScope.CurrentUser && !policy.AllowUserInstall)
        {
            await auditLog.WriteAsync(AuditAction.PolicyBlocked, null, filePath, new { reason = "AllowUserInstall=0" }, ct);
            return InstallResult.Failed("企业组策略禁止当前用户级字体安装。");
        }

        if (scope == InstallScope.AllUsers && !policy.AllowSystemInstall)
        {
            await auditLog.WriteAsync(AuditAction.PolicyBlocked, null, filePath, new { reason = "AllowSystemInstall=0" }, ct);
            return InstallResult.Failed("企业组策略禁止系统级字体安装。");
        }

        // Pre-install integrity and vendor compliance check
        if (!File.Exists(filePath))
            return InstallResult.Failed($"字体文件不存在: {filePath}");

        var parsed = OpenTypeParser.ParseFile(filePath);
        if (parsed.Status == FontFileStatus.Corrupted)
            return InstallResult.Failed($"安全校验拦截：无法安装已损坏的字体文件 ({parsed.ValidationMessage})。");

        if (policy.BlockedVendors is { Count: > 0 })
        {
            foreach (var face in parsed.Faces)
            {
                bool blocked = policy.BlockedVendors.Any(v =>
                    !string.IsNullOrWhiteSpace(v) &&
                    (face.Record.VendorId.Equals(v, StringComparison.OrdinalIgnoreCase) ||
                     face.Record.VendorName.Contains(v, StringComparison.OrdinalIgnoreCase)));
                if (blocked)
                {
                    await auditLog.WriteAsync(AuditAction.PolicyBlocked, null, face.Record.DisplayName,
                        new { reason = "BlockedVendor", vendor = face.Record.VendorName }, ct);
                    return InstallResult.Failed($"企业策略禁止安装厂商 '{face.Record.VendorName}' 的字体。");
                }
            }
        }

        string effectiveRegName = string.IsNullOrWhiteSpace(registryValueName)
            ? (parsed.Faces.Count > 0 ? parsed.Faces[0].Record.RegistryValueName : null) ?? Path.GetFileNameWithoutExtension(filePath)
            : registryValueName;

        InstallResult result = scope == InstallScope.AllUsers
            ? await broker.InstallSystemFontAsync(filePath, effectiveRegName, overwrite, ct)
            : await WindowsFontRegistry.InstallToHiveAsync(filePath, effectiveRegName, InstallScope.CurrentUser, overwrite, ct: ct);

        if (result.IsSuccess)
        {
            await auditLog.WriteAsync(AuditAction.Install, null, effectiveRegName, new { filePath, scope = scope.ToString(), result.InstalledPath }, ct);
            await repository.SyncInstalledStatesAsync(WindowsFontRegistry.EnumerateInstalledFonts(), ct);
        }

        return result;
    }

    /// <summary>卸载指定范围的已安装字体并同步数据库与审计日志。</summary>
    public async Task<InstallResult> UninstallAsync(
        string installedPath,
        string registryValueName,
        InstallScope scope,
        CancellationToken ct = default)
    {
        var result = scope == InstallScope.AllUsers
            ? await broker.UninstallSystemFontAsync(installedPath, registryValueName, ct)
            : WindowsFontRegistry.UninstallFromHive(installedPath, registryValueName, InstallScope.CurrentUser);

        if (result.IsSuccess)
        {
            await auditLog.WriteAsync(AuditAction.Uninstall, null, registryValueName, new { installedPath, scope = scope.ToString(), result.PendingReboot }, ct);
            await repository.SyncInstalledStatesAsync(WindowsFontRegistry.EnumerateInstalledFonts(), ct);
        }

        return result;
    }

    /// <summary>通过 GDI AddFontResourceEx 执行会话级临时激活（不复制文件进系统目录，重启/注销后自动释放）。</summary>
    public async Task<ActivationResult> ActivateAsync(string filePath, long? faceId = null, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
            return ActivationResult.Failed($"文件不存在: {filePath}");

        if (_sessionActivationCounts.TryGetValue(filePath, out int existing) && existing > 0)
            return ActivationResult.Ok(existing);

        int added = NativeMethods.AddFontResourceEx(filePath, 0, 0);
        if (added <= 0)
        {
            int err = Marshal.GetLastPInvokeError();
            string hint = policyProvider.IsUntrustedFontBlockingEnabled()
                ? "检测到 Windows 已启用“不受信任字体阻止”策略，仅允许加载系统目录内的字体。"
                : $"AddFontResourceEx 失败 (Win32 Error {err})。";
            return ActivationResult.Failed(hint);
        }

        _sessionActivationCounts[filePath] = added;
        NativeMethods.BroadcastFontChange();

        if (faceId is { } id)
            await repository.UpdateActivationStateAsync(id, ActivationState.SessionActivated, InstallScope.None, null, ct);

        await auditLog.WriteAsync(AuditAction.Activate, faceId, Path.GetFileName(filePath), new { filePath, added }, ct);
        return ActivationResult.Ok(added);
    }

    /// <summary>通过 GDI RemoveFontResourceEx 停用当前会话临时激活的字体并广播 WM_FONTCHANGE。</summary>
    public async Task<ActivationResult> DeactivateAsync(string filePath, long? faceId = null, CancellationToken ct = default)
    {
        bool ok = NativeMethods.RemoveFontResourceEx(filePath, 0, 0);
        _sessionActivationCounts.TryRemove(filePath, out _);

        if (ok)
        {
            NativeMethods.BroadcastFontChange();
            if (faceId is { } id)
                await repository.UpdateActivationStateAsync(id, ActivationState.Inactive, InstallScope.None, null, ct);
            await auditLog.WriteAsync(AuditAction.Deactivate, faceId, Path.GetFileName(filePath), new { filePath }, ct);
            return ActivationResult.Ok(0);
        }

        return ActivationResult.Failed("停用失败：该字体当前未处于会话激活状态。");
    }

    public IReadOnlyDictionary<string, (InstallScope Scope, string RegistryName)> EnumerateInstalledFonts() =>
        WindowsFontRegistry.EnumerateInstalledFonts();

    public bool IsSessionActivated(string filePath) =>
        _sessionActivationCounts.TryGetValue(filePath, out int c) && c > 0;
}
