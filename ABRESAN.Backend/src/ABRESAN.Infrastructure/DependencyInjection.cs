using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Application.Common.Options;
using ABRESAN.Domain.Contracts;
using ABRESAN.Infrastructure.Persistence;
using ABRESAN.Infrastructure.Persistence.Seed;
using ABRESAN.Infrastructure.Security;
using ABRESAN.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ABRESAN.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddAbresanInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<AuthSecurityOptions>()
            .Bind(configuration.GetSection(AuthSecurityOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<BootstrapOptions>()
            .Bind(configuration.GetSection(BootstrapOptions.SectionName));

        services.AddOptions<NetworkPolicyOptions>()
            .Bind(configuration.GetSection(NetworkPolicyOptions.SectionName));

        services.AddOptions<AttendanceOptions>()
            .Bind(configuration.GetSection(AttendanceOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<OtpOptions>()
            .Bind(configuration.GetSection(OtpOptions.SectionName));

        services.AddOptions<CorsOptions>()
            .Bind(configuration.GetSection(CorsOptions.SectionName));

        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:DefaultConnection is not configured. Supply it via environment variables or secret store.");
        }

        services.AddDbContext<AbresanDbContext>(options =>
        {
            options.UseNpgsql(connectionString, npgsql =>
            {
                npgsql.MigrationsAssembly(typeof(AbresanDbContext).Assembly.FullName);
                npgsql.MigrationsHistoryTable("__ef_migrations_history");
                npgsql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(5), errorCodesToAdd: null);
            });
        });

        services.AddScoped<IAbresanDbContext>(sp => sp.GetRequiredService<AbresanDbContext>());
        services.AddScoped<SystemReferenceDataSeeder>();

        services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();
        services.AddSingleton<IPasswordHasher, PasswordHasherService>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddSingleton<INetworkAccessPolicy, NetworkAccessPolicyService>();
        services.AddSingleton<IOtpProvider, NullOtpProvider>();

        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddScoped<IPersonnelCodeGenerator, PersonnelCodeGenerator>();
        services.AddScoped<IIdempotencyStore, DatabaseIdempotencyStore>();

        return services;
    }
}
