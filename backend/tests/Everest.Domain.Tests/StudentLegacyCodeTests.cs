using Everest.Domain.Common;
using Everest.Domain.Students;

namespace Everest.Domain.Tests;

public class StudentLegacyCodeTests
{
    [Fact]
    public void The_old_code_is_set_once_and_never_swapped()
    {
        var student = new Student("طالب");
        student.SetLegacyCode("ST-1");
        student.SetLegacyCode("ST-1");
        Assert.Equal("ST-1", student.LegacyCode);
        Assert.Throws<DomainException>(() => student.SetLegacyCode("ST-2"));
    }

    [Fact]
    public void An_import_fills_only_what_is_empty()
    {
        var student = new Student("طالب");
        student.UpdateDetails("طالب", "سوريا", null, null, null);
        student.FillBlanks("Jordan", new DateOnly(2004, 1, 1));
        Assert.Equal("سوريا", student.Nationality);
        Assert.Equal(new DateOnly(2004, 1, 1), student.BirthDate);
    }
}
