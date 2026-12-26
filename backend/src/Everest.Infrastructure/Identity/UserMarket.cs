namespace Everest.Infrastructure.Identity;

/// <summary>A market an employee works with. The CEO and the deputy see every market and need none.</summary>
public class UserMarket
{
    public Guid UserId { get; set; }

    public Guid MarketId { get; set; }
}
