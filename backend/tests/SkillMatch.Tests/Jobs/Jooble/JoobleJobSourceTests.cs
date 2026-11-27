using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SkillMatch.Infrastructure.Jobs.Jooble;

namespace SkillMatch.Tests.Jobs.Jooble;

/// <summary>
/// Source Jooble avec des réponses simulées (<see cref="FakeJoobleHandler"/>) :
/// aucun appel réseau.
/// </summary>
public sealed class JoobleJobSourceTests
{
    // Fausse clé, reconnaissable : elle ne doit apparaître dans aucun journal.
    private const string FakeKey = "cle-de-test-7f3a9c";

    [Fact]
    public async Task SansCle_AucunAppel()
    {
        var handler = new FakeJoobleHandler(_ => FakeJoobleHandler.Json(JoobleTestData.Page(JoobleTestData.Job(1))));
        var source = CreateSource(handler, o => o.ApiKey = "  ");

        var postings = await source.FetchAsync(TestContext.Current.CancellationToken);

        Assert.Empty(postings);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Desactivee_AucunAppel()
    {
        var handler = new FakeJoobleHandler(_ => FakeJoobleHandler.Json(JoobleTestData.Page(JoobleTestData.Job(1))));
        var source = CreateSource(handler, o => o.Enabled = false);

        var postings = await source.FetchAsync(TestContext.Current.CancellationToken);

        Assert.Empty(postings);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Pages_LuesJusquALaPageVide()
    {
        var handler = new FakeJoobleHandler(call => call switch
        {
            1 => FakeJoobleHandler.Json(JoobleTestData.Page(JoobleTestData.Job(1), JoobleTestData.Job(2))),
            2 => FakeJoobleHandler.Json(JoobleTestData.Page(JoobleTestData.Job(3))),
            _ => FakeJoobleHandler.Json(JoobleTestData.EmptyPage()),
        });
        var source = CreateSource(handler, o => o.MaxPagesPerKeyword = 5);

        var postings = await source.FetchAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "1", "2", "3" }, postings.Select(p => p.ExternalId));
        // Pages 1, 2, puis la page 3 vide : on s'arrête là, pas de page 4.
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task Requete_AdresseEtCorpsAttendus()
    {
        var handler = new FakeJoobleHandler(_ => FakeJoobleHandler.Json(JoobleTestData.EmptyPage()));
        var source = CreateSource(handler, o => o.ResultsPerPage = 15);

        await source.FetchAsync(TestContext.Current.CancellationToken);

        var (uri, body) = Assert.Single(handler.Requests);
        Assert.Equal($"https://jooble.test/api/{FakeKey}", uri.ToString());
        Assert.Equal("flutter", body.GetProperty("keywords").GetString());
        Assert.Equal("Tunisie", body.GetProperty("location").GetString());
        Assert.Equal("1", body.GetProperty("page").GetString());
        Assert.Equal("15", body.GetProperty("ResultOnPage").GetString());
    }

    [Fact]
    public async Task LimiteDeRequetes_Respectee()
    {
        var handler = new FakeJoobleHandler(call =>
            FakeJoobleHandler.Json(JoobleTestData.Page(JoobleTestData.Job(call))));
        var source = CreateSource(handler, o =>
        {
            o.Keywords = ["flutter", "react", "python"];
            o.MaxPagesPerKeyword = 2;
            o.MaxRequestsPerRun = 3;
        });

        var postings = await source.FetchAsync(TestContext.Current.CancellationToken);

        // 3 mots-clés × 2 pages = 6 appels possibles, mais 3 au plus.
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(3, postings.Count);
    }

    [Fact]
    public async Task Reponse429_ArretSansNouvelEssai_CeQuiEstLuEstGarde()
    {
        var handler = new FakeJoobleHandler(call => call == 1
            ? FakeJoobleHandler.Json(JoobleTestData.Page(JoobleTestData.Job(1)))
            : FakeJoobleHandler.Status(HttpStatusCode.TooManyRequests));
        var source = CreateSource(handler, o =>
        {
            o.Keywords = ["flutter", "react"];
            o.MaxPagesPerKeyword = 3;
        });

        var postings = await source.FetchAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("1", Assert.Single(postings).ExternalId);
    }

    [Theory]
    [InlineData("erreur-serveur")]
    [InlineData("reseau")]
    [InlineData("json-invalide")]
    [InlineData("page-html")]
    public async Task Panne_ListeVideSansException(string panne)
    {
        var handler = new FakeJoobleHandler(_ => panne switch
        {
            "erreur-serveur" => FakeJoobleHandler.Status(HttpStatusCode.InternalServerError),
            "reseau" => throw new HttpRequestException("Panne simulée"),
            "json-invalide" => FakeJoobleHandler.Json("{ \"jobs\": [ { \"id\": "),
            _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html>Erreur</html>", System.Text.Encoding.UTF8, "text/html"),
            },
        });
        var source = CreateSource(handler);

        var postings = await source.FetchAsync(TestContext.Current.CancellationToken);

        Assert.Empty(postings);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task AnnonceInutilisable_IgnoreeSansPerdreLaPage()
    {
        // Identifiant en texte, annonce sans lien, élément null et champ au
        // format inattendu (un objet à la place du titre) : seule la première passe.
        const string json = """
            { "jobs": [
                { "id": "abc", "title": "Développeur Flutter", "link": "https://example.com/a", "snippet": "Flutter" },
                { "id": 2, "title": "Sans lien", "snippet": "Flutter" },
                null,
                { "id": 3, "title": { "inattendu": true }, "link": "https://example.com/c" }
            ] }
            """;
        var handler = new FakeJoobleHandler(call => call == 1
            ? FakeJoobleHandler.Json(json)
            : FakeJoobleHandler.Json(JoobleTestData.EmptyPage()));
        var source = CreateSource(handler);

        var postings = await source.FetchAsync(TestContext.Current.CancellationToken);

        Assert.Equal("abc", Assert.Single(postings).ExternalId);
    }

    [Fact]
    public async Task Cle_JamaisDansLesJournaux()
    {
        var logs = new CapturingLoggerProvider();
        var responses = new FakeJoobleHandler(call => call switch
        {
            1 => FakeJoobleHandler.Json(JoobleTestData.Page(JoobleTestData.Job(1))),
            2 => throw new HttpRequestException($"Panne simulée vers https://jooble.test/api/{FakeKey}"),
            _ => FakeJoobleHandler.Status(HttpStatusCode.TooManyRequests),
        });
        var source = CreateSource(responses, o => o.Keywords = ["flutter", "react"], logs);

        await source.FetchAsync(TestContext.Current.CancellationToken);

        Assert.NotEmpty(logs.Messages);
        Assert.DoesNotContain(logs.Messages, m => m.Contains(FakeKey, StringComparison.Ordinal));
    }

    // ---- Outils ----

    private static JoobleJobSource CreateSource(
        FakeJoobleHandler handler,
        Action<JoobleOptions>? configure = null,
        CapturingLoggerProvider? logs = null)
    {
        var settings = new JoobleOptions
        {
            Enabled = true,
            ApiKey = FakeKey,
            Keywords = ["flutter"],
            MaxPagesPerKeyword = 1,
            MaxRequestsPerRun = 10,
            // Pas de pause : les tests restent rapides.
            DelayBetweenRequestsMs = 0,
        };
        configure?.Invoke(settings);

        // Adresse « .test » : domaine réservé, qui ne mène nulle part. De toute
        // façon, le faux gestionnaire répond avant tout accès au réseau.
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://jooble.test/") };

        // Fabrique de journaux non libérée ici : la source s'en sert après le
        // retour de cette méthode. Elle ne tient aucune ressource système.
        ILogger<JoobleJobSource> logger = logs is null
            ? Microsoft.Extensions.Logging.Abstractions.NullLogger<JoobleJobSource>.Instance
            : new LoggerFactory([logs]).CreateLogger<JoobleJobSource>();

        return new JoobleJobSource(http, Options.Create(settings), TimeProvider.System, logger);
    }
}
