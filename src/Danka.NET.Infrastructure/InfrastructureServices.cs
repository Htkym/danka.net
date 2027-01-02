using Danka.NET.Application.Ledger;
using Danka.NET.Application.Security;
using Danka.NET.Application.Storage;
using Danka.NET.Infrastructure.Security;
using Danka.NET.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Danka.NET.Infrastructure;

public static class InfrastructureServices
{
    public static IServiceCollection AddDankaLocalWorkspace(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<PasswordCredentials>();
        services.AddSingleton<IPasswordCredentials>(provider => provider.GetRequiredService<PasswordCredentials>());
        services.AddSingleton<WorkspaceBootstrap>();
        services.AddSingleton<LocalWorkspaceManager>();
        services.AddSingleton<IWorkspaceLifecycle>(provider => provider.GetRequiredService<LocalWorkspaceManager>());
        services.AddSingleton<IWorkspaceTransactionFactory>(provider => provider.GetRequiredService<LocalWorkspaceManager>());
        services.AddSingleton<IAuthenticationGateway>(provider => provider.GetRequiredService<LocalWorkspaceManager>());
        services.AddSingleton<IAssetStore>(provider => provider.GetRequiredService<LocalWorkspaceManager>());
        services.AddSingleton<AuthenticationSession>();
        services.AddSingleton<IAuthenticationSession>(provider => provider.GetRequiredService<AuthenticationSession>());
        services.AddTransient<HouseholdService>();
        services.AddTransient<Danka.NET.Application.Import.CsvImportService>();
        services.AddTransient<PersonService>();
        services.AddTransient<Danka.NET.Application.Genealogy.GenealogyService>();
        services.AddTransient<DeceasedService>();
        services.AddTransient<Danka.NET.Application.Burial.BurialService>();
        services.AddTransient<Danka.NET.Application.Memorial.MemorialService>();
        services.AddTransient<Danka.NET.Application.Export.MemorialCsvService>();
        services.AddTransient<Danka.NET.Application.Tables.TableExportService>();
        services.AddTransient<Danka.NET.Application.Export.ReportPdfService>();
        services.AddSingleton<Danka.NET.Application.Export.IReportPdfRenderer, Danka.NET.Infrastructure.Pdf.ReportPdfRenderer>();
        services.AddTransient<Danka.NET.Application.Maps.MapService>();
        services.AddTransient<Danka.NET.Application.Assets.MapImageService>();
        services.AddSingleton<IOutputFileStore, OutputFileStore>();
        services.AddTransient<IWorkspaceArchiveWriter, WorkspaceArchiveWriter>();
        services.AddSingleton<WorkspaceProtectionService>();
        services.AddTransient<Danka.NET.Application.Settings.DirectorySettingsService>();
        services.AddTransient<AdminSecurityService>();
        services.AddSingleton<Danka.NET.Application.Maps.IGuidePdfRenderer, Danka.NET.Infrastructure.Pdf.GuidePdfRenderer>();
        services.AddTransient<Danka.NET.Application.Maps.VisitorGuideService>();
        return services;
    }
}
