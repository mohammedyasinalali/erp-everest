using Everest.Domain.Common;
using Everest.Domain.Documents;
using Everest.Domain.Files;

namespace Everest.Domain.Tests;

/// <summary>Links, cloud versions and the secret archive (R10-01, R10-02).</summary>
public class DocumentArchiveTests
{
    private static readonly DateOnly Today = new(2026, 11, 16);
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Ceo = Guid.NewGuid();
    private static readonly Guid Deputy = Guid.NewGuid();

    private static Document Receipt()
    {
        var document = Document.Receipt("إيصال دفعة جماعية");
        document.AddVersion(Today, null, new StoredFile("r.pdf", "application/pdf", 10, $"documents/{Guid.NewGuid()}"), Ceo);
        return document;
    }

    [Fact]
    public void One_document_links_to_many_students_once_each()
    {
        var document = Receipt();
        var students = Enumerable.Range(0, 40).Select(_ => Guid.NewGuid()).ToList();

        Assert.All(students, s => Assert.True(document.LinkTo(DocumentLinkKind.Student, s, Ceo)));
        Assert.False(document.LinkTo(DocumentLinkKind.Student, students[0], Ceo));

        Assert.Equal(40, document.Links.Count);
        Assert.True(document.Unlink(document.Links.First().Id));
        Assert.Equal(39, document.Links.Count);
    }

    [Fact]
    public void A_cloud_link_must_be_https_and_keeps_the_version_history()
    {
        var document = Receipt();

        Assert.Throws<DomainException>(() => document.AddLinkedVersion(Today, null, "http://drive.example.com/x", Ceo));
        Assert.Throws<DomainException>(() => document.AddLinkedVersion(Today, null, "ملف على الدرايف", Ceo));
        var linked = document.AddLinkedVersion(Today, null, " https://drive.example.com/f/1 ", Ceo);

        Assert.Equal(2, linked.Number);
        Assert.Null(linked.FileId);
        Assert.Equal("https://drive.example.com/f/1", linked.ExternalUrl);
        Assert.Same(linked, document.Current);
    }

    [Fact]
    public void A_grant_names_a_secret_document_another_person_and_an_end()
    {
        var document = Receipt();
        Assert.Throws<DomainException>(() => new DocumentGrant(document, Deputy, Ceo, Now, Now.AddDays(1), null));

        document.SetSecret(true);
        Assert.Throws<DomainException>(() => new DocumentGrant(document, Ceo, Ceo, Now, Now.AddDays(1), null));
        Assert.Throws<DomainException>(() => new DocumentGrant(document, Deputy, Ceo, Now, Now, null));
        Assert.Throws<DomainException>(() => new DocumentGrant(document, Deputy, Ceo, Now, Now.AddDays(DocumentGrant.MaxDays + 1), null));

        var grant = new DocumentGrant(document, Deputy, Ceo, Now, Now.AddDays(2), "مراجعة");
        Assert.True(grant.InForce(Now.AddDays(1)));
        Assert.False(grant.InForce(Now.AddDays(2)));

        grant.Revoke(Ceo, Now.AddHours(1));
        Assert.False(grant.InForce(Now.AddHours(2)));
        Assert.Throws<DomainException>(() => grant.Revoke(Ceo, Now.AddHours(3)));
    }
}
