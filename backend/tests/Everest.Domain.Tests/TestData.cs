using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Files;
using Everest.Domain.Students;
using Everest.Domain.Universities;

namespace Everest.Domain.Tests;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 11, 16, 10, 0, 0, TimeSpan.Zero);

    public static Money Usd(decimal amount) => new(amount, Currency.USD);

    public static Agent Agent() => new("أحمد العلي", "Turkey", "Istanbul", "+90 532 000 12 34");

    public static StoredFile File() => new("decont.pdf", "application/pdf", 1024, $"receipts/{Guid.NewGuid()}");

    public static Enrollment Enrollment(Agent? agent = null)
    {
        var student = new Student("يوسف كردي", agent ?? Agent());
        var university = new University("Istanbul Aydın University", "Turkey", "Istanbul");
        return new Enrollment(student, university, new DateOnly(2026, 9, 1));
    }
}
