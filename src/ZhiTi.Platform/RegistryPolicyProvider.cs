using Microsoft.Win32;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;

namespace ZhiTi.Platform;

/// <summary>
/// 从 Windows 注册表读取本地/域控组策略（HKLM 优先，HKCU 回退），并检测系统级“不受信任字体阻止”缓解策略。
/// </summary>
public sealed class RegistryPolicyProvider : IPolicyProvider
{
    public const string PolicySubKey = @"SOFTWARE\Policies\ZhiTi\FontManager";
    private const string KernelMitigationKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Kernel";

    public EnterprisePolicy GetCurrentPolicy()
    {
        using var machineKey = TryOpen(Registry.LocalMachine, PolicySubKey);
        using var userKey = TryOpen(Registry.CurrentUser, PolicySubKey);

        bool ReadBool(string name, bool def)
        {
            object? val = machineKey?.GetValue(name) ?? userKey?.GetValue(name);
            return val is int i ? i != 0 : def;
        }

        int ReadInt(string name, int def)
        {
            object? val = machineKey?.GetValue(name) ?? userKey?.GetValue(name);
            return val is int i ? i : def;
        }

        IReadOnlyList<string>? ReadMulti(string name) =>
            (machineKey?.GetValue(name) ?? userKey?.GetValue(name)) as string[];

        var roleVal = ReadInt("DefaultRole", (int)EnterpriseRole.Admin);
        var role = Enum.IsDefined(typeof(EnterpriseRole), roleVal) ? (EnterpriseRole)roleVal : EnterpriseRole.Admin;

        return new EnterprisePolicy(
            AllowSystemInstall: ReadBool("AllowSystemInstall", true),
            AllowUserInstall: ReadBool("AllowUserInstall", true),
            AllowFontEditing: ReadBool("AllowFontEditing", true),
            AllowFsTypeEditing: ReadBool("AllowFsTypeEditing", false),
            AllowedSources: ReadMulti("AllowedSources"),
            BlockedVendors: ReadMulti("BlockedVendors"),
            DefaultRole: role);
    }

    /// <summary>
    /// 检测 Windows 是否启用了“不受信任字体阻止（Untrusted Font Blocking）”策略（MitigationOptions 第 48 位）。
    /// 若已启用，GDI 会拒绝加载 %WINDIR%\Fonts 之外的字体，导致临时激活失败。
    /// </summary>
    public bool IsUntrustedFontBlockingEnabled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(KernelMitigationKey, writable: false);
            if (key?.GetValue("MitigationOptions") is long val)
            {
                // 0x1000000000000 = block untrusted fonts
                return (val & 0x0001_0000_0000_0000L) != 0;
            }
        }
        catch { }
        return false;
    }

    private static RegistryKey? TryOpen(RegistryKey hive, string subKey)
    {
        try { return hive.OpenSubKey(subKey, writable: false); }
        catch { return null; }
    }
}
