using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using StreamJsonRpc;
using ZhiTi.Core.Models;
using ZhiTi.Ipc;
using ZhiTi.OpenType;
using ZhiTi.Platform;

namespace ZhiTi.Broker;

/// <summary>
/// 提权助手进程（UAC 按需拉起）：仅负责系统级字体目录（%WINDIR%\Fonts）与 HKLM 注册表写入。
/// </summary>
internal sealed class FontBrokerService : IFontBroker
{
    public async Task<InstallResult> InstallSystemFontAsync(string sourcePath, string registryValueName, bool overwrite, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return InstallResult.Failed("源字体文件不存在。");

        // 纵深防御：先复制到临时路径消除 TOCTOU 竞争条件，并重新解析校验字体完整性
        string tempCopy = Path.Combine(Path.GetTempPath(), $"zhiti_broker_{Guid.NewGuid():N}{Path.GetExtension(sourcePath)}");
        try
        {
            File.Copy(sourcePath, tempCopy, overwrite: true);
            var parsed = OpenTypeParser.ParseFile(tempCopy);
            if (parsed.Status == FontFileStatus.Corrupted)
                return InstallResult.Failed($"安全校验拒绝安装损坏的字体文件: {parsed.ValidationMessage}");

            string safeRegName = string.IsNullOrWhiteSpace(registryValueName)
                ? (parsed.Faces.Count > 0 ? parsed.Faces[0].Record.RegistryValueName : null) ?? Path.GetFileNameWithoutExtension(sourcePath)
                : registryValueName;

            string originalFileName = WindowsFontRegistry.SanitizeFileName(Path.GetFileName(sourcePath));
            return await WindowsFontRegistry.InstallToHiveAsync(tempCopy, safeRegName, InstallScope.AllUsers, overwrite, targetFileName: originalFileName, ct: ct);
        }
        catch (Exception ex)
        {
            return InstallResult.Failed($"系统字体安装失败: {ex.Message}");
        }
        finally
        {
            try { if (File.Exists(tempCopy)) File.Delete(tempCopy); } catch { }
        }
    }

    public Task<InstallResult> UninstallSystemFontAsync(string installedPath, string registryValueName, CancellationToken ct = default)
    {
        // Restrict deletions strictly to %WINDIR%\Fonts
        string winFonts = Path.GetFullPath(WindowsFontRegistry.SystemFontsDirectory);
        string fullTarget = Path.GetFullPath(installedPath);
        if (!fullTarget.StartsWith(winFonts, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(InstallResult.Failed("安全校验拒绝：卸载路径不在系统 Fonts 目录内。"));

        return Task.FromResult(WindowsFontRegistry.UninstallFromHive(fullTarget, registryValueName, InstallScope.AllUsers));
    }

    public Task<bool> PingAsync(CancellationToken ct = default) => Task.FromResult(true);
}

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // 加固 DLL 搜索路径，防止提权进程遭遇 DLL 劫持
        _ = NativeMethods.SetDefaultDllDirectories(NativeMethods.LOAD_LIBRARY_SEARCH_SYSTEM32);

        string? pipeName = null;
        int parentPid = -1;

        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--pipe") pipeName = args[i + 1];
            else if (args[i] == "--parent" && int.TryParse(args[i + 1], out int pid)) parentPid = pid;
        }

        if (string.IsNullOrWhiteSpace(pipeName))
        {
            Console.Error.WriteLine("Usage: ZhiTi.Broker --pipe <name> [--parent <pid>]");
            return 2;
        }

        // Restrict pipe ACL to current user + SYSTEM
        var pipeSecurity = new PipeSecurity();
        var currentUser = WindowsIdentity.GetCurrent().User;
        if (currentUser is not null)
        {
            pipeSecurity.AddAccessRule(new PipeAccessRule(currentUser, PipeAccessRights.FullControl, AccessControlType.Allow));
        }
        pipeSecurity.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        if (parentPid > 0)
        {
            _ = WatchParentAsync(parentPid, cts);
        }

        await using var server = NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 0,
            outBufferSize: 0,
            pipeSecurity);

        await server.WaitForConnectionAsync(cts.Token);

        using var rpc = JsonRpc.Attach(server, new FontBrokerService());
        await rpc.Completion.WaitAsync(cts.Token);
        return 0;
    }

    private static async Task WatchParentAsync(int parentPid, CancellationTokenSource cts)
    {
        try
        {
            using var proc = Process.GetProcessById(parentPid);
            await proc.WaitForExitAsync(cts.Token);
            await cts.CancelAsync();
        }
        catch
        {
            await cts.CancelAsync();
        }
    }
}
