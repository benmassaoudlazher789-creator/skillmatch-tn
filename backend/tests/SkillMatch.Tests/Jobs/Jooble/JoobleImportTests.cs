using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkillMatch.Core.Jobs;
using SkillMatch.Infrastructure.Jobs;
using SkillMatch.Infrastructure.Jobs.Jooble;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Tests.Jobs.Jooble;

/// <summary>
/// De la réponse Jooble (simulée) jusqu'à la table jobs (SQLite en mémoire),
/// en passant par le vrai JobImporter.
/// </summary>
public sealed class JoobleImportTests(SkillMatchApiFactory factory)
    : IClassFixture<SkillMatchApiFactory>
{
    [Fact]
    public async Task ImportDeuxFois_AucunDoublon_OffresReellesAvecLien()
    {
        // Identifiants propres à ce test : la base est partagée par la classe.
        var ids = new[] { 910_001L, 910_002L };
        var source = CreateSource(JoobleTestData.Page(ids.Select(id => JoobleTestData.Job(id)).ToArray()));

        var first = await ImportAsync(source);
        var importedFirst = (await JobsAsync(ids)).Select(j => j.ImportedAt).Max();
        var second = await ImportAsync(source);

        Assert.Equal(new JobImportResult(Added: 2, Updated: 0, Rejected: 0), first);
        Assert.Equal(new JobImportResult(Added: 0, Updated: 2, Rejected: 0), second);

        var jobs = await JobsAsync(ids);
        Assert.Equal(2, jobs.Count);
        // Offres revues : la date de dernière vue avance (règle des 30 jours).
        Assert.All(jobs, job => Assert.True(job.ImportedAt >= importedFirst));
        Assert.All(jobs, job =>
        {
            Assert.Equal("jooble", job.Source);
            Assert.False(job.IsSample);
            Assert.Equal($"https://example.com/offres-exemple/jooble/{job.ExternalId}", job.Url);
            Assert.Contains(job.Skills, s => s.Name == "Flutter" && s.Importance == SkillImportance.Required);
        });
    }

    [Fact]
    public async Task AnnonceInvalide_EcarteeParLesControlesDeJob()
    {
        var source = CreateSource(JoobleTestData.Page(
            JoobleTestData.Job(920_001),
            JoobleTestData.Job(920_002, link: "javascript:alert(1)"),
            // Aucune compétence du dictionnaire : rien à comparer avec un CV.
            JoobleTestData.Job(920_003, title: "Poste polyvalent", snippet: "Bonne humeur exigée.")));

        var result = await ImportAsync(source);

        Assert.Equal(new JobImportResult(Added: 1, Updated: 0, Rejected: 2), result);
        Assert.Equal("920001", Assert.Single(await JobsAsync([920_001, 920_002, 920_003])).ExternalId);
    }

    [Fact]
    public async Task EnregistreeCommeIJobSource_CleLueDansLaConfiguration_JamaisJournalisee()
    {
        const string key = "cle-config-test-51e8";
        var handler = new FakeJoobleHandler(_ => FakeJoobleHandler.Json(JoobleTestData.EmptyPage()));
        var logs = new CapturingLoggerProvider();

        using var configured = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jooble:Enabled"] = "true",
                    ["Jooble:ApiKey"] = key,
                    // Un seul appel, quels que soient les mots-clés d'appsettings.json.
                    ["Jooble:Keywords:0"] = "flutter",
                    ["Jooble:MaxRequestsPerRun"] = "1",
                    ["Jooble:DelayBetweenRequestsMs"] = "0",
                }));
            // Le vrai client HTTP enregistré par l'API, mais avec le faux
            // gestionnaire au bout : aucune requête ne quitte la machine.
            builder.ConfigureTestServices(services =>
                services.AddHttpClient<JoobleJobSource>().ConfigurePrimaryHttpMessageHandler(() => handler));
            builder.ConfigureLogging(logging => logging.AddProvider(logs));
        });

        await using var scope = configured.Services.CreateAsyncScope();
        var source = Assert.Single(scope.ServiceProvider.GetServices<IJobSource>());
        Assert.IsType<JoobleJobSource>(source);
        Assert.False(source.IsSample);

        await source.FetchAsync(TestContext.Current.CancellationToken);

        var (uri, _) = Assert.Single(handler.Requests);
        Assert.Equal($"https://jooble.org/api/{key}", uri.ToString());
        // Ni nos messages, ni ceux d'HttpClient (retirés) ne citent la clé.
        Assert.DoesNotContain(logs.Messages, m => m.Contains(key, StringComparison.Ordinal));
    }

    // ---- Outils ----

    private static JoobleJobSource CreateSource(string page)
    {
        // Même page à chaque appel : la source peut servir à plusieurs imports
        // de suite (un mot-clé, une page, donc un appel par import).
        var handler = new FakeJoobleHandler(_ => FakeJoobleHandler.Json(page));
        var settings = new JoobleOptions
        {
            Enabled = true,
            ApiKey = "cle-de-test",
            Keywords = ["flutter"],
            MaxPagesPerKeyword = 1,
            DelayBetweenRequestsMs = 0,
        };

        return new JoobleJobSource(
            new HttpClient(handler) { BaseAddress = new Uri("https://jooble.test/") },
            Options.Create(settings),
            TimeProvider.System,
            NullLogger<JoobleJobSource>.Instance);
    }

    private async Task<JobImportResult> ImportAsync(IJobSource source)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var importer = scope.ServiceProvider.GetRequiredService<JobImporter>();
        return await importer.ImportAsync(source, TestContext.Current.CancellationToken);
    }

    private async Task<List<Job>> JobsAsync(long[] ids)
    {
        var externalIds = ids.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SkillMatchDbContext>();
        return await db.Jobs
            .AsNoTracking()
            .Include(j => j.Skills)
            .Where(j => j.Source == JoobleJobSource.SourceName && externalIds.Contains(j.ExternalId))
            .ToListAsync(TestContext.Current.CancellationToken);
    }
}
