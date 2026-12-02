using MDMS.Application.Abstractions;
using MDMS.Infrastructure.Data;
using MDMS.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MDMS.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddMdmsInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("MDMS")
            ?? throw new InvalidOperationException(
                "Set ConnectionStrings:MDMS to the Neon PostgreSQL connection string.");

        services.AddDbContext<MdmsDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<IUserRepository, UserRepository>();

        return services;
    }
}
