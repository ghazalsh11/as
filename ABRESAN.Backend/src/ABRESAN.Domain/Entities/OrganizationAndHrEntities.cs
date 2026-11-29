using ABRESAN.Domain.Common;
using ABRESAN.Domain.Enums;

namespace ABRESAN.Domain.Entities;

public sealed class Department : BaseEntity, ISoftDeactivatable
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Guid? ParentDepartmentId { get; set; }
    public Department? ParentDepartment { get; set; }
    public Guid? SupervisorEmployeeId { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<Department> SubDepartments { get; set; } = new List<Department>();
    public ICollection<WorkGroup> WorkGroups { get; set; } = new List<WorkGroup>();
    public ICollection<Position> Positions { get; set; } = new List<Position>();
    public ICollection<Employee> Employees { get; set; } = new List<Employee>();
}

public sealed class WorkGroup : BaseEntity, ISoftDeactivatable
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Guid DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    public Guid? SupervisorEmployeeId { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<Employee> Employees { get; set; } = new List<Employee>();
}

public sealed class Position : BaseEntity, ISoftDeactivatable
{
    public string Code { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public Guid DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    public bool IsActive { get; set; } = true;

    public ICollection<Employee> Employees { get; set; } = new List<Employee>();
}

public sealed class Employee : BaseEntity
{
    /// <summary>
    /// Unique personnel code (manually assigned or auto-generated; immutable uniqueness enforced in DB).
    /// </summary>
    public string PersonnelCode { get; set; } = string.Empty;

    public Guid? UserId { get; set; }
    public User? User { get; set; }

    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? NationalCode { get; set; }
    public string MobileNumber { get; set; } = string.Empty;

    public Guid? DepartmentId { get; set; }
    public Department? Department { get; set; }

    public Guid? WorkGroupId { get; set; }
    public WorkGroup? WorkGroup { get; set; }

    public Guid? PositionId { get; set; }
    public Position? Position { get; set; }

    public DateTimeOffset HireDateUtc { get; set; }
    public DateTimeOffset? TerminationDateUtc { get; set; }
    public string? TerminationReason { get; set; }
    public EmploymentStatus Status { get; set; } = EmploymentStatus.Active;

    /// <summary>
    /// Personnel records are retained for legal and attendance audit compliance.
    /// Hard deletion is prohibited by domain policy.
    /// </summary>
    public bool IsArchived { get; set; }

    public ICollection<EmployeeStatusHistory> StatusHistory { get; set; } = new List<EmployeeStatusHistory>();
}

public sealed class EmployeeStatusHistory : BaseEntity
{
    public Guid EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;

    public EmploymentStatus PreviousStatus { get; set; }
    public EmploymentStatus NewStatus { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid ChangedByUserId { get; set; }
    public DateTimeOffset ChangedAtUtc { get; set; }
}

public sealed class Invitation : BaseEntity
{
    /// <summary>
    /// SHA-256 hash of the one-time registration invitation code.
    /// </summary>
    public string CodeHash { get; set; } = string.Empty;

    public string MobileNumber { get; set; } = string.Empty;
    public string? PersonnelCode { get; set; }
    public string TargetRoleCode { get; set; } = SystemRoles.Employee;
    public Guid? DepartmentId { get; set; }
    public Guid? WorkGroupId { get; set; }
    public Guid? PositionId { get; set; }

    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? UsedAtUtc { get; set; }
    public Guid? UsedByUserId { get; set; }
    public Guid CreatedByUserId { get; set; }
    public bool IsRevoked { get; set; }
}
