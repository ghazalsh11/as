namespace ABRESAN.Domain.Enums;

public enum EmploymentStatus
{
    Active = 1,
    OnLeave = 2,
    Suspended = 3,
    Terminated = 4
}

public enum DevicePlatform
{
    Unknown = 0,
    AndroidEmployee = 1,
    AndroidManager = 2,
    WebAdmin = 3
}

public enum NetworkZone
{
    PublicUntrusted = 0,
    FactoryInternalNetwork = 1,
    TrustedVpnGateway = 2
}
