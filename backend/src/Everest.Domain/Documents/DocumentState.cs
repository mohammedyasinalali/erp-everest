namespace Everest.Domain.Documents;

/// <summary>In the order the list shows them: what needs attention first.</summary>
public enum DocumentState
{
    EndingSoon,
    Ended,
    Active,
    Open,
}

public static class DocumentStates
{
    /// <summary>How far ahead an end date counts as "ending soon".</summary>
    public const int WarningDays = 30;

    public static DocumentState Of(DateOnly? endsOn, DateOnly today)
    {
        if (endsOn is not { } end)
        {
            return DocumentState.Open;
        }

        if (end < today)
        {
            return DocumentState.Ended;
        }

        return end <= today.AddDays(WarningDays) ? DocumentState.EndingSoon : DocumentState.Active;
    }
}
