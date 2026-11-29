using ABRESAN.Application.Common.Options;
using ABRESAN.Application.DTOs;
using ABRESAN.Domain.Common;
using FluentValidation;
using Microsoft.Extensions.Options;

namespace ABRESAN.Application.Validators;

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Username).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(256);
        RuleFor(x => x.DeviceIdentifier).MaximumLength(128);
        RuleFor(x => x.DeviceName).MaximumLength(128);
    }
}

public sealed class RefreshTokenRequestValidator : AbstractValidator<RefreshTokenRequest>
{
    public RefreshTokenRequestValidator()
    {
        RuleFor(x => x.RefreshToken).NotEmpty().MinimumLength(32).MaximumLength(512);
    }
}

public sealed class RegisterByInvitationRequestValidator : AbstractValidator<RegisterByInvitationRequest>
{
    public RegisterByInvitationRequestValidator(IOptions<AuthSecurityOptions> options)
    {
        var minLen = options.Value.MinimumPasswordLength;

        RuleFor(x => x.InvitationCode).NotEmpty().MinimumLength(8).MaximumLength(128);
        RuleFor(x => x.Username).NotEmpty().MinimumLength(4).MaximumLength(64)
            .Matches("^[a-zA-Z0-9._-]+$").WithMessage("نام کاربری فقط می‌تواند شامل حروف انگلیسی، عدد و کاراکترهای . _ - باشد.");
        RuleFor(x => x.PhoneNumber).NotEmpty().Matches(@"^(?:\+98|0)9\d{9}$")
            .WithMessage("فرمت شماره موبایل معتبر نیست (مثال: 09123456789).");
        RuleFor(x => x.Password).ApplyPasswordPolicy(minLen);
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.NationalCode).Matches(@"^\d{10}$").When(x => !string.IsNullOrWhiteSpace(x.NationalCode))
            .WithMessage("کد ملی باید دقیقاً ۱۰ رقم عددی باشد.");
    }
}

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator(IOptions<AuthSecurityOptions> options)
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(256);
        RuleFor(x => x.NewPassword).ApplyPasswordPolicy(options.Value.MinimumPasswordLength)
            .NotEqual(x => x.CurrentPassword).WithMessage("رمز عبور جدید نباید با رمز عبور فعلی یکسان باشد.");
    }
}

public sealed class BootstrapGeneralManagersRequestValidator : AbstractValidator<BootstrapGeneralManagersRequest>
{
    public BootstrapGeneralManagersRequestValidator(IOptions<AuthSecurityOptions> options)
    {
        var minLen = options.Value.MinimumPasswordLength;

        RuleFor(x => x.Managers)
            .NotEmpty().WithMessage("حداقل یک حساب مدیر کل باید ارسال شود.")
            .Must(list => list.Count <= SystemRoles.MaxGeneralManagers)
            .WithMessage($"حداکثر {SystemRoles.MaxGeneralManagers} حساب مدیر کل مستقل مجاز است.");

        RuleForEach(x => x.Managers).ChildRules(manager =>
        {
            manager.RuleFor(m => m.Username).NotEmpty().MinimumLength(4).MaximumLength(64)
                .Matches("^[a-zA-Z0-9._-]+$");
            manager.RuleFor(m => m.PhoneNumber).NotEmpty().Matches(@"^(?:\+98|0)9\d{9}$");
            manager.RuleFor(m => m.Password).ApplyPasswordPolicy(minLen);
            manager.RuleFor(m => m.FirstName).NotEmpty().MaximumLength(100);
            manager.RuleFor(m => m.LastName).NotEmpty().MaximumLength(100);
        });
    }
}

public sealed class UpdateUserRolesRequestValidator : AbstractValidator<UpdateUserRolesRequest>
{
    private static readonly HashSet<string> AllowedRoles =
        SystemRoles.All.Select(r => r.Code).ToHashSet(StringComparer.Ordinal);

    public UpdateUserRolesRequestValidator()
    {
        RuleFor(x => x.RoleCodes)
            .NotEmpty().WithMessage("حداقل یک نقش باید انتخاب شود.")
            .Must(roles => roles.All(r => AllowedRoles.Contains(r)))
            .WithMessage("یک یا چند نقش ارسال‌شده معتبر نیست.");
        RuleFor(x => x.Reason).NotEmpty().MinimumLength(5).MaximumLength(500);
    }
}

public sealed class ToggleUserStatusRequestValidator : AbstractValidator<ToggleUserStatusRequest>
{
    public ToggleUserStatusRequestValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MinimumLength(5).MaximumLength(500);
    }
}

public sealed class CreateEmployeeRequestValidator : AbstractValidator<CreateEmployeeRequest>
{
    public CreateEmployeeRequestValidator()
    {
        RuleFor(x => x.PersonnelCode).MaximumLength(32)
            .Matches("^[a-zA-Z0-9_-]+$").When(x => !string.IsNullOrWhiteSpace(x.PersonnelCode));
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.MobileNumber).NotEmpty().Matches(@"^(?:\+98|0)9\d{9}$");
        RuleFor(x => x.NationalCode).Matches(@"^\d{10}$").When(x => !string.IsNullOrWhiteSpace(x.NationalCode));
    }
}

public sealed class UpdateEmployeeRequestValidator : AbstractValidator<UpdateEmployeeRequest>
{
    public UpdateEmployeeRequestValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.MobileNumber).NotEmpty().Matches(@"^(?:\+98|0)9\d{9}$");
        RuleFor(x => x.NationalCode).Matches(@"^\d{10}$").When(x => !string.IsNullOrWhiteSpace(x.NationalCode));
        RuleFor(x => x.Reason).NotEmpty().MinimumLength(5).MaximumLength(500);
    }
}

public sealed class TerminateEmployeeRequestValidator : AbstractValidator<TerminateEmployeeRequest>
{
    public TerminateEmployeeRequestValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MinimumLength(5).MaximumLength(500);
    }
}

public sealed class CreateInvitationRequestValidator : AbstractValidator<CreateInvitationRequest>
{
    private static readonly HashSet<string> AllowedRoles =
        SystemRoles.All.Select(r => r.Code).ToHashSet(StringComparer.Ordinal);

    public CreateInvitationRequestValidator()
    {
        RuleFor(x => x.MobileNumber).NotEmpty().Matches(@"^(?:\+98|0)9\d{9}$");
        RuleFor(x => x.TargetRoleCode).NotEmpty().Must(r => AllowedRoles.Contains(r))
            .WithMessage("نقش انتخاب‌شده معتبر نیست.");
        RuleFor(x => x.ExpiresInHours).InclusiveBetween(1, 720);
        RuleFor(x => x.PersonnelCode).MaximumLength(32)
            .Matches("^[a-zA-Z0-9_-]+$").When(x => !string.IsNullOrWhiteSpace(x.PersonnelCode));
    }
}

public sealed class CreateDepartmentRequestValidator : AbstractValidator<CreateDepartmentRequest>
{
    public CreateDepartmentRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(32).Matches("^[a-zA-Z0-9_-]+$");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
    }
}

public sealed class CreateWorkGroupRequestValidator : AbstractValidator<CreateWorkGroupRequest>
{
    public CreateWorkGroupRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(32).Matches("^[a-zA-Z0-9_-]+$");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
        RuleFor(x => x.DepartmentId).NotEmpty();
    }
}

public sealed class CreatePositionRequestValidator : AbstractValidator<CreatePositionRequest>
{
    public CreatePositionRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(32).Matches("^[a-zA-Z0-9_-]+$");
        RuleFor(x => x.Title).NotEmpty().MaximumLength(120);
        RuleFor(x => x.DepartmentId).NotEmpty();
    }
}

public sealed class UpsertSystemSettingRequestValidator : AbstractValidator<UpsertSystemSettingRequest>
{
    public UpsertSystemSettingRequestValidator()
    {
        RuleFor(x => x.Key).NotEmpty().MaximumLength(128).Matches("^[a-zA-Z0-9._:-]+$");
        RuleFor(x => x.Value).NotNull().MaximumLength(4000);
        RuleFor(x => x.ValueType).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Category).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Description).MaximumLength(500);
        RuleFor(x => x.Reason).NotEmpty().MinimumLength(5).MaximumLength(500);
    }
}

internal static class PasswordPolicyExtensions
{
    public static IRuleBuilderOptions<T, string> ApplyPasswordPolicy<T>(
        this IRuleBuilder<T, string> ruleBuilder,
        int minimumLength)
    {
        return ruleBuilder
            .NotEmpty()
            .MinimumLength(minimumLength)
            .MaximumLength(128)
            .Matches("[A-Z]").WithMessage("رمز عبور باید حداقل شامل یک حرف بزرگ انگلیسی باشد.")
            .Matches("[a-z]").WithMessage("رمز عبور باید حداقل شامل یک حرف کوچک انگلیسی باشد.")
            .Matches("[0-9]").WithMessage("رمز عبور باید حداقل شامل یک عدد باشد.")
            .Matches("[^a-zA-Z0-9]").WithMessage("رمز عبور باید حداقل شامل یک کاراکتر خاص باشد.");
    }
}
