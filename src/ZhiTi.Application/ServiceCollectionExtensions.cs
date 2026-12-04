using Microsoft.Extensions.DependencyInjection;
using ZhiTi.Application.Services;
using ZhiTi.Core.Interfaces;
using ZhiTi.Data;
using ZhiTi.Ipc;
using ZhiTi.Platform;

namespace ZhiTi.Application;

/// <summary>
/// 依赖注入扩展：集中注册 Xiaoru Comprehensive Font Manager 的本地仓储、安全策略、隔离解析器、提权代理、托管库及业务服务。
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>获取并确保本地应用数据目录存在（%LOCALAPPDATA%\ZhiTiFontManager）。</summary>
    public static string GetDefaultAppDataDirectory()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ZhiTiFontManager");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>向 DI 容器注册核心服务（GUI 主程序与 CLI 命令行工具共用）。</summary>
    public static IServiceCollection AddZhiTiCoreServices(
        this IServiceCollection services,
        string? databasePath = null,
        string? vaultDirectory = null)
    {
        string appData = GetDefaultAppDataDirectory();
        string dbPath = databasePath ?? Path.Combine(appData, "zhiti.db");
        string vaultDir = vaultDirectory ?? Path.Combine(appData, "Vault");

        services.AddSingleton<IFontRepository>(_ => new SqliteFontRepository(dbPath));
        services.AddSingleton<IPolicyProvider, RegistryPolicyProvider>();
        services.AddSingleton<IElevatedBrokerClient, ElevatedBrokerClient>();
        services.AddSingleton<IIsolatedScannerClient, IsolatedScannerClient>();
        services.AddSingleton<IAuditLog, AuditLogService>();
        services.AddSingleton<IVaultService>(sp => new VaultService(vaultDir, sp.GetRequiredService<IAuditLog>()));
        services.AddSingleton<IFontInstallService, FontInstallService>();
        services.AddSingleton<IFontScanService, FontScanService>();
        services.AddSingleton<IFontEditService, FontEditService>();
        services.AddSingleton<ISpecimenExportService, SpecimenExportService>();
        services.AddSingleton<IDocumentFontAnalyzer, DocumentFontAnalyzer>();
        services.AddSingleton<FontWatcherService>();

        return services;
    }
}
