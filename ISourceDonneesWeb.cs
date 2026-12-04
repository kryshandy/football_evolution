using System.Text.Json.Serialization;

/// <summary>Résultat normalisé d'une source de données web.</summary>
public record SourceResult
{
    public string Source { get; init; } = "";
    public bool Ok { get; init; }
    public int Lus { get; init; }
    public int Ajoutes { get; init; }
    public int MisesAJour { get; init; }
    public List<string> Erreurs { get; init; } = new();
    public string? Url { get; init; }
    public string? Erreur { get; init; }
    public DateTime DateImport { get; init; } = DateTime.Now;
    public long DureeMs { get; init; }
}

/// <summary>Contrat pour un connecteur de données web.</summary>
public interface ISourceDonneesWeb
{
    string Nom { get; }
    string CleCache { get; }
    bool Active { get; }
    Task<SourceResult> MettreAJourAsync(IDepot depot, CancellationToken ct = default);
}