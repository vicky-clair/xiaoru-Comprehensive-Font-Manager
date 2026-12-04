using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using Microsoft.Extensions.Logging;
using StreamJsonRpc;
using ZhiTi.Core.Models;
using ZhiTi.Ipc;

namespace ZhiTi.Platform;

/// <summary>
/// 提权助手客户端：当标准用户请求系统级（所有用户）字体安装/卸载时，按需通过 UAC 拉起 ZhiTi.Broker.exe 并经命名管道 JSON-RPC 通信。
/// </summary>
public sealed class ElevatedBrokerClient(ILogger<ElevatedBrokerClient> logger) : IElevatedBrokerClient
{
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private NamedPipeClientStream? _pipe;
    private JsonRpc? _rpc;
    private IFontBroker? _proxy;

    public static bool IsCurrentProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public async Task<InstallResult> InstallSystemFontAsync(string sourcePath, string registryValueName, bool overwrite, CancellationToken ct = default)
    {
        if (IsCurrentProcessElevated())
        {
            return await WindowsFontRegistry.InstallToHiveAsync(sourcePath, registryValueName, InstallScope.AllUsers, overwrite, ct: ct);
        }

        try
        {
            var proxy = await EnsureConnectedAsync(ct);
            return await proxy.InstallSystemFontAsync(sourcePath, registryValueName, overwrite, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Elevated broker failed to install system font {Path}", sourcePath);
            return InstallResult.Failed($"提权安装失败（可能已取消 UAC 授权）: {ex.Message}");
        }
    }

    public async Task<InstallResult> UninstallSystemFontAsync(string installedPath, string registryValueName, CancellationToken ct = default)
    {
        if (IsCurrentProcessElevated())
        {
            return WindowsFontRegistry.UninstallFromHive(installedPath, registryValueName, InstallScope.AllUsers);
        }

        try
        {
            var proxy = await EnsureConnectedAsync(ct);
            return await proxy.UninstallSystemFontAsync(installedPath, registryValueName, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Elevated broker failed to uninstall system font {Path}", installedPath);
            return InstallResult.Failed($"提权卸载失败（可能已取消 UAC 授权）: {ex.Message}");
        }
    }

    private async Task<IFontBroker> EnsureConnectedAsync(CancellationToken ct)
    {
        if (_proxy is not null && _pipe is { IsConnected: true }) return _proxy;

        await _connectLock.WaitAsync(ct);
        try
        {
            if (_proxy is not null && _pipe is { IsConnected: true }) return _proxy;

            string brokerExe = FindBrokerExecutable();
            string pipeName = $"ZhiTi.Broker.{Environment.ProcessId}.{Guid.NewGuid():N}";

            var psi = new ProcessStartInfo
            {
                FileName = brokerExe,
                Arguments = $"--pipe \"{pipeName}\" --parent {Environment.ProcessId}",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            Process.Start(psi);

            var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(TimeSpan.FromSeconds(30), ct);

            _pipe = client;
            _rpc = JsonRpc.Attach(client);
            _proxy = _rpc.Attach<IFontBroker>();
            return _proxy;
        }
        finally
        {
            _connectLock.Release();
        }
    }

    private static string FindBrokerExecutable()
    {
        string local = Path.Combine(AppContext.BaseDirectory, "ZhiTi.Broker.exe");
        if (File.Exists(local)) return local;

        // Dev fallback: sibling project build output
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 6 && dir is not null; i++)
        {
            string candidate = Path.Combine(dir, "ZhiTi.Broker", "bin", "Debug", "net10.0-windows10.0.26100.0", "ZhiTi.Broker.exe");
            if (File.Exists(candidate)) return candidate;
            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new FileNotFoundException("找不到提权助手进程 ZhiTi.Broker.exe。", local);
    }

    public ValueTask DisposeAsync()
    {
        _rpc?.Dispose();
        _pipe?.Dispose();
        _connectLock.Dispose();
        return ValueTask.CompletedTask;
    }
}
