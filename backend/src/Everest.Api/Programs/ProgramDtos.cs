using System.ComponentModel.DataAnnotations;
using Everest.Api.Students;
using Everest.Domain.Common;
using Everest.Domain.Universities;

namespace Everest.Api.Programs;

/// <summary>One program in the fees catalog. <see cref="Notes"/> is null for agents.</summary>
public record ProgramRow(
    Guid Id,
    Guid UniversityId,
    string University,
    bool UniversityHasLogo,
    string Country,
    string? City,
    string Name,
    string? Faculty,
    Degree Degree,
    StudyLanguage Language,
    string? LanguageNote,
    Currency Currency,
    decimal AnnualFee,
    decimal? AdvancePayment,
    decimal? PrepSchool,
    decimal? Deposit,
    string? FeesNote,
    bool? Thesis,
    bool Distance,
    bool Evening,
    ProgramStatus Status,
    decimal? DurationYears,
    string? AcademicYear,
    string? Notes);

public record ProgramPage(List<ProgramRow> Items, int Total, int Page, int PageSize);

/// <summary>Choices for the filter dropdowns: only values some program uses.</summary>
public record ProgramFilterOptions(
    List<NamedRef> Universities,
    List<string> Majors,
    List<string> Countries,
    List<string> Cities,
    List<Degree> Degrees,
    List<StudyLanguage> Languages);

/// <summary>Add or change a program (staff form and each Excel row).</summary>
public record SaveProgramInput(
    Guid UniversityId,
    [Required, MaxLength(200)] string Name,
    [MaxLength(200)] string? Faculty,
    Degree Degree,
    StudyLanguage Language,
    [MaxLength(40)] string? LanguageNote,
    Currency Currency,
    decimal AnnualFee,
    decimal? AdvancePayment,
    decimal? PrepSchool,
    decimal? Deposit,
    [MaxLength(300)] string? FeesNote,
    bool? Thesis,
    bool Distance,
    bool Evening,
    ProgramStatus Status,
    decimal? DurationYears,
    [MaxLength(20)] string? AcademicYear,
    [MaxLength(2000)] string? Notes)
{
    public ProgramFees Fees => new(Currency, AnnualFee, AdvancePayment, PrepSchool, Deposit, FeesNote);
}
