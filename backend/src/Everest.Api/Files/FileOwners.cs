using Everest.Api.Audit;
using Everest.Domain.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Files;

/// <summary>
/// Whose a stored file is, for the activity log (R10-03): the record a reader can open, what kind of paper the file is
/// there, and the record's name. A file on two records goes with the first one found, the student's before the rest.
/// </summary>
internal static class FileOwners
{
    public static async Task<Download> OfAsync(EverestDbContext db, StoredFile file)
    {
        var id = file.Id;
        Download On(string type, Guid record, string paper, string label, string? name = null) => new(type, record, name ?? file.FileName, paper, label, id);

        if (await db.StudentFiles.AsNoTracking().Where(f => f.FileId == id)
                .Select(f => new { f.StudentId, f.Student.FullName, f.Student.Code, f.Kind }).FirstOrDefaultAsync() is { } paper)
        {
            return On("Student", paper.StudentId, paper.Kind.ToString(), Student(paper.FullName, paper.Code));
        }

        if (await (from f in db.ApplicationFiles.AsNoTracking()
                   join a in db.Applications on f.ApplicationId equals a.Id
                   where f.FileId == id
                   select new { a.Id, a.Code, a.Student.FullName, f.Kind }).FirstOrDefaultAsync() is { } letter)
        {
            return On("Application", letter.Id, letter.Kind.ToString(), $"{letter.Code} · {letter.FullName}");
        }

        if (await db.PaymentReceipts.AsNoTracking().Where(r => r.FileId == id)
                .Select(r => new { r.Installment.Enrollment.StudentId, r.Installment.Enrollment.Student.FullName, r.Installment.Enrollment.Student.Code })
                .FirstOrDefaultAsync() is { } receipt)
        {
            return On("Student", receipt.StudentId, "PaymentReceipt", Student(receipt.FullName, receipt.Code));
        }

        if (await (from f in db.InstallmentFundings.AsNoTracking()
                   join s in db.Students on f.StudentId equals s.Id
                   where f.AgreementFileId == id
                   select new { s.Id, s.FullName, s.Code }).FirstOrDefaultAsync() is { } advance)
        {
            return On("Student", advance.Id, "AdvanceAgreement", Student(advance.FullName, advance.Code));
        }

        if (await db.AgentDocuments.AsNoTracking().Where(d => d.FileId == id)
                .Select(d => new { d.AgentId, d.Agent.FullName, d.Type }).FirstOrDefaultAsync() is { } agentPaper)
        {
            return On("Agent", agentPaper.AgentId, agentPaper.Type.ToString(), agentPaper.FullName);
        }

        if (await db.DocumentVersions.AsNoTracking().Where(v => v.FileId == id)
                .Select(v => new { v.DocumentId, Document = v.Document.Number, v.Document.Title, v.Document.Category, v.Document.IsSecret, v.Number, v.StartsOn })
                .FirstOrDefaultAsync() is { } version)
        {
            // The log is read by people the secret archive is closed to: a document's file goes by the name it is handed
            // out under, never the one it was uploaded with, and a secret document by its code alone.
            var code = $"DOC-{version.Document:D6}";
            return On("Document", version.DocumentId, $"v{version.Number}", version.IsSecret ? code : $"{code} · {version.Title}",
                FileEndpoints.DocumentFileName(version.Document, version.Number, version.Category, version.StartsOn, file.FileName));
        }

        if (await (from e in db.CommissionEvidence.AsNoTracking()
                   join c in db.PartnerCommissions on e.CommissionId equals c.Id
                   where e.FileId == id
                   select new { c.Id, c.Application.Code, c.Application.Student.FullName, e.Condition }).FirstOrDefaultAsync() is { } proof)
        {
            return On("PartnerCommission", proof.Id, proof.Condition.ToString(), $"{proof.Code} · {proof.FullName}");
        }

        if (await (from f in db.CommissionClaimFiles.AsNoTracking()
                   join claim in db.CommissionClaims on f.ClaimId equals claim.Id
                   join c in db.PartnerCommissions on claim.CommissionId equals c.Id
                   where f.FileId == id
                   select new { c.Id, c.Application.Code, c.Application.Student.FullName }).FirstOrDefaultAsync() is { } claimPaper)
        {
            return On("PartnerCommission", claimPaper.Id, "ClaimAttachment", $"{claimPaper.Code} · {claimPaper.FullName}");
        }

        if (await (from a in db.Allocations.AsNoTracking()
                   join o in db.Obligations on a.TargetId equals o.Id
                   where a.AuthorizationFileId == id
                   select new { o.Id, o.PartyName }).FirstOrDefaultAsync() is { } settlement)
        {
            return On("Obligation", settlement.Id, "Authorization", settlement.PartyName);
        }

        if (await (from m in db.CashMovements.AsNoTracking()
                   join l in db.CashLocations on (m.FromId ?? m.ToId) equals l.Id
                   where m.EvidenceFileId == id
                   select new { l.Id, l.Name }).FirstOrDefaultAsync() is { } movement)
        {
            return On("CashLocation", movement.Id, "MovementProof", movement.Name);
        }

        if (await db.Agents.AsNoTracking().Where(a => a.LogoFileId == id).Select(a => new { a.Id, a.FullName }).FirstOrDefaultAsync() is { } agent)
        {
            return On("Agent", agent.Id, "Logo", agent.FullName);
        }

        if (await db.Universities.AsNoTracking().Where(u => u.LogoFileId == id).Select(u => new { u.Id, u.Name }).FirstOrDefaultAsync() is { } university)
        {
            return On("University", university.Id, "Logo", university.Name);
        }

        // On no record of its own (the company's logo): the file by itself, with its name.
        return new Download("File", id, file.FileName, null, null);
    }

    public static string Student(string fullName, string code) => $"{fullName} · {code}";
}
