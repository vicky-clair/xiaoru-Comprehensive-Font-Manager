using Microsoft.Win32;
using ZhiTi.Core.Models;

namespace ZhiTi.Platform;

/// <summary>
/// Windows 字体注册表与字体目录管理器：
/// 负责枚举 HKLM/HKCU 已安装字体，并安全执行用户级/系统级安装、卸载、符号链接拦截、失败回滚与重启延迟删除。
/// </summary>
public static class WindowsFontRegistry
{
    public const string FontsRegistrySubKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts";

    public static string SystemFontsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");

    public static string UserFontsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");

    /// <summary>枚举 HKLM 与 HKCU 字体注册表中的全部已安装字体（路径不区分大小写映射）。</summary>
    public static IReadOnlyDictionary<string, (InstallScope Scope, string RegistryName)> EnumerateInstalledFonts()
    {
        var map = new Dictionary<string, (InstallScope, string)>(StringComparer.OrdinalIgnoreCase);

        ReadHive(Registry.LocalMachine, SystemFontsDirectory, InstallScope.AllUsers, map);
        ReadHive(Registry.CurrentUser, UserFontsDirectory, InstallScope.CurrentUser, map);

        return map;
    }

    private static void ReadHive(
        RegistryKey hive,
        string defaultDir,
        InstallScope scope,
        Dictionary<string, (InstallScope, string)> map)
    {
        try
        {
            using var key = hive.OpenSubKey(FontsRegistrySubKey, writable: false);
            if (key is null) return;

            foreach (string valueName in key.GetValueNames())
            {
                if (key.GetValue(valueName) is not string rawPath || string.IsNullOrWhiteSpace(rawPath))
                    continue;

                string fullPath = Path.IsPathRooted(rawPath)
                    ? rawPath
                    : Path.Combine(defaultDir, rawPath);

                map[fullPath] = (scope, valueName);
            }
        }
        catch
        {
            // Registry access may fail in restricted environments; return whatever is readable.
        }
    }

    /// <summary>将校验通过的字体文件安装到指定范围目录（用户级或系统级），注册表写入失败时自动回滚删除文件。</summary>
    public static async Task<InstallResult> InstallToHiveAsync(
        string sourcePath,
        string registryValueName,
        InstallScope scope,
        bool overwrite,
        string? targetFileName = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(sourcePath))
            return InstallResult.Failed($"源字体文件不存在: {sourcePath}");

        // 禁止安装符号链接或重解析点，防范路径劫持
        var attrs = File.GetAttributes(sourcePath);
        if ((attrs & FileAttributes.ReparsePoint) != 0)
            return InstallResult.Failed("安全策略禁止安装符号链接或重解析点指向的字体文件。");

        string targetDir = scope == InstallScope.AllUsers ? SystemFontsDirectory : UserFontsDirectory;
        Directory.CreateDirectory(targetDir);

        string safeFileName = SanitizeFileName(string.IsNullOrWhiteSpace(targetFileName) ? Path.GetFileName(sourcePath) : targetFileName);
        if (string.IsNullOrWhiteSpace(safeFileName))
            return InstallResult.Failed("目标字体文件名无效。");
        string targetPath = Path.Combine(targetDir, safeFileName);

        if (File.Exists(targetPath) && !overwrite)
            return InstallResult.Conflict(targetPath);

        if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
        {
            await using var src = File.OpenRead(sourcePath);
            await using var dst = File.Create(targetPath);
            await src.CopyToAsync(dst, ct);
        }

        try
        {
            var hive = scope == InstallScope.AllUsers ? Registry.LocalMachine : Registry.CurrentUser;
            using var key = hive.CreateSubKey(FontsRegistrySubKey, writable: true);
            string regData = scope == InstallScope.AllUsers ? safeFileName : targetPath;
            key.SetValue(registryValueName, regData, RegistryValueKind.String);

            _ = NativeMethods.AddFontResourceEx(targetPath, 0, 0);
            NativeMethods.BroadcastFontChange();
            return InstallResult.Success(targetPath);
        }
        catch (Exception ex)
        {
            try { File.Delete(targetPath); } catch { }
            return InstallResult.Failed($"注册字体失败: {ex.Message}");
        }
    }

    /// <summary>从指定范围卸载字体并广播 WM_FONTCHANGE；若文件被其他进程占用则登记系统重启后延迟删除。</summary>
    public static InstallResult UninstallFromHive(string installedPath, string registryValueName, InstallScope scope)
    {
        try
        {
            _ = NativeMethods.RemoveFontResourceEx(installedPath, 0, 0);

            var hive = scope == InstallScope.AllUsers ? Registry.LocalMachine : Registry.CurrentUser;
            using (var key = hive.OpenSubKey(FontsRegistrySubKey, writable: true))
            {
                if (key is not null && !string.IsNullOrWhiteSpace(registryValueName))
                {
                    key.DeleteValue(registryValueName, throwOnMissingValue: false);
                }
            }

            bool deferred = false;
            if (File.Exists(installedPath))
            {
                try
                {
                    File.Delete(installedPath);
                }
                catch (IOException)
                {
                    NativeMethods.MoveFileEx(installedPath, null, NativeMethods.MOVEFILE_DELAY_UNTIL_REBOOT);
                    deferred = true;
                }
                catch (UnauthorizedAccessException)
                {
                    NativeMethods.MoveFileEx(installedPath, null, NativeMethods.MOVEFILE_DELAY_UNTIL_REBOOT);
                    deferred = true;
                }
            }

            NativeMethods.BroadcastFontChange();
            return deferred ? InstallResult.DeferredReboot(installedPath) : InstallResult.Success(installedPath);
        }
        catch (Exception ex)
        {
            return InstallResult.Failed($"卸载字体失败: {ex.Message}");
        }
    }

    /// <summary>净化文件名，去除目录遍历段与 Windows 非法文件名字符。</summary>
    public static string SanitizeFileName(string rawName)
    {
        string nameOnly = Path.GetFileName(rawName.Trim());
        var invalid = Path.GetInvalidFileNameChars();
        return new string(nameOnly.Where(c => !invalid.Contains(c) && c != '\\' && c != '/').ToArray()).Trim();
    }

    /// <summary>
    /// 严格校验目标路径是否位于指定根目录内部（禁止根目录本身、前缀伪造如 Fonts2 以及 .. 路径穿越）。
    /// </summary>
    public static bool IsPathInsideDirectory(string targetPath, string rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || string.IsNullOrWhiteSpace(rootDirectory))
            return false;

        try
        {
            string normalizedRoot = Path.GetFullPath(rootDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string fullTarget = Path.GetFullPath(targetPath);
            return fullTarget.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
