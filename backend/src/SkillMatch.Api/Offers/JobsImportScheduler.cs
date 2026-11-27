using Microsoft.Extensions.Options;
using SkillMatch.Core.Jobs;
using SkillMatch.Infrastructure.Jobs;

namespace SkillMatch.Api.Offers;

/// <summary>
/// Import planifié des offres réelles : toutes les sources enregistrées comme
/// <see cref="IJobSource"/> (Jooble aujourd'hui), une fois au démarrage puis
/// toutes les <see cref="JobsOptions.ImportIntervalHours"/> heures.
///
/// Pourquoi planifié et non à chaque requête ? GET /offers reste rapide (il
/// lit seulement la base), fonctionne même si la source est en panne, et le
/// nombre d'appels à la source ne dépend pas du nombre de candidats : il
/// reste faible et prévisible, comme le demandent les conditions d'usage.
///
/// Un seul import à la fois : PeriodicTimer attend la fin d'un passage avant
/// de compter le suivant. Si plusieurs copies de l'API tournaient, l'index
/// unique (source, external_id) empêcherait quand même les doublons.
/// </summary>
public sealed partial class JobsImportScheduler(
    IServiceScopeFactory scopeFactory,
    IOptions<JobsOptions> options,
    TimeProvider time,
    ILogger<JobsImportScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.ScheduledImportEnabled)
        {
            return;
        }

        var startupDelay = TimeSpan.FromSeconds(Math.Clamp(settings.ImportStartupDelaySeconds, 0, 3600));
        var interval = TimeSpan.FromHours(Math.Clamp(settings.ImportIntervalHours, 1, 168));

        try
        {
            await Task.Delay(startupDelay, time, stoppingToken);

            using var timer = new PeriodicTimer(interval, time);
            do
            {
                await RunOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Arrêt normal de l'API.
        }
    }

    /// <summary>
    /// Un passage d'import. Public pour les tests : on le lance directement
    /// au lieu d'attendre le minuteur.
    /// </summary>
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var sourcesScope = scopeFactory.CreateAsyncScope();
        foreach (var source in sourcesScope.ServiceProvider.GetServices<IJobSource>())
        {
            // Double sécurité : les exemples ne sont pas enregistrés comme
            // IJobSource, mais s'ils l'étaient par erreur, ils n'iraient
            // jamais en base par cette voie (ils ne sont que pour le développement).
            if (source.IsSample)
            {
                continue;
            }

            try
            {
                // Un scope (donc un DbContext) par source : si l'enregistrement
                // d'une source échoue, ses offres en attente ne sont pas
                // réessayées avec celles de la source suivante.
                await using var scope = scopeFactory.CreateAsyncScope();
                var importer = scope.ServiceProvider.GetRequiredService<JobImporter>();
                var result = await importer.ImportAsync(source, cancellationToken);
                LogImported(logger, source.Name, result.Added, result.Updated, result.Rejected);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Une source en panne ne bloque ni les autres, ni l'API.
                LogImportFailed(logger, source.Name, ex);
            }
        }
    }

    // Seulement le nom de la source et des nombres, jamais le contenu des offres.
    [LoggerMessage(Level = LogLevel.Information,
        Message = "Import planifié « {Source} » : {Added} ajoutées, {Updated} mises à jour, {Rejected} écartées.")]
    private static partial void LogImported(ILogger logger, string source, int added, int updated, int rejected);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Import planifié « {Source} » impossible. La base est-elle démarrée ?")]
    private static partial void LogImportFailed(ILogger logger, string source, Exception exception);
}
