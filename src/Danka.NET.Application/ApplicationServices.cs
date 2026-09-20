using Microsoft.Extensions.DependencyInjection;
using Zendiator.DependencyInjection;

namespace Danka.NET.Application;

public static class ApplicationServices
{
    public static IServiceCollection AddDankaApplication(this IServiceCollection services)
    {
        services.AddZendiator(static configuration =>
        {
            configuration.Namespace = "Danka.NET.Application.Generated";
            configuration.RegisterServicesFromAssemblyContaining<Storage.OpenWorkspaceHandler>();
        });
        return services;
    }
}
