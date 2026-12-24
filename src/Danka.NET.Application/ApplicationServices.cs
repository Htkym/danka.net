using Microsoft.Extensions.DependencyInjection;
using Zendiator;

namespace Danka.NET.Application;

public static class ApplicationServices
{
    public static IServiceCollection AddDankaApplication(this IServiceCollection services)
    {
        services.AddZendiator();
        return services;
    }
}
