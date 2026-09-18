using Microsoft.Extensions.DependencyInjection;
using Zendiator.DependencyInjection;

namespace Danka.Application;

public static class ApplicationServices
{
    public static IServiceCollection AddDankaApplication(this IServiceCollection services)
    {
        services.AddZendiator(static configuration =>
        {
            configuration.Namespace = "Danka.Application.Generated";
            configuration.RegisterServicesFromAssemblyContaining<GetWorkspaceStatusHandler>();
        });
        return services;
    }
}
