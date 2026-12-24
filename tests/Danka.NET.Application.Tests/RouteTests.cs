using Danka.NET.Application;
using Zendiator;

namespace Danka.NET.Tests;

public sealed class RouteTests
{
    [Fact]
    public void EveryCommandAndQueryHasATypedDispatchRoute()
    {
        var requests = typeof(ApplicationServices).Assembly.GetExportedTypes()
            .Where(type => type.GetInterfaces().Any(i => i == typeof(ICommand) ||
                i.IsGenericType && (i.GetGenericTypeDefinition() == typeof(ICommand<>) ||
                                    i.GetGenericTypeDefinition() == typeof(IQuery<>))));
        var routes = typeof(IZendiator).GetMethods().Where(method => method.Name == nameof(IZendiator.SendAsync))
            .Select(method => method.GetParameters()[0].ParameterType);
        Assert.Equal(requests.OrderBy(type => type.FullName), routes.OrderBy(type => type.FullName));
    }
}
