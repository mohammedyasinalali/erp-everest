using Everest.Domain.Common;
using Everest.Domain.Universities;
using Everest.Infrastructure.Persistence;

namespace Everest.Api.Startup;

/// <summary>A small fees catalog for the demo, with prices taken from the company's sample programs sheet.</summary>
internal static class DemoProgramsSeeder
{
    private sealed record Row(
        string Major, string Faculty, Degree Degree, StudyLanguage Language, decimal Fee, decimal? Advance = null,
        decimal? Prep = null, decimal? Deposit = null, bool? Thesis = null, bool Evening = false, bool Distance = false,
        ProgramStatus Status = ProgramStatus.Available, Currency Currency = Currency.USD, string? LanguageNote = null,
        string? FeesNote = null, decimal Years = 4);

    public static void Seed(EverestDbContext db, IReadOnlyDictionary<string, University> existing)
    {
        University U(string name, string country, string city) =>
            existing.TryGetValue(name, out var u) ? u : Add(db, new University(name, country, city));

        var medipol = U("Istanbul Medipol University", "Turkey", "Istanbul");
        var aydin = U("Istanbul Aydın University", "Turkey", "Istanbul");
        var bahcesehir = U("Bahçeşehir University", "Turkey", "Istanbul");
        var ozyegin = U("Özyeğin University", "Turkey", "Istanbul");
        var gelisim = U("Istanbul Gelisim University", "Turkey", "Istanbul");
        var istinye = U("Istinye University", "Turkey", "Istanbul");
        var altinbas = U("Altinbas University", "Turkey", "Istanbul");
        var ankaraMedipol = U("Ankara Medipol University", "Turkey", "Ankara");
        var bauCyprus = U("Bahcesehir Cyprus University", "Cyprus", "Lefkosa");

        const string Eng = "Engineering and Natural Sciences";
        var catalog = new (University University, Row Row)[]
        {
            (medipol, new("Computer Engineering", Eng, Degree.Bachelor, StudyLanguage.English, 6500, 5525)),
            (medipol, new("Dentistry", "Dentistry", Degree.Bachelor, StudyLanguage.TurkishEnglish, 25000, 22500, Prep: 3000, Deposit: 2000, LanguageNote: "70%TR-30%EN", FeesNote: "Books not included", Years: 5, Status: ProgramStatus.QuotaFull)),
            (medipol, new("Medicine", "Medicine", Degree.Bachelor, StudyLanguage.English, 32000, 29000, Years: 6)),
            (medipol, new("Pharmacy", "Pharmacy", Degree.Bachelor, StudyLanguage.Turkish, 14000, 12600, Years: 5)),
            (medipol, new("Business Administration", "Business and Management", Degree.Master, StudyLanguage.English, 5500, Thesis: true, Years: 2)),
            (medipol, new("Business Administration", "Business and Management", Degree.Master, StudyLanguage.English, 4500, Thesis: false, Distance: true, Years: 1.5m)),
            (aydin, new("Computer Engineering", "Engineering", Degree.Bachelor, StudyLanguage.English, 6500, 5850, 6500, 3250)),
            (aydin, new("Architecture", "Architecture and Design", Degree.Bachelor, StudyLanguage.English, 6000, 5400, 6000, 3000)),
            (aydin, new("Nursing", "Health Sciences", Degree.Bachelor, StudyLanguage.Turkish, 4200, 3800, Evening: true)),
            (aydin, new("Computer Programming", "Vocational School", Degree.Associate, StudyLanguage.Turkish, 2500, Years: 2)),
            (aydin, new("Psychology", "Arts and Sciences", Degree.PhD, StudyLanguage.Turkish, 7000, Years: 4)),
            (bahcesehir, new("Computer Engineering", Eng, Degree.Bachelor, StudyLanguage.English, 9000, 9000, 9000, 1500)),
            (bahcesehir, new("International Relations", "Economics, Administrative and Social Sciences", Degree.Bachelor, StudyLanguage.English, 8500, 8000)),
            (bahcesehir, new("Artificial Intelligence", Eng, Degree.Master, StudyLanguage.English, 7500, Thesis: true, Years: 2)),
            (ozyegin, new("Software Engineering", "Engineering", Degree.Bachelor, StudyLanguage.English, 9500, 8800, Currency: Currency.EUR)),
            (ozyegin, new("Aviation Management", "Aviation and Aeronautical Sciences", Degree.Bachelor, StudyLanguage.English, 10500, Currency: Currency.EUR, Status: ProgramStatus.QuotaFull)),
            (ozyegin, new("Economics", "Economics", Degree.Master, StudyLanguage.English, 6000, Thesis: false, Currency: Currency.EUR, Years: 1.5m)),
            (gelisim, new("Computer Engineering", "Engineering and Architecture", Degree.Bachelor, StudyLanguage.Turkish, 4500, 4185, 2000, 2250, Status: ProgramStatus.QuotaFull)),
            (gelisim, new("Computer Engineering", Eng, Degree.Bachelor, StudyLanguage.English, 5500, 5115, 5500, 2750)),
            (gelisim, new("Graphic Design", "Fine Arts", Degree.Bachelor, StudyLanguage.Turkish, 3500, 3250, Evening: true)),
            (istinye, new("Computer Engineering", Eng, Degree.Bachelor, StudyLanguage.Turkish, 8000, 8000, 3000, 4000, Status: ProgramStatus.QuotaFull)),
            (istinye, new("Computer Engineering", Eng, Degree.Bachelor, StudyLanguage.English, 8000, 8000, 8000, 4000)),
            (istinye, new("Medicine", "Medicine", Degree.Bachelor, StudyLanguage.English, 30000, 28000, Years: 6)),
            (altinbas, new("Computer Engineering", Eng, Degree.Bachelor, StudyLanguage.English, 5100, 4800)),
            (altinbas, new("Law", "Law", Degree.Bachelor, StudyLanguage.Turkish, 280000, 250000, Currency: Currency.TRY)),
            (ankaraMedipol, new("Computer Engineering", Eng, Degree.Bachelor, StudyLanguage.English, 5000, 4500)),
            (ankaraMedipol, new("Nutrition and Dietetics", "Health Sciences", Degree.Bachelor, StudyLanguage.Turkish, 3800, 3500)),
            (bauCyprus, new("Computer Engineering", "Engineering and Architecture", Degree.Bachelor, StudyLanguage.English, 2300, 2300)),
            (bauCyprus, new("Business Administration", "Business", Degree.Bachelor, StudyLanguage.English, 2300, 2300, Distance: true)),
            (bauCyprus, new("Tourism Management", "Tourism", Degree.Associate, StudyLanguage.English, 1800, Years: 2)),
        };

        foreach (var (university, r) in catalog)
        {
            var fees = new ProgramFees(r.Currency, r.Fee, r.Advance, r.Prep, r.Deposit, r.FeesNote);
            var program = new UniversityProgram(university, r.Major, r.Degree, r.Language, fees);
            program.Update(university, r.Major, r.Faculty, r.Degree, r.Language, r.LanguageNote, fees, r.Thesis,
                r.Distance, r.Evening, r.Status, r.Years, "2026-2027", null);
            db.Programs.Add(program);
        }
    }

    private static University Add(EverestDbContext db, University university)
    {
        db.Universities.Add(university);
        return university;
    }
}
