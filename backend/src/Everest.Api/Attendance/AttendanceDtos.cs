using System.ComponentModel.DataAnnotations;
using Everest.Domain.Employees;

namespace Everest.Api.Attendance;

public record ShiftDto(TimeOnly StartsAt, TimeOnly EndsAt);

public record ScheduleRow(Guid Id, DateOnly EffectiveFrom, List<ShiftDay> Days, int BreakMinutes, string? SetBy);

public record AttendanceRequestRow(
    Guid Id,
    AttendanceMatter Matter,
    string? Excuse,
    DateTime? CheckedInAt,
    DateTime? CheckedOutAt,
    int? BreakMinutes,
    AttendanceDecision Status,
    string? DecidedBy,
    string? DecisionNote);

/// <summary>One day. Times are the company's local time, with no offset.</summary>
public record AttendanceRow(
    DateOnly Day,
    AttendanceState State,
    ShiftDto? Shift,
    LeaveType? Leave,
    DateTime? CheckedInAt,
    DateTime? CheckedOutAt,
    DateTime? BreakStartedAt,
    int BreakMinutes,
    int? WorkedMinutes,
    int LateMinutes,
    int EarlyMinutes,
    int OvertimeMinutes,
    bool MissingCheckOut,
    /// <summary>Entered by hand, by whom and why.</summary>
    string? EnteredBy,
    string? Note,
    List<AttendanceRequestRow> Requests,
    /// <summary>Waiting for the manager, with or without an excuse: no effect until decided.</summary>
    List<AttendanceMatter> Undecided);

/// <summary>What the buttons on "my attendance" do next.</summary>
public enum AttendanceStep
{
    CheckIn,
    Working,
    OnBreak,
    Done,
}

public record MyAttendance(
    string FullName, DateOnly Today, AttendanceStep Step, AttendanceRow? Current, ScheduleRow? Schedule, ScheduleRow? NextSchedule, List<AttendanceRow> Days);

public record EmployeeAttendance(
    Guid Id, string FullName, string JobTitle, Department Department, DateOnly Today, List<ScheduleRow> Schedules, List<AttendanceRow> Days);

public record TeamMember(Guid Id, string FullName, string JobTitle, Department Department, bool HasSchedule, AttendanceRow? Today);

public record ReviewDay(Guid EmployeeId, string Employee, AttendanceRow Day);

/// <summary>The employees whose attendance the reader decides on.</summary>
public record TeamAttendance(DateOnly Today, List<TeamMember> Members, List<ReviewDay> Review);

public record SaveScheduleRequest(DateOnly EffectiveFrom, [Required] List<ShiftDay> Days, int BreakMinutes);

public record ExcuseRequest(AttendanceMatter Matter, [MaxLength(AttendanceDay.MaxNoteLength)] string? Excuse);

public record TimesRequest(
    DateTime CheckedInAt, DateTime? CheckedOutAt, int BreakMinutes, [MaxLength(AttendanceDay.MaxNoteLength)] string? Note);

public record DecideAttendanceRequest(AttendanceMatter Matter, bool Approve, [MaxLength(AttendanceDay.MaxNoteLength)] string? Note);
