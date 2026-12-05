using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace ScoutLink.Ui;

/// <summary>
/// Traduction de l'interface. Le texte source est le français : <c>L.T("Tableau de bord")</c> renvoie
/// la traduction de la langue active si elle existe, sinon le texte français (jamais de texte vide).
/// Les traductions sont embarquées dans l'exécutable (Ui/Traductions/&lt;code&gt;.json : « français » → « traduction »).
/// La langue est choisie dans les Paramètres et s'applique au redémarrage (toute l'interface est construite en C#).
/// </summary>
public static class L
{
    public static readonly (string Code, string Nom)[] Langues = { ("fr", "Français"), ("en", "English") };

    private static Dictionary<string, string> _table = new(StringComparer.Ordinal);

    /// <summary>Code de la langue active (« fr » ou « en »).</summary>
    public static string Code { get; private set; } = "fr";

    public static CultureInfo Culture => CultureInfo.GetCultureInfo(Code == "en" ? "en-GB" : "fr-FR");

    /// <summary>Langue par défaut : celle de Windows si elle est disponible, sinon l'anglais.</summary>
    public static string ParDefaut() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr" ? "fr" : "en";

    public static void Initialiser(string? code)
    {
        Code = Langues.Any(l => l.Code == code) ? code! : ParDefaut();
        _table = Code == "fr" ? new(StringComparer.Ordinal) : Charger(Code);
    }

    /// <summary>Traduit un texte d'interface (texte source en français).</summary>
    public static string T(string fr) =>
        fr.Length > 0 && _table.TryGetValue(fr, out var t) && t.Length > 0 ? t : fr;

    /// <summary>Traduit un modèle composite puis le formate : <c>L.F("{0} joueurs", n)</c>.</summary>
    public static string F(string frModele, params object?[] valeurs) =>
        string.Format(Culture, T(frModele), valeurs);

    /// <summary>Table d'une langue (utilisée par les tests de complétude).</summary>
    public static Dictionary<string, string> Charger(string code)
    {
        var asm = Assembly.GetExecutingAssembly();
        string? nom = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(".Traductions." + code + ".json", StringComparison.OrdinalIgnoreCase));
        if (nom == null) return new(StringComparer.Ordinal);
        try
        {
            using var flux = asm.GetManifestResourceStream(nom)!;
            return JsonSerializer.Deserialize<Dictionary<string, string>>(flux) is { } d
                ? new Dictionary<string, string>(d, StringComparer.Ordinal)
                : new(StringComparer.Ordinal);
        }
        catch (JsonException ex)
        {
            Journal.Erreur("Traductions illisibles (" + code + ")", ex);
            return new(StringComparer.Ordinal);
        }
    }
}
