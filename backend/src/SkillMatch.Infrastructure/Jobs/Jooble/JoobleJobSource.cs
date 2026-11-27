using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SkillMatch.Core.Jobs;

namespace SkillMatch.Infrastructure.Jobs.Jooble;

/// <summary>
/// Source d'offres réelles : l'API de Jooble, choisie parce qu'elle couvre la
/// Tunisie (Adzuna ne la couvre pas).
///
/// Elle n'est appelée que par l'import planifié (JobsImportScheduler), jamais
/// pendant une requête du candidat : GET /offers lit seulement la base.
///
/// Règles de prudence envers le service :
/// - au plus <see cref="JoobleOptions.MaxRequestsPerRun"/> appels par import,
///   avec une pause entre deux appels ;
/// - arrêt immédiat sur une réponse 429 (trop de requêtes) ou une erreur,
///   sans nouvel essai : on réessaiera au prochain import ;
/// - sans clé, aucun appel.
///
/// La clé fait partie de l'adresse appelée (api/{clé}). Elle n'est donc
/// jamais écrite dans un journal : nos messages ne citent que des nombres,
/// et les journaux d'HttpClient (qui citent l'adresse) sont retirés à
/// l'enregistrement (voir DependencyInjection).
/// </summary>
public sealed partial class JoobleJobSource(
    HttpClient http,
    IOptions<JoobleOptions> options,
    TimeProvider time,
    ILogger<JoobleJobSource> logger) : IJobSource
{
    public const string SourceName = "jooble";

    // Bornes des réglages : même une configuration erronée reste raisonnable.
    private const int MaxPagesLimit = 10;
    private const int MaxRequestsLimit = 100;
    private const int MaxResultsPerPage = 100;
    private const int MaxDelayMs = 60_000;

    // Noms JSON en camelCase et lecture insensible à la casse.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string Name => SourceName;

    public bool IsSample => false;

    public async Task<IReadOnlyList<JobPosting>> FetchAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            LogDisabled(logger);
            return [];
        }

        if (string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            LogMissingKey(logger);
            return [];
        }

        // Escape : un caractère spécial dans la clé ne peut pas changer l'adresse appelée.
        var path = $"api/{Uri.EscapeDataString(settings.ApiKey.Trim())}";
        var keywords = settings.Keywords
            .Select(Job.CleanText)
            .Where(k => k.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var location = Job.CleanText(settings.Location);
        var maxPages = Math.Clamp(settings.MaxPagesPerKeyword, 1, MaxPagesLimit);
        var maxRequests = Math.Clamp(settings.MaxRequestsPerRun, 1, MaxRequestsLimit);
        var perPage = Math.Clamp(settings.ResultsPerPage, 1, MaxResultsPerPage);
        var delay = TimeSpan.FromMilliseconds(Math.Clamp(settings.DelayBetweenRequestsMs, 0, MaxDelayMs));

        var postings = new List<JobPosting>();
        int requests = 0, skipped = 0;

        foreach (var keyword in keywords)
        {
            for (var page = 1; page <= maxPages; page++)
            {
                if (requests >= maxRequests)
                {
                    LogRequestLimitReached(logger, maxRequests);
                    LogFetched(logger, requests, postings.Count, skipped);
                    return postings;
                }

                if (requests > 0 && delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, time, cancellationToken);
                }

                requests++;
                var request = new JoobleRequest(
                    keyword,
                    location,
                    page.ToString(CultureInfo.InvariantCulture),
                    perPage.ToString(CultureInfo.InvariantCulture));
                var jobs = await FetchPageAsync(path, request, cancellationToken);

                // null : service indisponible ou limite atteinte. On garde ce
                // qui a déjà été lu et on s'arrête là pour cet import.
                if (jobs is null)
                {
                    LogFetched(logger, requests, postings.Count, skipped);
                    return postings;
                }

                // Page vide : plus rien pour ce mot-clé, on passe au suivant.
                if (jobs.Count == 0)
                {
                    break;
                }

                var now = time.GetUtcNow();
                foreach (var job in jobs)
                {
                    var posting = job is null ? null : JoobleMapper.ToPosting(job, now);
                    if (posting is null)
                    {
                        skipped++;
                    }
                    else
                    {
                        postings.Add(posting);
                    }
                }
            }
        }

        LogFetched(logger, requests, postings.Count, skipped);
        return postings;
    }

    /// <summary>Les annonces d'une page, une liste vide s'il n'y en a plus, ou null s'il faut arrêter.</summary>
    private async Task<List<JoobleJob?>?> FetchPageAsync(
        string path,
        JoobleRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(path, request, JsonOptions, cancellationToken);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                LogRateLimited(logger);
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                LogHttpError(logger, (int)response.StatusCode);
                return null;
            }

            var body = await response.Content.ReadFromJsonAsync<JoobleResponse>(JsonOptions, cancellationToken);
            return body?.Jobs ?? [];
        }
        // Les exceptions ne sont pas passées au journal : leur texte pourrait
        // citer l'adresse appelée, donc la clé. Le type de panne suffit.
        catch (HttpRequestException)
        {
            LogUnreachable(logger);
            return null;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Annulé sans qu'on l'ait demandé : c'est le délai d'attente d'HttpClient.
            LogTimeout(logger);
            return null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Réponse qui n'est pas le JSON attendu (page d'erreur HTML…).
            LogInvalidResponse(logger);
            return null;
        }
    }

    // Messages compilés à l'avance (LoggerMessage), seulement des nombres :
    // ni la clé, ni le contenu des annonces.
    [LoggerMessage(Level = LogLevel.Information,
        Message = "Source Jooble désactivée (Jooble:Enabled) : aucun appel.")]
    private static partial void LogDisabled(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Clé Jooble absente : aucun appel. Rangez-la avec dotnet user-secrets (voir backend/README.md).")]
    private static partial void LogMissingKey(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Limite de {MaxRequests} appels Jooble atteinte pour cet import.")]
    private static partial void LogRequestLimitReached(ILogger logger, int maxRequests);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Jooble répond « trop de requêtes » (429) : import arrêté, nouvel essai au prochain passage.")]
    private static partial void LogRateLimited(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Jooble répond avec le code {StatusCode} : import arrêté.")]
    private static partial void LogHttpError(ILogger logger, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Jooble injoignable : import arrêté.")]
    private static partial void LogUnreachable(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Jooble ne répond pas à temps : import arrêté.")]
    private static partial void LogTimeout(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Réponse Jooble illisible : import arrêté.")]
    private static partial void LogInvalidResponse(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Jooble : {Requests} appels, {Postings} annonces lues, {Skipped} inutilisables.")]
    private static partial void LogFetched(ILogger logger, int requests, int postings, int skipped);
}
