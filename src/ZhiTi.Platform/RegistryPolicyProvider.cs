using Microsoft.Win32;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;

namespace ZhiTi.Platform;

/// <summary>
/// 从 Windows 注册表读取企业组策略并检测系统级“不受信任字体阻止”缓解策略。
/// 安全加固：所有安全敏感策略（AllowSystemInstall / AllowFontEditing / AllowFsTypeEditing / BlockedVendors / DefaultRole）
/// 严格只从 HKLM 读取，禁止普通用户通过写入 HKCU 绕过企业安全控制。
/// </summary>
public sealed class RegistryPolicyProvider : IPolicyProvider
{
    public const string PolicySubKey = @"SOFTWARE\Policies\ZhiTi\FontManager";
    private const string KernelMitigationKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Kernel";
    private const ulong BlockUntrustedFontsMask = 0x0001_0000_0000_0000UL;

    public EnterprisePolicy GetCurrentPolicy()
    {
        using var machineKey = TryOpen(Registry.LocalMachine, PolicySubKey);
        bool hasMachinePolicy = machineKey is not null && machineKey.ValueCount > 0;

        bool ReadMachineBool(string name, bool def)
        {
            object? val = machineKey?.GetValue(name);
            return val is int i ? i != 0 : def;
        }

        int ReadMachineInt(string name, int def)
        {
            object? val = machineKey?.GetValue(name);
            return val is int i ? i : def;
        }

        IReadOnlyList<string>? ReadMachineMulti(string name) =>
            machineKey?.GetValue(name) as string[];

        // 若存在 HKLM 企业策略但未显式指定 DefaultRole，则默认为 Designer（最小权限）；无企业策略的单机模式默认 Admin
        var defaultFallbackRole = hasMachinePolicy ? EnterpriseRole.Designer : EnterpriseRole.Admin;
        var roleVal = ReadMachineInt("DefaultRole", (int)defaultFallbackRole);
        var role = Enum.IsDefined(typeof(EnterpriseRole), roleVal) ? (EnterpriseRole)roleVal : defaultFallbackRole;

        return new EnterprisePolicy(
            AllowSystemInstall: ReadMachineBool("AllowSystemInstall", true),
            AllowUserInstall: ReadMachineBool("AllowUserInstall", true),
            AllowFontEditing: ReadMachineBool("AllowFontEditing", true),
            AllowFsTypeEditing: ReadMachineBool("AllowFsTypeEditing", false),
            AllowedSources: ReadMachineMulti("AllowedSources"),
            BlockedVendors: ReadMachineMulti("BlockedVendors"),
            DefaultRole: role,
            PolicySource: hasMachinePolicy ? "HKLM 域控/本机企业组策略" : "默认单机配置（未部署 HKLM 组策略）");
    }

    /// <summary>
    /// 检测 Windows 是否启用了“不受信任字体阻止（Untrusted Font Blocking）”策略。
    /// 兼容 REG_BINARY（byte[]）与 REG_QWORD（long/ulong）两种注册表存储格式。
    /// </summary>
    public bool IsUntrustedFontBlockingEnabled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(KernelMitigationKey, writable: false);
            return ParseUntrustedFontBlockingFlag(key?.GetValue("MitigationOptions"));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>解析 Kernel\MitigationOptions 注册表值，判断是否启用了不受信任字体阻止位（bit 48）。</summary>
    public static bool ParseUntrustedFontBlockingFlag(object? rawValue) => rawValue switch
    {
        byte[] bytes when bytes.Length >= 8 => (BitConverter.ToUInt64(bytes, 0) & BlockUntrustedFontsMask) != 0,
        long l => ((ulong)l & BlockUntrustedFontsMask) != 0,
        ulong u => (u & BlockUntrustedFontsMask) != 0,
        _ => false,
    };

    private static RegistryKey? TryOpen(RegistryKey hive, string subKey)
    {
        try { return hive.OpenSubKey(subKey, writable: false); }
        catch { return null; }
    }
}
