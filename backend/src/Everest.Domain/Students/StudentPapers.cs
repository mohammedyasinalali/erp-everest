using Everest.Domain.Universities;

namespace Everest.Domain.Students;

/// <summary>The papers a student's file needs before applying, by the degree they apply for.</summary>
public static class StudentPapers
{
    private static readonly StudentFileKind[] Basic =
    [
        StudentFileKind.Passport,
        StudentFileKind.NationalId,
        StudentFileKind.Diploma,
        StudentFileKind.Transcript,
    ];

    private static readonly StudentFileKind[] Master =
        [.. Basic, StudentFileKind.BachelorDiploma, StudentFileKind.RecommendationLetter];

    private static readonly StudentFileKind[] PhD = [.. Master, StudentFileKind.MasterDiploma];

    /// <summary>Translations are never required.</summary>
    public static IReadOnlyList<StudentFileKind> Required(Degree degree) => degree switch
    {
        Degree.Master => Master,
        Degree.PhD => PhD,
        _ => Basic,
    };

    public static List<StudentFileKind> Missing(Degree degree, IEnumerable<StudentFileKind> onFile) =>
        Required(degree).Except(onFile).ToList();
}
