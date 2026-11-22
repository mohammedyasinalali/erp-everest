using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Files;
using Everest.Domain.Universities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Infrastructure.Tests;

[Collection(DatabaseCollection.Name)]
public class ProgramsSchemaTests(DatabaseFixture fixture)
{
    private static ProgramFees Fees => new(Currency.USD, 6500, 5850, 6500, 3250, "Prep year optional");

    private async Task<Guid> UniversityAsync()
    {
        await using var db = fixture.CreateContext();
        var university = new University($"Aydın {Guid.NewGuid():N}", "Turkey", "Istanbul");
        db.Universities.Add(university);
        await db.SaveChangesAsync();
        return university.Id;
    }

    private async Task AddAsync(Guid universityId, string name, StudyLanguage language)
    {
        await using var db = fixture.CreateContext();
        var university = await db.Universities.SingleAsync(u => u.Id == universityId);
        db.Programs.Add(new UniversityProgram(university, name, Degree.Bachelor, language, Fees));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Program_round_trips_with_all_fees()
    {
        var universityId = await UniversityAsync();
        await using (var db = fixture.CreateContext())
        {
            var university = await db.Universities.SingleAsync(u => u.Id == universityId);
            var program = new UniversityProgram(university, "Software Engineering", Degree.Master, StudyLanguage.TurkishEnglish, Fees);
            program.Update(university, "Software Engineering", "Engineering and Natural Sciences", Degree.Master,
                StudyLanguage.TurkishEnglish, "70%TR-30%EN", Fees, thesis: false, distance: true, evening: true,
                ProgramStatus.QuotaFull, 1.5m, "2026-2027", "internal");
            db.Programs.Add(program);
            await db.SaveChangesAsync();
        }

        await using var read = fixture.CreateContext();
        var saved = await read.Programs.Include(p => p.University).SingleAsync(p => p.UniversityId == universityId);
        Assert.Equal(Fees, saved.Fees);
        Assert.Equal(StudyLanguage.TurkishEnglish, saved.Language);
        Assert.Equal("70%TR-30%EN", saved.LanguageNote);
        Assert.False(saved.Thesis);
        Assert.True(saved.Distance);
        Assert.True(saved.Evening);
        Assert.Equal(ProgramStatus.QuotaFull, saved.Status);
        Assert.Equal(1.5m, saved.DurationYears);
        Assert.Equal(5850, saved.EffectiveFee);
        var stored = await read.Database
            .SqlQuery<string>($"SELECT degree || ':' || language || ':' || status || ':' || currency AS \"Value\" FROM programs WHERE university_id = {universityId}")
            .SingleAsync();
        Assert.Equal("Master:TurkishEnglish:QuotaFull:USD", stored);
    }

    [Fact]
    public async Task Same_program_twice_is_refused()
    {
        var universityId = await UniversityAsync();
        await AddAsync(universityId, "Computer Engineering", StudyLanguage.English);

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => AddAsync(universityId, "computer engineering", StudyLanguage.English));
        Assert.Equal("ux_programs_identity", Assert.IsType<PostgresException>(ex.InnerException).ConstraintName);
    }

    [Fact]
    public async Task Same_major_in_two_languages_is_allowed()
    {
        var universityId = await UniversityAsync();
        await AddAsync(universityId, "Computer Engineering", StudyLanguage.English);
        await AddAsync(universityId, "Computer Engineering", StudyLanguage.Turkish);

        await using var db = fixture.CreateContext();
        Assert.Equal(2, await db.Programs.CountAsync(p => p.UniversityId == universityId));
    }

    [Fact]
    public async Task Agents_and_universities_keep_a_logo()
    {
        await using (var db = fixture.CreateContext())
        {
            var logo = new StoredFile("logo.png", "image/png", 2048, $"logos/{Guid.NewGuid()}");
            var agent = new Agent("أحمد", "Turkey", "Istanbul", "+90 500");
            agent.SetLogo(logo);
            var university = new University($"Logo U {Guid.NewGuid():N}", "Turkey");
            university.SetLogo(logo);
            db.AddRange(logo, agent, university);
            await db.SaveChangesAsync();
        }

        await using var read = fixture.CreateContext();
        var withLogo = await read.Agents.Where(a => a.LogoFileId != null).Select(a => a.LogoFileId).ToListAsync();
        Assert.NotEmpty(withLogo);
        Assert.Contains(await read.Universities.Select(u => u.LogoFileId).ToListAsync(), id => withLogo.Contains(id));
    }
}
