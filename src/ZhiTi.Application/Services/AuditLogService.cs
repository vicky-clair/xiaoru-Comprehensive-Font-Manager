using System.Text.Json;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;

namespace ZhiTi.Application.Services;

/// <summary>
/// 本地安全审计日志服务：记录字体扫描、安装、卸载、激活、编辑、格式转换、授权更新与组策略拦截事件。
/// </summary>
public sealed class AuditLogService(IFontRepository repository) : IAuditLog
{
    public Task WriteAsync(AuditAction action, long? faceId, string targetName, object? detail = null, CancellationToken ct = default)
    {
        var entry = new AuditLogEntry(
            Id: 0,
            TimestampUtc: DateTimeOffset.UtcNow,
            UserName: $"{Environment.UserDomainName}\\{Environment.UserName}",
            MachineName: Environment.MachineName,
            Action: action,
            FaceId: faceId,
            TargetName: targetName,
            DetailJson: detail is null ? "{}" : JsonSerializer.Serialize(detail));

        return repository.WriteAuditAsync(entry, ct);
    }

    public Task<IReadOnlyList<AuditLogEntry>> GetRecentAsync(int take = 200, CancellationToken ct = default) =>
        repository.GetAuditLogsAsync(take, ct);
}
