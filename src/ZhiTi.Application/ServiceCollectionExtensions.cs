using Microsoft.Extensions.DependencyInjection;
using ZhiTi.Application.Services;
using ZhiTi.Core.Interfaces;
using ZhiTi.Data;
using ZhiTi.Ipc;
using ZhiTi.Platform;

namespace ZhiTi.Application;

public static class ServiceCollectionExtensions
{
    public static string GetDefaultAppDataDirectory()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ZhiTiFontManager");
        Directory.CreateDirectory(dir);
        return dir;
    }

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
