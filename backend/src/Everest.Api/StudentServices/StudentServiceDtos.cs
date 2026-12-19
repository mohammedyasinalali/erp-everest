using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Common;
using Everest.Domain.Students;

namespace Everest.Api.StudentServices;

/// <param name="Price">What the student pays. Zero for a free service: its cost still counts against the student's profitability.</param>
public record ServiceRequest(
    Guid? EnrollmentId,
    ServiceKind Kind,
    string? Description,
    Guid? AssignedToId,
    DateOnly? DueOn,
    Currency Currency,
    decimal Cost,
    decimal Price,
    string? Note);

public record ServiceStatusRequest(ServiceStatus Status);

public record CancelServiceRequest(string? Reason);

public record DocumentRequest(string? Item, DateOnly? ReceivedOn, Guid? HeldById, DateOnly? ReturnDue, string? Note);

public record GiveBackRequest(DateOnly? On);

public record ServiceRow(
    Guid Id,
    NamedRef Student,
    Guid? EnrollmentId,
    string? University,
    ServiceKind Kind,
    ServiceStatus Status,
    string? Description,
    NamedRef? AssignedTo,
    DateOnly? DueOn,
    DateOnly? DoneOn,
    bool Late,
    Currency Currency,
    decimal Cost,
    decimal Price,
    /// <summary>Cost less price: what it takes off the student's profitability. Zero once cancelled.</summary>
    decimal Net,
    Guid? ObligationId,
    /// <summary>Still owed by the student on it.</summary>
    decimal? Owed,
    string? Note,
    DateTimeOffset CreatedAt);

public record DocumentRow(
    Guid Id,
    Guid StudentId,
    string Item,
    DateOnly ReceivedOn,
    NamedRef? HeldBy,
    DateOnly? ReturnDue,
    DateOnly? ReturnedOn,
    bool Overdue,
    string? Note);

/// <param name="Net">Per currency, what the student's services take off their profitability.</param>
public record StudentServicesView(List<ServiceRow> Services, List<DocumentRow> Documents, List<MoneyDto> Cost, List<MoneyDto> Charged, List<MoneyDto> Net);

/// <summary>The follow-up team's list: open services and documents not yet given back.</summary>
public record ServiceWorklist(List<ServiceRow> Services, List<DocumentRow> Documents);
