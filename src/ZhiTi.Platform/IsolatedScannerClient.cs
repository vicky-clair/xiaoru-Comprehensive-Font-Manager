using System.Diagnostics;
using Microsoft.Extensions.Logging;
using StreamJsonRpc;
using ZhiTi.Core.Models;
using ZhiTi.Ipc;

namespace ZhiTi.Platform;

/// <summary>
/// 隔离解析子进程客户端：按需拉起 ZhiTi.Scanner.exe 并经 stdio JSON-RPC 解析不受信任目录中的字体文件，
/// 若子进程异常退出可自动重启；当 Scanner 可执行文件不存在时返回 null 以回退至托管安全解析器。
/// </summary>
public interface IIsolatedScannerClient : IDisposable
{
    bool IsAvailable { get; }
    Task<ScannedFontDto?> TryParseInSandboxAsync(string filePath, CancellationToken ct = default);
}

public sealed class IsolatedScannerClient(ILogger<IsolatedScannerClient> logger) : IIsolatedScannerClient
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Process? _process;
    private JsonRpc? _rpc;
    private IFontScanner? _proxy;
    private readonly string? _scannerExePath = FindScannerExecutable();

    public bool IsAvailable => _scannerExePath is not null;

    public async Task<ScannedFontDto?> TryParseInSandboxAsync(string filePath, CancellationToken ct = default)
    {
        if (_scannerExePath is null) return null;

        await _lock.WaitAsync(ct);
        try
        {
            var proxy = EnsureStarted();
            if (proxy is null) return null;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));
            return await proxy.ParseFontFileAsync(filePath, timeoutCts.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // 隔离进程崩溃或超时时，绝不回退主进程解析恶意样本，直接重置子进程并标记为损坏以保护主界面
            logger.LogWarning(ex, "Isolated scanner crashed or timed out for {Path}; blocking fallback to protect host.", filePath);
            ResetWorker();
            return CreateQuarantinedCorruptedDto(filePath, $"隔离解析子进程异常终止或超时（已阻止主进程回退以防崩溃）: {ex.Message}");
        }
        finally
        {
            _lock.Release();
        }
    }

    private static ScannedFontDto CreateQuarantinedCorruptedDto(string filePath, string reason)
    {
        var fi = new FileInfo(filePath);
        long size = fi.Exists ? fi.Length : 0;
        DateTimeOffset mtime = fi.Exists ? fi.LastWriteTimeUtc : DateTimeOffset.UtcNow;
        string name = Path.GetFileNameWithoutExtension(filePath);
        var rec = new FontFaceRecord
        {
            FilePath = filePath,
            FileSize = size,
            Format = FontFormat.Unknown,
            FileStatus = FontFileStatus.Corrupted,
            ValidationMessage = reason,
            FamilyName = name,
            EnglishFamilyName = name,
            FullName = name,
            Category = FontCategory.Uncategorized,
            ComplianceRisk = ComplianceRisk.Unknown,
            IndexedAt = DateTimeOffset.UtcNow,
        };
        return new ScannedFontDto(filePath, "", size, mtime, FontFormat.Unknown, FontFileStatus.Corrupted, reason, [rec]);
    }

    private IFontScanner? EnsureStarted()
    {
        if (_proxy is not null && _process is { HasExited: false }) return _proxy;
        ResetWorker();
        if (_scannerExePath is null) return null;

        var psi = new ProcessStartInfo
        {
            FileName = _scannerExePath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };

        _process = Process.Start(psi);
        if (_process is null) return null;

        _rpc = new JsonRpc(_process.StandardInput.BaseStream, _process.StandardOutput.BaseStream);
        _proxy = _rpc.Attach<IFontScanner>();
        _rpc.StartListening();
        return _proxy;
    }

    private void ResetWorker()
    {
        try { _rpc?.Dispose(); } catch { }
        try { if (_process is { HasExited: false }) _process.Kill(entireProcessTree: true); } catch { }
        try { _process?.Dispose(); } catch { }
        _rpc = null;
        _proxy = null;
        _process = null;
    }

    private static string? FindScannerExecutable()
    {
        string local = Path.Combine(AppContext.BaseDirectory, "ZhiTi.Scanner.exe");
        return File.Exists(local) ? local : null;
    }

    public void Dispose()
    {
        ResetWorker();
        _lock.Dispose();
    }
}
