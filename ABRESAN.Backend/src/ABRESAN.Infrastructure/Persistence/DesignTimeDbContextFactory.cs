using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ABRESAN.Infrastructure.Persistence;

/// <summary>
/// Enables EF Core CLI tooling (dotnet ef migrations add / database update / script) without hardcoding any credentials.
/// Supply ABRESAN_DESIGNTIME_CONNECTION or ConnectionStrings__DefaultConnection in your shell environment.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AbresanDbContext>
{
    public AbresanDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ABRESAN_DESIGNTIME_CONNECTION") ??
            Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "No design-time PostgreSQL connection string was supplied. Set environment variable " +
                "'ABRESAN_DESIGNTIME_CONNECTION' or 'ConnectionStrings__DefaultConnection' before running EF Core CLI commands.");
        }

        var builder = new DbContextOptionsBuilder<AbresanDbContext>();
        builder.UseNpgsql(connectionString, npgsql =>
        {
            npgsql.MigrationsAssembly(typeof(AbresanDbContext).Assembly.FullName);
            npgsql.MigrationsHistoryTable("__ef_migrations_history");
        });

        return new AbresanDbContext(builder.Options);
    }
}
