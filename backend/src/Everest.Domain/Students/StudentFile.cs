using Everest.Domain.Common;
using Everest.Domain.Files;

namespace Everest.Domain.Students;

public enum StudentFileKind
{
    Passport,
    NationalId,
    Photo,
    /// <summary>The high school diploma.</summary>
    Diploma,
    /// <summary>The high school grades.</summary>
    Transcript,
    BachelorDiploma,
    MasterDiploma,
    RecommendationLetter,
    LanguageCertificate,
    /// <summary>A sworn translation of any of the papers; never required.</summary>
    Translation,
    Other,
}

/// <summary>A paper in the student's file: passport scan, photo, diploma, transcript…</summary>
public class StudentFile : Entity
{
    public Guid StudentId { get; private set; }

    public Student Student { get; private set; } = null!;

    public StudentFileKind Kind { get; private set; }

    public Guid FileId { get; private set; }

    public StoredFile File { get; private set; } = null!;

    public Guid? UploadedById { get; private set; }

    /// <summary>The agent who uploaded it, if an agent did: after a move each agent keeps seeing only their own uploads.</summary>
    public Guid? AgentId { get; private set; }

    private StudentFile()
    {
    }

    public StudentFile(Student student, StudentFileKind kind, StoredFile file, Guid? uploadedById, Guid? agentId)
    {
        Student = student;
        StudentId = student.Id;
        Kind = kind;
        File = file;
        FileId = file.Id;
        UploadedById = uploadedById;
        AgentId = agentId;
    }
}
