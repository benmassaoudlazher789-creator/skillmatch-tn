using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using SkillMatch.Core.Cv;
using SkillMatch.Core.Jobs;
using SkillMatch.Core.Users;
using SkillMatch.Infrastructure.Auth;
using SkillMatch.Infrastructure.Cv;
using SkillMatch.Infrastructure.Jobs;
using SkillMatch.Infrastructure.Jobs.Jooble;
using SkillMatch.Infrastructure.Persistence;
using SkillMatch.Infrastructure.Trainings;

namespace SkillMatch.Infrastructure;

/// <summary>
/// Enregistre les services de l'infrastructure. Program.cs n'a ainsi
/// qu'une ligne à appeler et ne connaît pas les détails d'EF Core.
/// </summary>
public static class DependencyInjection
{
    /// <summary>Nom de la clé, jamais sa valeur : la valeur vit dans user-secrets.</summary>
    public const string ConnectionStringName = "SkillMatch";

    /// <summary>Facteur BCrypt : 12 en production (appsettings.json), 4 dans les tests pour aller vite.</summary>
    public const string PasswordWorkFactorKey = "PasswordHashing:WorkFactor";

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // La chaîne est lue et contrôlée DANS ce lambda, qui ne s'exécute qu'à
        // la première création du DbContext. Pourquoi : /health et les tests
        // n'utilisent pas la base, ils doivent donc démarrer même sans chaîne.
        // Un vrai endpoint qui utilise la base, lui, échoue avec un message clair.
        services.AddDbContext<SkillMatchDbContext>(options =>
        {
            var connectionString = configuration.GetConnectionString(ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"Chaîne de connexion 'ConnectionStrings:{ConnectionStringName}' absente. " +
                    "Configurez-la avec dotnet user-secrets (voir backend/README.md).");
            }

            options.UseNpgsql(connectionString);
        });

        // Singleton : le hasher ne garde aucun état propre à une requête.
        // La configuration est lue dans le lambda, donc au premier usage :
        // les valeurs ajoutées par les tests sont déjà en place à ce moment-là.
        services.AddSingleton<IPasswordHasher>(serviceProvider =>
        {
            var value = serviceProvider.GetRequiredService<IConfiguration>()[PasswordWorkFactorKey];
            return new BcryptPasswordHasher(ParseWorkFactor(value));
        });

        // Scoped, comme le DbContext qu'il utilise : un par requête HTTP.
        services.AddScoped<AuthService>();

        // Analyse des CV. Singletons : ni l'un ni l'autre ne garde d'état
        // entre deux appels (et aucun CV n'est conservé, voir CvAnalyzer).
        services.AddSingleton<ICvTextExtractor, CvTextExtractor>();
        services.AddSingleton<CvAnalyzer>();

        // Offres. Scoped, comme le DbContext qu'ils utilisent.
        services.AddScoped<JobCatalog>();
        services.AddScoped<JobImporter>();
        // Enregistrée sous son propre type, PAS comme IJobSource : seul
        // l'import de démarrage en développement la demande (voir SampleJobSource).
        services.AddSingleton<SampleJobSource>();

        // Horloge partagée : JobCatalog (offres trop anciennes masquées) et
        // Jooble (pauses entre appels). Un test peut la remplacer. TryAdd : ne
        // remplace pas une horloge déjà enregistrée.
        services.TryAddSingleton(TimeProvider.System);

        // Source réelle Jooble. Réglages lus à la demande (Bind), donc les
        // valeurs ajoutées par les tests sont prises en compte.
        services.AddOptions<JoobleOptions>().Bind(configuration.GetSection(JoobleOptions.SectionName));
        services.AddHttpClient<JoobleJobSource>((serviceProvider, client) =>
            {
                var settings = serviceProvider.GetRequiredService<IOptions<JoobleOptions>>().Value;
                client.BaseAddress = new Uri(settings.BaseAddress);
                client.Timeout = TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 1, 120));
                // Nom générique de l'application, sans aucune donnée personnelle.
                client.DefaultRequestHeaders.UserAgent.ParseAdd("SkillMatchTN/1.0");
            })
            // Les journaux d'HttpClient écrivent l'adresse de chaque requête,
            // et cette adresse contient la clé Jooble : on les retire.
            .RemoveAllLoggers();
        // Enregistrée comme IJobSource : c'est la liste que parcourt l'import
        // planifié. Une future source s'ajoute de la même façon, en une ligne.
        services.AddTransient<IJobSource>(serviceProvider => serviceProvider.GetRequiredService<JoobleJobSource>());

        // Formations : même organisation que les offres.
        services.AddScoped<TrainingCatalog>();
        services.AddScoped<TrainingImporter>();
        // Enregistrée sous son propre type, PAS comme ITrainingSource (voir SampleTrainingSource).
        services.AddSingleton<SampleTrainingSource>();

        return services;
    }

    private static int ParseWorkFactor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return BcryptPasswordHasher.DefaultWorkFactor;
        }

        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var workFactor)
            && workFactor >= BcryptPasswordHasher.MinWorkFactor
            && workFactor <= BcryptPasswordHasher.MaxWorkFactor)
        {
            return workFactor;
        }

        throw new InvalidOperationException(
            $"'{PasswordWorkFactorKey}' doit être un entier entre {BcryptPasswordHasher.MinWorkFactor} " +
            $"et {BcryptPasswordHasher.MaxWorkFactor} (valeur actuelle : « {value} »).");
    }
}
