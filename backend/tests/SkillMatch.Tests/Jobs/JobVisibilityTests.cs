using Microsoft.Extensions.DependencyInjection;
using SkillMatch.Core.Jobs;
using SkillMatch.Infrastructure.Jobs;
using SkillMatch.Infrastructure.Persistence;
using SkillMatch.Tests.Jobs.Jooble;

namespace SkillMatch.Tests.Jobs;

/// <summary>Une vraie offre non revue par un import depuis 30 jours n'est plus proposée.</summary>
public sealed class JobVisibilityTests(SkillMatchApiFactory factory)
    : IClassFixture<SkillMatchApiFactory>
{
    [Fact]
    public void OffreReelle_VisibleJusquA30Jours()
    {
        var job = Job.FromPosting("test", isSample: false, JobTestData.Posting());

        Assert.True(job.IsVisibleAt(job.ImportedAt.AddDays(Job.MaxDaysWithoutImport)));
        Assert.False(job.IsVisibleAt(job.ImportedAt.AddDays(Job.MaxDaysWithoutImport).AddMinutes(1)));
    }

    [Fact]
    public void OffreDExemple_ToujoursVisible()
    {
        var job = Job.FromPosting("test", isSample: true, JobTestData.Posting());

        Assert.True(job.IsVisibleAt(job.ImportedAt.AddDays(365)));
    }

    [Fact]
    public async Task Catalogue_MasqueLesOffresReellesTropAnciennes()
    {
        var ct = TestContext.Current.CancellationToken;
        var real = $"test-{Guid.NewGuid():N}";

        await using (var importScope = factory.Services.CreateAsyncScope())
        {
            var importer = importScope.ServiceProvider.GetRequiredService<JobImporter>();
            await importer.ImportAsync(new TestJobSource(real, JobTestData.Posting("a")), ct);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SkillMatchDbContext>();
        var now = DateTimeOffset.UtcNow;

        var soon = await new JobCatalog(db, new FixedTimeProvider(now.AddDays(29))).ListAsync(ct);
        var later = await new JobCatalog(db, new FixedTimeProvider(now.AddDays(31))).ListAsync(ct);

        Assert.Contains(soon, j => j.Source == real);
        Assert.DoesNotContain(later, j => j.Source == real);
    }
}
