using Jailoo.Application.Pricing;
using Microsoft.Extensions.DependencyInjection;

namespace Jailoo.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton<PricingService>();
        return services;
    }
}
