using Everest.Domain.Common;
using Everest.Domain.Universities;

namespace Everest.Api.Programs;

/// <summary>
/// The catalog filters, from the query string. Lists repeat the key
/// (<c>degree=Bachelor&amp;degree=Master</c>); an empty list means "any".
/// A price range needs a <see cref="Currency"/>: amounts in other currencies are never compared.
/// </summary>
public record ProgramFilter(
    Degree[]? Degree = null,
    StudyLanguage[]? Language = null,
    Guid[]? University = null,
    string[]? Major = null,
    string[]? Country = null,
    string[]? City = null,
    ProgramStatus[]? Status = null,
    Currency? Currency = null,
    decimal? PriceFrom = null,
    decimal? PriceTo = null,
    bool? Thesis = null,
    bool? Distance = null,
    bool? Evening = null,
    string? Search = null);
