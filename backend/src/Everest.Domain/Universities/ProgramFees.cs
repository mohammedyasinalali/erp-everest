using Everest.Domain.Common;

namespace Everest.Domain.Universities;

/// <summary>A program's fees, all in one currency. Unset fees are shown as "N/A".</summary>
/// <param name="AnnualFee">Fees per year.</param>
/// <param name="AdvancePayment">Price when the year is paid in advance; at most the annual fee.</param>
/// <param name="PrepSchool">Preparatory (language) year.</param>
/// <param name="Deposit">To hold the seat.</param>
public sealed record ProgramFees(
    Currency Currency,
    decimal AnnualFee,
    decimal? AdvancePayment,
    decimal? PrepSchool,
    decimal? Deposit,
    string? Note)
{
    internal void Validate()
    {
        // Money enforces "not negative, at most two decimals".
        foreach (var amount in new[] { AnnualFee, AdvancePayment, PrepSchool, Deposit })
        {
            if (amount is { } value)
            {
                _ = new Money(value, Currency);
            }
        }

        if (AnnualFee <= 0)
        {
            throw new DomainException("The annual fee must be greater than zero.", "annualFee");
        }

        if (AdvancePayment > AnnualFee)
        {
            throw new DomainException("The advance payment price can't be more than the annual fee.", "advancePayment");
        }

        if (Note is { Length: > 300 })
        {
            throw new DomainException("The fees note is at most 300 characters.", "feesNote");
        }
    }
}
