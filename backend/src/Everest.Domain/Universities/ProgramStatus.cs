namespace Everest.Domain.Universities;

public enum ProgramStatus
{
    Available,
    /// <summary>The university has no seats left this round.</summary>
    QuotaFull,
}
