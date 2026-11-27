using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SkillMatch.Infrastructure.Jobs.Jooble;

// Formes JSON échangées avec l'API Jooble. Simples données, sans logique :
// la transformation en offre est dans JoobleMapper.
// Format à confirmer avec la documentation reçue en même temps que la clé.

/// <summary>
/// Corps de la requête POST api/{clé}. Les nombres sont envoyés en texte,
/// comme dans les exemples de la documentation de Jooble.
/// </summary>
internal sealed record JoobleRequest(
    string Keywords,
    string Location,
    string Page,
    // Jooble écrit ce nom avec une majuscule, contrairement aux autres.
    [property: JsonPropertyName("ResultOnPage")] string ResultOnPage);

/// <summary>Réponse : seule la liste des offres nous sert.</summary>
public sealed class JoobleResponse
{
    public List<JoobleJob?>? Jobs { get; init; }
}

/// <summary>
/// Une annonce telle que Jooble la renvoie. Les champs inutiles (salaire,
/// site d'origine…) ne sont pas déclarés : ils sont ignorés à la lecture.
///
/// Chaque champ passe par <see cref="LenientStringConverter"/> : une annonce
/// au format inattendu donne un champ vide, et non une erreur qui ferait
/// perdre toute la page.
/// </summary>
public sealed class JoobleJob
{
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Id { get; init; }

    [JsonConverter(typeof(LenientStringConverter))]
    public string? Title { get; init; }

    [JsonConverter(typeof(LenientStringConverter))]
    public string? Company { get; init; }

    [JsonConverter(typeof(LenientStringConverter))]
    public string? Location { get; init; }

    /// <summary>Extrait de la description, parfois avec des balises HTML.</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Snippet { get; init; }

    /// <summary>Lien vers l'annonce d'origine.</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Link { get; init; }

    /// <summary>Type de contrat tel que l'annonce l'écrit (« Internship », « CDI »…).</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Type { get; init; }

    /// <summary>Date de mise à jour de l'annonce, en texte.</summary>
    [JsonConverter(typeof(LenientStringConverter))]
    public string? Updated { get; init; }
}

/// <summary>
/// Lit un texte avec tolérance : un nombre devient son texte (l'identifiant
/// est un nombre chez Jooble, mais on le garde en texte, comme toutes les
/// sources) ; un objet ou un tableau inattendu est sauté et donne null.
/// </summary>
public sealed class LenientStringConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.Number:
                // Le nombre tel qu'écrit : « 123 » reste « 123 », sans arrondi.
                return Encoding.UTF8.GetString(reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan);
            case JsonTokenType.True:
            case JsonTokenType.False:
                return null;
            default:
                reader.Skip();
                return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
