namespace SkillMatch.Infrastructure.Jobs.Jooble;

/// <summary>
/// Réglages de la source Jooble, lus dans la section « Jooble ».
///
/// Tout est dans appsettings.json SAUF la clé d'API : elle se range avec
/// dotnet user-secrets (voir backend/README.md), jamais dans le dépôt.
/// Les nombres sont bornés par JoobleJobSource : une faute de frappe
/// (MaxRequestsPerRun = 10000) ne peut pas inonder le service.
/// </summary>
public sealed class JoobleOptions
{
    public const string SectionName = "Jooble";

    /// <summary>Interrupteur général. Faux par défaut ; appsettings.json le met à vrai, les tests à faux.</summary>
    public bool Enabled { get; set; }

    /// <summary>Clé personnelle fournie par Jooble. Sans clé, la source ne fait aucun appel.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Adresse du service (la clé est ajoutée après « api/ »).</summary>
    public string BaseAddress { get; set; } = "https://jooble.org/";

    /// <summary>Mots-clés cherchés, un appel par mot-clé et par page.</summary>
    public string[] Keywords { get; set; } = [];

    /// <summary>Lieu cherché : la Tunisie entière par défaut.</summary>
    public string Location { get; set; } = "Tunisie";

    /// <summary>Nombre d'offres demandées par page.</summary>
    public int ResultsPerPage { get; set; } = 20;

    /// <summary>Pages lues au plus pour un mot-clé.</summary>
    public int MaxPagesPerKeyword { get; set; } = 2;

    /// <summary>Appels au plus par import, tous mots-clés confondus : protège le quota de la clé.</summary>
    public int MaxRequestsPerRun { get; set; } = 10;

    /// <summary>Pause entre deux appels, en millisecondes : on ne charge pas le service.</summary>
    public int DelayBetweenRequestsMs { get; set; } = 1000;

    /// <summary>Temps d'attente maximal d'une réponse, en secondes.</summary>
    public int TimeoutSeconds { get; set; } = 15;
}
