using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using SkillMatch.Core.Jobs;
using SkillMatch.Core.Skills;

namespace SkillMatch.Infrastructure.Jobs.Jooble;

/// <summary>
/// Transforme une annonce Jooble en <see cref="JobPosting"/>. Fonction pure,
/// sans réseau ni base : elle se teste avec de simples objets.
///
/// La description sert seulement à trouver les compétences, puis elle est
/// oubliée : elle n'est pas enregistrée. Moins de données gardées, et le
/// texte de l'annonceur reste sur son site, où mène le lien.
/// </summary>
public static partial class JoobleMapper
{
    public const string UnknownCompany = "Entreprise non précisée";
    public const string DefaultCity = "Tunisie";

    // Mots (déjà normalisés : minuscules, sans accents) qui signalent un stage.
    private static readonly HashSet<string> StageWords =
        new(["stage", "stages", "stagiaire", "stagiaires", "internship", "intern", "trainee"], StringComparer.Ordinal);

    // Suites de mots qui signalent un PFE (« projet de fin d'études » donne
    // « projet de fin d etudes » : l'apostrophe sépare les mots).
    private static readonly string[][] PfeSequences =
    [
        ["pfe"],
        ["fin", "d", "etudes"],
        ["final", "year", "project"],
    ];

    /// <summary>
    /// L'offre prête à importer, ou null si l'annonce est inutilisable (sans
    /// identifiant, sans titre ou sans lien vers l'annonce d'origine).
    /// Les autres contrôles (lien http/https, au moins une compétence…) sont
    /// ceux de <see cref="Job"/>, appliqués par JobImporter.
    /// </summary>
    /// <param name="importedAt">Date de l'import, utilisée si l'annonce n'a pas de date lisible.</param>
    public static JobPosting? ToPosting(JoobleJob job, DateTimeOffset importedAt)
    {
        ArgumentNullException.ThrowIfNull(job);

        var id = Job.CleanText(job.Id);
        var title = PlainText(job.Title);
        var link = job.Link?.Trim();
        if (id.Length == 0 || title.Length == 0 || string.IsNullOrEmpty(link))
        {
            return null;
        }

        var snippet = PlainText(job.Snippet);

        // Mêmes règles que pour un CV (même dictionnaire, mots entiers) : une
        // offre et un CV se comparent donc avec les mêmes noms.
        // Toutes « requises » (choix validé) : l'extrait ne dit pas ce qui est
        // seulement souhaité. Le score compte alors les requises pour 100 %.
        var skills = SkillDetector.Detect($"{title} {snippet}")
            .Take(Job.MaxSkillsPerJob)
            .ToArray();

        return new JobPosting(
            // L'identifiant n'est pas coupé : deux identifiants coupés pareil
            // se confondraient. Trop long, il est refusé par Job.
            ExternalId: id,
            Title: Truncate(title, Job.MaxTitleLength),
            Company: Truncate(OrDefault(PlainText(job.Company), UnknownCompany), Job.MaxCompanyLength),
            Type: DetectType(title, PlainText(job.Type)),
            City: Truncate(OrDefault(PlainText(job.Location), DefaultCity), Job.MaxCityLength),
            Url: link,
            PublishedAt: ParseDate(job.Updated, importedAt),
            RequiredSkills: skills,
            PreferredSkills: []);
    }

    /// <summary>
    /// Stage, PFE ou emploi, d'après le titre et le type de contrat de l'annonce.
    /// La description n'est volontairement pas lue : « encadrement des
    /// stagiaires » ou « diplômé avec un PFE » y apparaissent dans de vraies
    /// offres d'emploi, qui seraient mal classées.
    /// </summary>
    public static JobType DetectType(string title, string? contractType)
    {
        ArgumentNullException.ThrowIfNull(title);

        var words = TextNormalizer.Tokenize(TextNormalizer.Normalize($"{title} {contractType}"));

        // PFE d'abord : « Stage PFE » est un PFE, pas un simple stage.
        if (PfeSequences.Any(sequence => ContainsSequence(words, sequence)))
        {
            return JobType.Pfe;
        }

        return words.Any(StageWords.Contains) ? JobType.Stage : JobType.Emploi;
    }

    /// <summary>
    /// Texte brut : balises HTML retirées (Jooble met par exemple les mots
    /// cherchés en gras), entités décodées (« &amp;amp; » devient « &amp; »),
    /// espaces réduits.
    /// </summary>
    public static string PlainText(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        try
        {
            var withoutTags = HtmlTag().Replace(html, " ");
            return Job.CleanText(WebUtility.HtmlDecode(withoutTags));
        }
        catch (RegexMatchTimeoutException)
        {
            // Texte anormal : on l'abandonne plutôt que de bloquer tout l'import.
            return string.Empty;
        }
    }

    /// <summary>
    /// Coupe un texte trop long et ajoute « … ». On coupe plutôt que de
    /// refuser : un titre de 250 caractères reste une offre utile.
    /// </summary>
    public static string Truncate(string text, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= maxLength)
        {
            return text;
        }

        var cut = maxLength - 1;
        // Ne pas couper un emoji en deux (il occupe deux « char » en .NET).
        if (char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return string.Concat(text.AsSpan(0, cut).TrimEnd(), "…");
    }

    /// <summary>
    /// Date de l'annonce en UTC. Une date absente, illisible ou dans le futur
    /// est remplacée par la date de l'import : l'offre reste classée de façon
    /// raisonnable parmi les plus récentes.
    /// </summary>
    private static DateTimeOffset ParseDate(string? value, DateTimeOffset importedAt)
    {
        if (DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var date)
            && date <= importedAt)
        {
            return date;
        }

        return importedAt;
    }

    private static string OrDefault(string value, string fallback) => value.Length == 0 ? fallback : value;

    private static bool ContainsSequence(List<string> words, string[] sequence)
    {
        for (var start = 0; start + sequence.Length <= words.Count; start++)
        {
            var match = true;
            for (var k = 0; k < sequence.Length; k++)
            {
                if (!string.Equals(words[start + k], sequence[k], StringComparison.Ordinal))
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }

    // Expression compilée à la construction (GeneratedRegex). Motif simple,
    // sans retour en arrière coûteux ; le délai maximal protège quand même
    // contre un extrait géant.
    [GeneratedRegex("<[^>]*>", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HtmlTag();
}
