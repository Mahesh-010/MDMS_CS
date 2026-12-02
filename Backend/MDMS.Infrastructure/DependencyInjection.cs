
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MDMS.Infrastructure.Data;

namespace MDMS.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<MDMSDbContext>(options =>
            options.UseNpgsql(
                configuration.GetConnectionString("MDMSConnection")
            ));

        return services;
    }
}
