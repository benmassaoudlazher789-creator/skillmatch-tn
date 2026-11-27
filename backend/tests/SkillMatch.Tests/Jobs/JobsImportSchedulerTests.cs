using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using SkillMatch.Api.Offers;
using SkillMatch.Core.Jobs;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Tests.Jobs;

/// <summary>
/// Un passage de l'import planifié, lancé directement (RunOnceAsync) au lieu
/// d'attendre le minuteur. Les sources sont des sources de test : aucun réseau.
/// </summary>
public sealed class JobsImportSchedulerTests(SkillMatchApiFactory factory)
    : IClassFixture<SkillMatchApiFactory>
{
    [Fact]
    public async Task UnPassage_ImporteChaqueSource_UneSourceEnPanneNeBloquePasLesAutres()
    {
        var first = $"test-{Guid.NewGuid():N}";
        var second = $"test-{Guid.NewGuid():N}";
        var sample = $"test-{Guid.NewGuid():N}";

        using var withSources = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IJobSource>();
                services.AddSingleton<IJobSource>(new TestJobSource(first, JobTestData.Posting("a")));
                services.AddSingleton<IJobSource>(new FailingJobSource());
                services.AddSingleton<IJobSource>(new TestJobSource(second, JobTestData.Posting("b")));
                services.AddSingleton<IJobSource>(new SampleLikeJobSource(sample));
            }));

        var scheduler = withSources.Services.GetServices<IHostedService>().OfType<JobsImportScheduler>().Single();
        await scheduler.RunOnceAsync(TestContext.Current.CancellationToken);

        await using var scope = withSources.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SkillMatchDbContext>();
        var sources = await db.Jobs
            .Where(j => j.Source == first || j.Source == second || j.Source == sample)
            .Select(j => j.Source)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.Contains(first, sources);
        Assert.Contains(second, sources);
        // Une source d'exemple n'est jamais importée par l'import planifié.
        Assert.DoesNotContain(sample, sources);
    }

    private sealed class FailingJobSource : IJobSource
    {
        public string Name => "test-en-panne";

        public bool IsSample => false;

        public Task<IReadOnlyList<JobPosting>> FetchAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Panne simulée.");
    }

    private sealed class SampleLikeJobSource(string name) : IJobSource
    {
        public string Name => name;

        public bool IsSample => true;

        public Task<IReadOnlyList<JobPosting>> FetchAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JobPosting>>([JobTestData.Posting("exemple")]);
    }
}
