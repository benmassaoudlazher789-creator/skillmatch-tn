using System.Net;
using System.Text;
using System.Text.Json;

namespace SkillMatch.Tests.Jobs.Jooble;

/// <summary>
/// Remplace le réseau : HttpClient lui passe chaque requête, il renvoie la
/// réponse choisie par le test et garde une trace de ce qui a été demandé.
/// Aucun appel ne sort de la machine.
/// </summary>
internal sealed class FakeJoobleHandler(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
{
    /// <summary>Requêtes reçues, dans l'ordre : adresse et corps JSON.</summary>
    public List<(Uri Uri, JsonElement Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var text = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.RequestUri!, JsonDocument.Parse(text).RootElement.Clone()));

        // Numéro de l'appel, à partir de 1 : le test choisit sa réponse page par page.
        return respond(Requests.Count);
    }

    public static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Status(HttpStatusCode status) => new(status);
}

/// <summary>Réponses Jooble fictives, au format de l'API. Entreprises et liens d'exemple.</summary>
internal static class JoobleTestData
{
    /// <summary>Une annonce fictive ; l'identifiant est un nombre, comme chez Jooble.</summary>
    public static object Job(
        long id,
        string title = "Développeur mobile Flutter",
        string snippet = "Vous maîtrisez <b>Flutter</b> et Dart, ainsi que Git.",
        string company = "Société Exemple Jooble",
        string location = "Tunis",
        string link = "",
        string type = "",
        string updated = "2026-11-20T08:30:00.0000000") =>
        new
        {
            id,
            title,
            location,
            snippet,
            salary = "",
            source = "exemple",
            type,
            link = link.Length > 0 ? link : $"https://example.com/offres-exemple/jooble/{id}",
            company,
            updated,
        };

    public static string Page(params object[] jobs) =>
        JsonSerializer.Serialize(new { totalCount = jobs.Length, jobs });

    public static string EmptyPage() => Page();
}

/// <summary>Horloge figée : le test choisit « maintenant ».</summary>
internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
