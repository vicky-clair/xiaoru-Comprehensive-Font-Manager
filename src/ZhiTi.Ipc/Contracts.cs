using ZhiTi.Core.Models;

namespace ZhiTi.Ipc;

/// <summary>提权助手进程（ZhiTi.Broker）对外暴露的最小化 JSON-RPC 契约。</summary>
public interface IFontBroker
{
    /// <summary>校验并安装字体至系统目录（%WINDIR%\Fonts + HKLM）。</summary>
    Task<InstallResult> InstallSystemFontAsync(string sourcePath, string registryValueName, bool overwrite, CancellationToken ct = default);
    /// <summary>从系统目录卸载指定字体（被占用时安排重启后删除）。</summary>
    Task<InstallResult> UninstallSystemFontAsync(string installedPath, string registryValueName, CancellationToken ct = default);
    /// <summary>探活检查。</summary>
    Task<bool> PingAsync(CancellationToken ct = default);
}

/// <summary>主程序侧调用提权助手的客户端抽象。</summary>
public interface IElevatedBrokerClient : IAsyncDisposable
{
    Task<InstallResult> InstallSystemFontAsync(string sourcePath, string registryValueName, bool overwrite, CancellationToken ct = default);
    Task<InstallResult> UninstallSystemFontAsync(string installedPath, string registryValueName, CancellationToken ct = default);
}

/// <summary>隔离解析进程（ZhiTi.Scanner）返回的序列化字体元数据。</summary>
public sealed record ScannedFontDto(
    string FilePath,
    string Sha256,
    long FileSize,
    DateTimeOffset LastWriteTimeUtc,
    FontFormat Format,
    FontFileStatus Status,
    string? ValidationMessage,
    IReadOnlyList<FontFaceRecord> Faces);

/// <summary>隔离解析进程对外暴露的 JSON-RPC 契约。</summary>
public interface IFontScanner
{
    /// <summary>在独立子进程中解析不受信任的字体文件。</summary>
    Task<ScannedFontDto> ParseFontFileAsync(string filePath, CancellationToken ct = default);
}
