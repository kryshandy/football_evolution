using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using ScoutLink.Ui;

/// <summary>Orchestre les connecteurs de données web : filtrage, délais, déduplication, statuts.</summary>
public static class SourcesWeb
{
    private static readonly List<ISourceDonneesWeb> _sources = new()
    {
        new SourceTheSportsDb(),
        new SourceWikipedia(),
        new SourceWikidata(),
        new SourceFootballData()
    };

    private static readonly object Verrou = new();
    private static readonly Dictionary<string, SourceResult> Derniers = new(StringComparer.OrdinalIgnoreCase);
    private static DateTime? DerniereMaj;

    public static IReadOnlyList<ISourceDonneesWeb> Sources => new ReadOnlyCollection<ISourceDonneesWeb>(_sources);

    /// <summary>
    /// Lance une ou toutes les sources actives. Le paramètre <paramref name="sources"/>
    /// permet d'injecter des connecteurs de test sans toucher au réseau.
    /// </summary>
    public static async Task<object> MettreAJourAsync(
        IDepot depot,
        string source,
        IEnumerable<ISourceDonneesWeb>? sources = null,
        CancellationToken ct = default)
    {
        source = (source ?? "tout").Trim();
        bool tout = source.Length == 0 || source.Equals("tout", StringComparison.OrdinalIgnoreCase) ||
                    source.Equals("toutes", StringComparison.OrdinalIgnoreCase);

        var disponibles = (sources ?? _sources).ToList();
        var selection = disponibles
            .Where(s => s.Active)
            .Where(s => tout ||
                        s.Nom.Equals(source, StringComparison.OrdinalIgnoreCase) ||
                        s.CleCache.Equals(source, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var resultats = new List<SourceResult>();
        int totalAjoutes = 0, totalMisesAJour = 0, totalLus = 0;
        string? erreurSelection = null;

        if (!tout && selection.Count == 0)
            erreurSelection = L.F("Source inconnue ou désactivée : {0}", source);

        foreach (var s in selection)
        {
            ct.ThrowIfCancellationRequested();
            var chrono = Stopwatch.StartNew();
            SourceResult r;

            // Un connecteur ne doit pas bloquer toute la mise à jour.
            using var sourceCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            sourceCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(20, Config.TimeoutWebSecondes * 2)));

            try
            {
                r = await s.MettreAJourAsync(depot, sourceCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                r = new SourceResult
                {
                    Source = s.Nom,
                    Ok = false,
                    Erreur = L.F("Délai dépassé pour la source {0}.", s.Nom)
                };
            }
            catch (Exception ex)
            {
                Journal.Erreur("Mise à jour web : " + s.Nom, ex);
                r = new SourceResult
                {
                    Source = s.Nom,
                    Ok = false,
                    Erreur = L.F("Erreur {0} : {1}", s.Nom, ex.Message)
                };
            }

            r = r with { DureeMs = chrono.ElapsedMilliseconds };
            resultats.Add(r);
            totalLus += r.Lus;
            totalAjoutes += r.Ajoutes;
            totalMisesAJour += r.MisesAJour;

            lock (Verrou)
            {
                Derniers[s.Nom] = r;
                DerniereMaj = DateTime.Now;
            }
        }

        return new
        {
            ok = resultats.All(r => r.Ok) && erreurSelection == null,
            source,
            erreur = erreurSelection,
            ajouts = totalAjoutes,
            misesAJour = totalMisesAJour,
            lus = totalLus,
            sources = resultats.Select(r => new
            {
                r.Source,
                r.Ok,
                r.Lus,
                r.Ajoutes,
                r.MisesAJour,
                r.Erreurs,
                r.Erreur,
                r.Url,
                dureeMs = r.DureeMs,
                r.DateImport
            }).ToList(),
            date = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
        };
    }

    /// <summary>État des connecteurs et dernier résultat connu, pour l'interface.</summary>
    public static object Statut()
    {
        lock (Verrou)
        {
            return new
            {
                derniereMaj = DerniereMaj?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                sources = _sources.Select(s =>
                {
                    SourceResult? dernier = Derniers.TryGetValue(s.Nom, out var r) ? r : null;
                    return new
                    {
                        nom = s.Nom,
                        active = s.Active,
                        cleCache = s.CleCache,
                        dernier = dernier == null ? null : (object)new
                        {
                            dernier.Ok,
                            dernier.Lus,
                            dernier.Ajoutes,
                            dernier.MisesAJour,
                            dernier.Erreurs,
                            dernier.Erreur,
                            dernier.Url,
                            dureeMs = dernier.DureeMs,
                            dateImport = dernier.DateImport.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                        }
                    };
                }).ToList()
            };
        }
    }
}
