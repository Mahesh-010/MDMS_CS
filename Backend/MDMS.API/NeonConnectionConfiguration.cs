using Microsoft.Extensions.Configuration;
using Npgsql;

namespace MDMS.API;

internal static class NeonConnectionConfiguration
{
    public static void Apply(IConfigurationManager configuration, string contentRootPath)
    {
        var (runtime, migrations) = Resolve(configuration, contentRootPath);
        var values = new Dictionary<string, string?>();

        if (runtime is not null)
        {
            values["ConnectionStrings:MDMS"] = runtime;
        }

        if (migrations is not null)
        {
            values["ConnectionStrings:MDMS_Migrations"] = migrations;
        }

        if (values.Count > 0)
        {
            configuration.AddInMemoryCollection(values);
        }
    }

    public static (string? Runtime, string? Migrations) Resolve(
        IConfiguration configuration,
        string contentRootPath)
    {
        var configuredRuntime = configuration.GetConnectionString("MDMS");
        var configuredMigrations = configuration.GetConnectionString("MDMS_Migrations");
        var databaseUrl = configuration["DATABASE_URL"]
            ?? ReadLocalEnvironmentFile(contentRootPath, "DATABASE_URL");
        var unpooledDatabaseUrl = configuration["DATABASE_URL_UNPOOLED"]
            ?? ReadLocalEnvironmentFile(contentRootPath, "DATABASE_URL_UNPOOLED");

        var runtime = configuredRuntime
            ?? ToNpgsqlConnectionString(databaseUrl ?? unpooledDatabaseUrl ?? configuredMigrations);
        var migrations = configuredMigrations
            ?? ToNpgsqlConnectionString(unpooledDatabaseUrl ?? databaseUrl ?? runtime);

        return (runtime, migrations);
    }

    private static string? ReadLocalEnvironmentFile(string contentRootPath, string name)
    {
        for (var directory = new DirectoryInfo(contentRootPath); directory is not null; directory = directory.Parent)
        {
            foreach (var fileName in new[] { ".env", ".env.local" })
            {
                var path = Path.Combine(directory.FullName, fileName);
                if (!File.Exists(path))
                {
                    continue;
                }

                foreach (var line in File.ReadLines(path))
                {
                    var trimmedLine = line.Trim();
                    if (trimmedLine.Length == 0 || trimmedLine.StartsWith('#'))
                    {
                        continue;
                    }

                    var separatorIndex = trimmedLine.IndexOf('=');
                    if (separatorIndex < 0 ||
                        !string.Equals(trimmedLine[..separatorIndex].Trim(), name, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var value = trimmedLine[(separatorIndex + 1)..].Trim();
                    if (value.Length >= 2 &&
                        ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
                    {
                        value = value[1..^1];
                    }

                    return value;
                }
            }
        }

        return null;
    }

    private static string? ToNpgsqlConnectionString(string? value)
    {
        if (value is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException("Neon database connection settings cannot be empty.");
        }

        if (!value.Contains("://", StringComparison.Ordinal))
        {
            return new NpgsqlConnectionStringBuilder(value).ConnectionString;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            !(uri.Scheme.Equals("postgres", StringComparison.OrdinalIgnoreCase) ||
              uri.Scheme.Equals("postgresql", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("DATABASE_URL must be a PostgreSQL connection URI.");
        }

        var userInfo = uri.UserInfo.Split(':', 2);
        var database = Uri.UnescapeDataString(uri.AbsolutePath.Trim('/'));
        if (userInfo.Length != 2 || string.IsNullOrWhiteSpace(database))
        {
            throw new InvalidOperationException("DATABASE_URL must include a database name and credentials.");
        }

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port < 0 ? 5432 : uri.Port,
            Database = database,
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = Uri.UnescapeDataString(userInfo[1])
        };

        builder["SSL Mode"] = GetQueryParameter(uri, "sslmode") ?? "Require";
        var channelBinding = GetQueryParameter(uri, "channel_binding");
        if (channelBinding is not null)
        {
            builder["Channel Binding"] = channelBinding;
        }

        return builder.ConnectionString;
    }

    private static string? GetQueryParameter(Uri uri, string name)
    {
        foreach (var parameter in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separatorIndex = parameter.IndexOf('=');
            var key = separatorIndex < 0 ? parameter : parameter[..separatorIndex];
            if (!string.Equals(Uri.UnescapeDataString(key), name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return separatorIndex < 0
                ? string.Empty
                : Uri.UnescapeDataString(parameter[(separatorIndex + 1)..]);
        }

        return null;
    }
}
