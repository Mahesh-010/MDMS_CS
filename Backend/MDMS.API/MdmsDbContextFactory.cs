using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MDMS.API;

public sealed class MdmsDbContextFactory : IDesignTimeDbContextFactory<MdmsDbContext>
{
    public MdmsDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<Program>(optional: true)
            .AddEnvironmentVariables()
            .Build();
        var connectionString = configuration.GetConnectionString("MDMS")
            ?? throw new InvalidOperationException(
                "Set ConnectionStrings:MDMS through User Secrets or the environment before updating the database.");
        var options = new DbContextOptionsBuilder<MdmsDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new MdmsDbContext(options);
    }
}
