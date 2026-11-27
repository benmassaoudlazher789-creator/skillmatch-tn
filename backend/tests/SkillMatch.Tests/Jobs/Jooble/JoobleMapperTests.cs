using SkillMatch.Core.Jobs;
using SkillMatch.Core.Skills;
using SkillMatch.Infrastructure.Jobs.Jooble;

namespace SkillMatch.Tests.Jobs.Jooble;

/// <summary>Transformation d'une annonce Jooble en offre : fonction pure, sans réseau.</summary>
public sealed class JoobleMapperTests
{
    private static readonly DateTimeOffset ImportedAt = new(2026, 11, 27, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AnnonceComplete_ChampsRepris()
    {
        var posting = Map(new JoobleJob
        {
            Id = "123456789",
            Title = "Développeur mobile Flutter",
            Company = "Société Exemple Jooble",
            Location = "Sfax",
            Snippet = "Vous maîtrisez Flutter, Dart et Git.",
            Link = "https://example.com/offres-exemple/jooble/1",
            Updated = "2026-11-20T08:30:00.0000000",
        });

        Assert.NotNull(posting);
        Assert.Equal("123456789", posting.ExternalId);
        Assert.Equal("Développeur mobile Flutter", posting.Title);
        Assert.Equal("Société Exemple Jooble", posting.Company);
        Assert.Equal("Sfax", posting.City);
        Assert.Equal(JobType.Emploi, posting.Type);
        Assert.Equal("https://example.com/offres-exemple/jooble/1", posting.Url);
        Assert.Equal(new DateTimeOffset(2026, 11, 20, 8, 30, 0, TimeSpan.Zero), posting.PublishedAt);
    }

    [Fact]
    public void Competences_TrouveesDansTitreEtExtrait_ToutesRequises()
    {
        var posting = Map(Ad(title: "Développeur Flutter", snippet: "Connaissance de Dart et de PostgreSQL."));

        Assert.NotNull(posting);
        Assert.Contains("Flutter", posting.RequiredSkills);
        Assert.Contains("Dart", posting.RequiredSkills);
        Assert.Contains("PostgreSQL", posting.RequiredSkills);
        Assert.Empty(posting.PreferredSkills);
    }

    [Fact]
    public void Competences_LimiteesA30()
    {
        // Tous les outils du dictionnaire cités : bien plus de 30.
        var everything = string.Join(", ", SkillDictionary.Default.Select(e => e.Variants[0]));

        var posting = Map(Ad(snippet: everything));

        Assert.NotNull(posting);
        Assert.Equal(Job.MaxSkillsPerJob, posting.RequiredSkills.Count);
    }

    [Fact]
    public void Html_RetireEtEntitesDecodees()
    {
        var posting = Map(Ad(title: "<b>Développeur</b>   Flutter &amp; Dart", snippet: "<p>Flutter</p>"));

        Assert.NotNull(posting);
        Assert.Equal("Développeur Flutter & Dart", posting.Title);
    }

    [Fact]
    public void EntrepriseEtVilleVides_ValeursParDefaut()
    {
        var posting = Map(Ad(company: "  ", location: null));

        Assert.NotNull(posting);
        Assert.Equal("Entreprise non précisée", posting.Company);
        Assert.Equal("Tunisie", posting.City);
    }

    [Fact]
    public void TitreTropLong_CoupeAvecPointsDeSuspension()
    {
        var posting = Map(Ad(title: "Développeur Flutter " + new string('x', 300)));

        Assert.NotNull(posting);
        Assert.Equal(Job.MaxTitleLength, posting.Title.Length);
        Assert.EndsWith("…", posting.Title, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "Développeur Flutter", "https://example.com/a")]
    [InlineData("1", "  ", "https://example.com/a")]
    [InlineData("1", "<b></b>", "https://example.com/a")]
    [InlineData("1", "Développeur Flutter", "")]
    public void SansIdentifiantTitreOuLien_Ignoree(string? id, string title, string link)
    {
        Assert.Null(Map(new JoobleJob { Id = id, Title = title, Link = link, Snippet = "Flutter" }));
    }

    [Theory]
    [InlineData("pas une date")]
    [InlineData("")]
    [InlineData("2030-01-01T00:00:00")]
    public void DateAbsenteIllisibleOuFuture_DateDeLImport(string updated)
    {
        var posting = Map(Ad(updated: updated));

        Assert.NotNull(posting);
        Assert.Equal(ImportedAt, posting.PublishedAt);
    }

    [Theory]
    [InlineData("Stage développeur web", null, JobType.Stage)]
    [InlineData("Stagiaire data analyst", null, JobType.Stage)]
    [InlineData("Développeur .NET", "Internship", JobType.Stage)]
    [InlineData("Stage PFE : application mobile", null, JobType.Pfe)]
    [InlineData("Projet de fin d'études en IA", null, JobType.Pfe)]
    [InlineData("PROJET DE FIN D’ÉTUDES", null, JobType.Pfe)]
    [InlineData("Ingénieur logiciel", "CDI", JobType.Emploi)]
    [InlineData("Responsable de la mise en scène", null, JobType.Emploi)]
    public void Type_DeduitDuTitreEtDuContrat(string title, string? contractType, JobType expected)
    {
        Assert.Equal(expected, JoobleMapper.DetectType(title, contractType));
    }

    [Fact]
    public void Type_ExtraitIgnore()
    {
        // Une vraie offre d'emploi peut parler de stagiaires ou de PFE dans sa description.
        var posting = Map(Ad(title: "Chef de projet", snippet: "Encadrement des stagiaires et suivi des PFE. Jira."));

        Assert.NotNull(posting);
        Assert.Equal(JobType.Emploi, posting.Type);
    }

    // ---- Outils ----

    private static JobPosting? Map(JoobleJob job) => JoobleMapper.ToPosting(job, ImportedAt);

    private static JoobleJob Ad(
        string title = "Développeur Flutter",
        string snippet = "Flutter et Dart.",
        string? company = "Société Exemple Jooble",
        string? location = "Tunis",
        string updated = "2026-11-20T08:30:00") =>
        new()
        {
            Id = "42",
            Title = title,
            Snippet = snippet,
            Company = company,
            Location = location,
            Link = "https://example.com/offres-exemple/jooble/42",
            Updated = updated,
        };
}
