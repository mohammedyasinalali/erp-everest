using Everest.Domain.Common;
using Everest.Domain.Students;

namespace Everest.Domain.Tests;

public class PersonNameTests
{
    [Theory]
    [InlineData("عمر الشامي", "عمر", "الشامي")]
    [InlineData("  Mohamad  Yaseen   Alali ", "Mohamad Yaseen", "Alali")]
    [InlineData("عمر عبد الله", "عمر", "عبد الله")]
    [InlineData("Omar Bin Al Ali", "Omar", "Bin Al Ali")]
    [InlineData("Al Ali", "Al", "Ali")]
    [InlineData("سلمى", "سلمى", null)]
    public void A_name_in_one_piece_splits_into_first_name_and_surname(string full, string first, string? last) =>
        Assert.Equal((first, last), PersonName.Split(full));

    [Fact]
    public void The_full_name_follows_the_first_name_and_the_surname()
    {
        var student = new Student("عمر الشامي");
        Assert.Equal(("عمر", "الشامي", "عمر الشامي"), (student.FirstName, student.LastName, student.FullName));

        student.SetName(" عمر محمد ", "الشامي");
        Assert.Equal(("عمر محمد", "عمر محمد الشامي"), (student.FirstName, student.FullName));
        Assert.Equal("lastName", Assert.Throws<DomainException>(() => student.SetName("عمر", " ")).Field);
    }
}
