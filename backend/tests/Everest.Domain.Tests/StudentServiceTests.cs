using Everest.Domain.Common;
using Everest.Domain.Students;

namespace Everest.Domain.Tests;

/// <summary>Student services and the documents held for students (owner spec R02-03).</summary>
public class StudentServiceTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);
    private static readonly Guid Student = Guid.NewGuid();
    private static readonly Guid Officer = Guid.NewGuid();

    private static StudentService Service(decimal cost, decimal price, ServiceKind kind = ServiceKind.Translation) =>
        new(Student, null, kind, "Diploma", Officer, Day.AddDays(7), Currency.USD, cost, price, null, Officer);

    [Fact]
    public void A_free_service_lowers_the_profit_by_its_cost_and_owes_nothing()
    {
        // R02-03: a free translation that cost 20 lowers the student's profit by 20, with no debt on the student.
        var free = Service(20, 0);
        Assert.True(free.IsFree);
        Assert.Equal(20m, free.Net);
        Assert.Throws<DomainException>(() => free.Owe(Guid.NewGuid()));
    }

    [Fact]
    public void A_charged_service_is_owed_once_and_its_price_is_then_fixed()
    {
        var visa = Service(100, 150, ServiceKind.Visa);
        Assert.Equal(-50m, visa.Net);
        visa.Owe(Guid.NewGuid());
        Assert.Throws<DomainException>(() => visa.Owe(Guid.NewGuid()));
        Assert.Throws<DomainException>(() => visa.Update(null, null, null, Currency.USD, 100, 200, null));

        // The cost and who follows it can still change.
        visa.Update("Student visa", null, null, Currency.USD, 120, 150, null);
        Assert.Equal(-30m, visa.Net);
    }

    [Fact]
    public void Amounts_are_checked()
    {
        Assert.Throws<DomainException>(() => Service(-1, 0));
        Assert.Throws<DomainException>(() => Service(10, -1));
        Assert.Throws<DomainException>(() => Service(10.001m, 0));
        Assert.Throws<DomainException>(() => new StudentService(Student, null, ServiceKind.Other, new string('x', 501), null, null,
            Currency.USD, 0, 0, null, Officer));
    }

    [Fact]
    public void Done_keeps_its_day_and_a_cancelled_service_no_longer_counts()
    {
        var flight = Service(300, 0, ServiceKind.Flight);
        flight.Move(ServiceStatus.InProgress, Day);
        Assert.Null(flight.DoneOn);
        flight.Move(ServiceStatus.Done, Day.AddDays(2));
        flight.Move(ServiceStatus.Done, Day.AddDays(5));
        Assert.Equal(Day.AddDays(2), flight.DoneOn);
        flight.Move(ServiceStatus.InProgress, Day.AddDays(6));
        Assert.Null(flight.DoneOn);

        Assert.Throws<DomainException>(() => flight.Move(ServiceStatus.Cancelled, Day));
        Assert.Throws<DomainException>(() => flight.Cancel(" "));
        flight.Cancel("Booked by the family");
        Assert.Equal((ServiceStatus.Cancelled, 0m), (flight.Status, flight.Net));
        Assert.Throws<DomainException>(() => flight.Move(ServiceStatus.Done, Day));
        Assert.Throws<DomainException>(() => flight.Cancel("Again"));
    }

    [Fact]
    public void A_held_document_is_due_back_and_given_back_once()
    {
        Assert.Throws<DomainException>(() => new DocumentCustody(Student, " ", Day, Officer, null, null));
        Assert.Throws<DomainException>(() => new DocumentCustody(Student, "Passport", Day, Officer, Day.AddDays(-1), null));

        var passport = new DocumentCustody(Student, "Original passport", Day, Officer, Day.AddDays(10), null);
        Assert.True(passport.Held);
        Assert.False(passport.Overdue(Day.AddDays(10)));
        Assert.True(passport.Overdue(Day.AddDays(11)));

        Assert.Throws<DomainException>(() => passport.GiveBack(Day.AddDays(-1)));
        passport.GiveBack(Day.AddDays(12));
        Assert.False(passport.Held);
        Assert.False(passport.Overdue(Day.AddDays(30)));
        Assert.Throws<DomainException>(() => passport.GiveBack(Day.AddDays(13)));
    }
}
