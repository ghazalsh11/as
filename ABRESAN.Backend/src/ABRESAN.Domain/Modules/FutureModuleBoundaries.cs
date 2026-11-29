namespace ABRESAN.Domain.Modules;

/// <summary>
/// Architectural module boundary interfaces for future vertical slices inside the Modular Monolith.
/// These interfaces define clean integration boundaries without exposing fake or incomplete endpoints.
/// Each future module will introduce its own versioned EF Core Migration and isolated application services.
/// </summary>
public interface IAbresanModuleBoundary
{
    string ModuleCode { get; }
    string ModuleName { get; }
}

public interface IAttendanceModuleBoundary : IAbresanModuleBoundary;
public interface IShiftManagementModuleBoundary : IAbresanModuleBoundary;
public interface ILeaveAndMissionModuleBoundary : IAbresanModuleBoundary;
public interface IOvertimeAndShortageModuleBoundary : IAbresanModuleBoundary;
public interface IDisciplineAndPenaltiesModuleBoundary : IAbresanModuleBoundary;
public interface IRewardsModuleBoundary : IAbresanModuleBoundary;
public interface IPenaltyAppealsModuleBoundary : IAbresanModuleBoundary;
public interface IFactoryAndWorkshopsModuleBoundary : IAbresanModuleBoundary;
public interface IMachineryAndEquipmentModuleBoundary : IAbresanModuleBoundary;
public interface IOperatorAssignmentModuleBoundary : IAbresanModuleBoundary;
public interface IWorkSessionsModuleBoundary : IAbresanModuleBoundary;
public interface INotificationsModuleBoundary : IAbresanModuleBoundary;
public interface IReportsModuleBoundary : IAbresanModuleBoundary;
public interface IBackupAndRecoveryModuleBoundary : IAbresanModuleBoundary;
