using ABRESAN.Application.Services;
using ABRESAN.Application.Validators;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace ABRESAN.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddAbresanApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssemblyContaining<LoginRequestValidator>();

        services.AddScoped<AuthService>();
        services.AddScoped<UserManagementService>();
        services.AddScoped<EmployeeService>();
        services.AddScoped<OrganizationService>();
        services.AddScoped<AuditLogQueryService>();
        services.AddScoped<SystemSettingService>();
        services.AddScoped<AttendanceService>();

        return services;
    }
}
