using ABRESAN.Application.DTOs;
using FluentValidation;

namespace ABRESAN.Application.Validators;

public sealed class AttendancePunchRequestValidator : AbstractValidator<AttendancePunchRequest>
{
    public AttendancePunchRequestValidator()
    {
        RuleFor(x => x.IdempotencyKey)
            .NotEmpty().WithMessage("شناسه یکتای عملیات (IdempotencyKey) الزامی است.")
            .MinimumLength(8).WithMessage("شناسه یکتای عملیات باید حداقل ۸ کاراکتر باشد.")
            .MaximumLength(128);

        RuleFor(x => x.ClientEventId)
            .MaximumLength(128)
            .When(x => !string.IsNullOrWhiteSpace(x.ClientEventId));

        RuleFor(x => x.DeviceCode)
            .MaximumLength(128)
            .When(x => !string.IsNullOrWhiteSpace(x.DeviceCode));

        RuleFor(x => x.VerificationMethod)
            .IsInEnum().WithMessage("روش احراز انتخاب‌شده معتبر نیست.");

        RuleFor(x => x.Notes)
            .MaximumLength(500)
            .When(x => !string.IsNullOrWhiteSpace(x.Notes));
    }
}

public sealed class OfflineAttendanceEventItemValidator : AbstractValidator<OfflineAttendanceEventItem>
{
    public OfflineAttendanceEventItemValidator()
    {
        RuleFor(x => x.ClientEventId)
            .NotEmpty().WithMessage("شناسه یکتای رویداد کلاینت (ClientEventId) الزامی است.")
            .MinimumLength(8)
            .MaximumLength(128);

        RuleFor(x => x.IdempotencyKey)
            .NotEmpty().WithMessage("شناسه یکتای عملیات (IdempotencyKey) الزامی است.")
            .MinimumLength(8)
            .MaximumLength(128);

        RuleFor(x => x.EventType)
            .IsInEnum().WithMessage("نوع رویداد تردد معتبر نیست.");

        RuleFor(x => x.DeviceClaimedAtUtc)
            .NotEmpty().WithMessage("زمان ادعایی دستگاه برای رویداد آفلاین الزامی است.");

        RuleFor(x => x.DeviceCode)
            .MaximumLength(128)
            .When(x => !string.IsNullOrWhiteSpace(x.DeviceCode));

        RuleFor(x => x.VerificationMethod)
            .IsInEnum().WithMessage("روش احراز انتخاب‌شده معتبر نیست.");

        RuleFor(x => x.Notes)
            .MaximumLength(500)
            .When(x => !string.IsNullOrWhiteSpace(x.Notes));
    }
}

public sealed class OfflineAttendanceSyncRequestValidator : AbstractValidator<OfflineAttendanceSyncRequest>
{
    public OfflineAttendanceSyncRequestValidator()
    {
        RuleFor(x => x.Events)
            .NotNull().WithMessage("فهرست رویدادهای آفلاین الزامی است.")
            .Must(e => e is not null && e.Count > 0).WithMessage("حداقل یک رویداد آفلاین برای همگام‌سازی لازم است.");

        RuleForEach(x => x.Events).SetValidator(new OfflineAttendanceEventItemValidator());
    }
}

public sealed class CreateAttendanceCorrectionRequestValidator : AbstractValidator<CreateAttendanceCorrectionRequest>
{
    public CreateAttendanceCorrectionRequestValidator()
    {
        RuleFor(x => x.AttendanceRecordId)
            .NotEmpty().WithMessage("شناسه رکورد تردد الزامی است.");

        RuleFor(x => x)
            .Must(x => x.ProposedCheckInUtc.HasValue || x.ProposedCheckOutUtc.HasValue)
            .WithMessage("حداقل یکی از زمان‌های پیشنهادی ورود یا خروج باید مشخص شود.");

        RuleFor(x => x)
            .Must(x => !x.ProposedCheckInUtc.HasValue || !x.ProposedCheckOutUtc.HasValue || x.ProposedCheckOutUtc.Value > x.ProposedCheckInUtc.Value)
            .WithMessage("زمان پیشنهادی خروج باید بعد از زمان پیشنهادی ورود باشد.");

        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("دلیل درخواست اصلاح تردد الزامی است.")
            .MinimumLength(5).WithMessage("دلیل درخواست اصلاح باید حداقل ۵ کاراکتر باشد.")
            .MaximumLength(1000);
    }
}

public sealed class AttendanceDecisionRequestValidator : AbstractValidator<AttendanceDecisionRequest>
{
    public AttendanceDecisionRequestValidator()
    {
        RuleFor(x => x.Comment)
            .NotEmpty().WithMessage("ثبت توضیح یا دلیل تصمیم مدیر الزامی است.")
            .MinimumLength(3).WithMessage("توضیح تصمیم مدیر باید حداقل ۳ کاراکتر باشد.")
            .MaximumLength(1000);
    }
}

public sealed class ResolveIncompleteAttendanceRequestValidator : AbstractValidator<ResolveIncompleteAttendanceRequest>
{
    public ResolveIncompleteAttendanceRequestValidator()
    {
        RuleFor(x => x.Comment)
            .NotEmpty().WithMessage("ثبت توضیح مدیر برای تعیین تکلیف تردد ناقص الزامی است.")
            .MinimumLength(5).WithMessage("توضیح تعیین تکلیف باید حداقل ۵ کاراکتر باشد.")
            .MaximumLength(1000);
    }
}

public sealed class SupervisorTemporaryAttendanceRequestValidator : AbstractValidator<SupervisorTemporaryAttendanceRequest>
{
    public SupervisorTemporaryAttendanceRequestValidator()
    {
        RuleFor(x => x.EmployeeId)
            .NotEmpty().WithMessage("شناسه کارمند الزامی است.");

        RuleFor(x => x.ProposedCheckInUtc)
            .NotEmpty().WithMessage("زمان ورود پیشنهادی الزامی است.");

        RuleFor(x => x)
            .Must(x => !x.ProposedCheckOutUtc.HasValue || x.ProposedCheckOutUtc.Value > x.ProposedCheckInUtc)
            .WithMessage("زمان خروج پیشنهادی باید بعد از زمان ورود باشد.");

        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("دلیل ثبت موقت اضطراری الزامی است.")
            .MinimumLength(5).WithMessage("دلیل ثبت موقت باید حداقل ۵ کاراکتر باشد.")
            .MaximumLength(1000);

        RuleFor(x => x.IdempotencyKey)
            .MinimumLength(8)
            .MaximumLength(128)
            .When(x => !string.IsNullOrWhiteSpace(x.IdempotencyKey));
    }
}

public sealed class RegisterAttendanceDeviceRequestValidator : AbstractValidator<RegisterAttendanceDeviceRequest>
{
    public RegisterAttendanceDeviceRequestValidator()
    {
        RuleFor(x => x.DeviceCode)
            .NotEmpty().WithMessage("کد یکتای دستگاه الزامی است.")
            .MinimumLength(3)
            .MaximumLength(128)
            .Matches("^[A-Za-z0-9._-]+$").WithMessage("کد دستگاه فقط می‌تواند شامل حروف انگلیسی، اعداد و علائم . _ - باشد.");

        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("نام دستگاه الزامی است.")
            .MaximumLength(160);

        RuleFor(x => x.Kind)
            .IsInEnum().WithMessage("نوع دستگاه معتبر نیست.");

        RuleFor(x => x.Platform)
            .IsInEnum().WithMessage("پلتفرم دستگاه معتبر نیست.");

        RuleFor(x => x.LocationLabel)
            .MaximumLength(200)
            .When(x => !string.IsNullOrWhiteSpace(x.LocationLabel));

        RuleFor(x => x.BiometricProviderName)
            .MaximumLength(120)
            .When(x => !string.IsNullOrWhiteSpace(x.BiometricProviderName));
    }
}

public sealed class RevokeAttendanceDeviceRequestValidator : AbstractValidator<RevokeAttendanceDeviceRequest>
{
    public RevokeAttendanceDeviceRequestValidator()
    {
        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("دلیل ابطال دستگاه الزامی است.")
            .MinimumLength(5)
            .MaximumLength(500);
    }
}
