using ABRESAN.Domain.Contracts;

namespace ABRESAN.Infrastructure.Security;

/// <summary>
/// Explicit unconfigured OTP/SMS adapter.
/// Does NOT pretend to send SMS messages when no real gateway is integrated.
/// </summary>
public sealed class NullOtpProvider : IOtpProvider
{
    public OtpProviderStatus GetStatus() => new(
        OtpProviderState.NotConfigured,
        "None",
        "سرویس ارسال پیامک/OTP به سامانه متصل نشده است. برای فعال‌سازی تأیید شماره موبایل، پیاده‌سازی درگاه پیامکی معتبر را به IOtpProvider متصل کنید.");

    public Task<OtpSendResult> SendVerificationCodeAsync(
        string phoneNumber,
        string code,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new OtpSendResult(
            Succeeded: false,
            IsProviderConfigured: false,
            ReferenceId: null,
            ErrorMessage: "سرویس پیامک/OTP پیکربندی نشده است."));
    }
}
