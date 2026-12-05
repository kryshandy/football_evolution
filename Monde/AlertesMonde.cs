using System.Globalization;

/// <summary>Types de règles d'alerte sur les données réelles (les blessures ne sont pas dans les données ouvertes).</summary>
public enum TypeRegleAlerte { SeuilForme, VariationForme, VariationValeur, Transfert, EntreeTop }

/// <summary>Joueurs visés par une règle.</summary>
public enum CibleAlerte { Suivis, Joueur, Filtre }

/// <summary>Sens d'une variation ou d'un franchissement de seuil.</summary>
public enum SensAlerte { Hausse, Baisse, LesDeux }

/// <summary>Règle d'alerte configurée par l'utilisateur (stockée en JSON).</summary>
public sealed class RegleAlerte
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Active { get; set; } = true;
    public TypeRegleAlerte Type { get; set; }
    public SensAlerte Sens { get; set; } = SensAlerte.Hausse;
    /// <summary>Seuil de forme (0-100), écart en points, variation en %, ou taille du top selon le type.</summary>
    public int Seuil { get; set; }
    public CibleAlerte Cible { get; set; } = CibleAlerte.Suivis;
    /// <summary>Identifiant Transfermarkt du joueur visé (cible Joueur).</summary>
    public long JoueurId { get; set; }
    public string NomJoueur { get; set; } = "";
    /// <summary>Filtres (cible Filtre ; pour le top, ils définissent aussi le périmètre du classement).</summary>
    public string Poste { get; set; } = "";
    public string Pays { get; set; } = "";
    public string Competition { get; set; } = "";
    public string CompetitionNom { get; set; } = "";
    public string CreeeLe { get; set; } = "";

    /// <summary>Seuil par défaut raisonnable pour chaque type.</summary>
    public static int SeuilParDefaut(TypeRegleAlerte t) => t switch
    {
        TypeRegleAlerte.SeuilForme => 80,
        TypeRegleAlerte.VariationForme => 10,
        TypeRegleAlerte.VariationValeur => 20,
        TypeRegleAlerte.EntreeTop => 100,
        _ => 0
    };

    /// <summary>Ramène les valeurs dans des bornes sûres (fichier modifié à la main, saisie).</summary>
    public RegleAlerte Normaliser()
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Length > 64) Id = Guid.NewGuid().ToString("N");
        Seuil = Type switch
        {
            TypeRegleAlerte.SeuilForme => Math.Clamp(Seuil, 1, 100),
            TypeRegleAlerte.VariationForme => Math.Clamp(Seuil, 1, 100),
            TypeRegleAlerte.VariationValeur => Math.Clamp(Seuil, 1, 1000),
            TypeRegleAlerte.EntreeTop => Math.Clamp(Seuil, 1, 1000),
            _ => 0
        };
        NomJoueur = Borne(NomJoueur, 120); Poste = Borne(Poste, 40); Pays = Borne(Pays, 80);
        Competition = Borne(Competition, 20); CompetitionNom = Borne(CompetitionNom, 120); CreeeLe = Borne(CreeeLe, 20);
        if (Cible == CibleAlerte.Joueur && JoueurId <= 0) Cible = CibleAlerte.Suivis;
        return this;
    }

    private static string Borne(string? s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s[..max] : s; }

    public string DescriptionCondition()
    {
        string sens = Sens switch { SensAlerte.Hausse => "hausse", SensAlerte.Baisse => "baisse", _ => "hausse ou baisse" };
        return Type switch
        {
            TypeRegleAlerte.SeuilForme => Sens == SensAlerte.Baisse ? $"Forme qui passe sous {Seuil}"
                : Sens == SensAlerte.Hausse ? $"Forme qui dépasse {Seuil}" : $"Forme qui franchit {Seuil}",
            TypeRegleAlerte.VariationForme => $"Forme en {sens} d'au moins {Seuil} points",
            TypeRegleAlerte.VariationValeur => $"Valeur marchande en {sens} d'au moins {Seuil} %",
            TypeRegleAlerte.Transfert => "Changement de club (transfert détecté)",
            TypeRegleAlerte.EntreeTop => "Entrée dans le " + PorteeTop() + " de la forme",
            _ => Type.ToString()
        };
    }

    public string DescriptionCible() => Cible switch
    {
        CibleAlerte.Joueur => NomJoueur.Length > 0 ? NomJoueur : "joueur n° " + JoueurId.ToString(CultureInfo.InvariantCulture),
        CibleAlerte.Suivis => "mes joueurs suivis",
        _ => Filtres() is { Length: > 0 } f ? "filtre : " + f : "tous les joueurs"
    };

    public string Description() => DescriptionCondition() + " · " + DescriptionCible();

    private string Filtres() => string.Join(", ", new[]
    {
        Poste.Length > 0 ? IndiceForme.PosteFr(Poste) : "",
        Pays,
        CompetitionNom.Length > 0 ? CompetitionNom : Competition
    }.Where(s => s.Length > 0));

    /// <summary>« top 100 mondial » ou « top 50 (Attaquant, France) ».</summary>
    public string PorteeTop() => $"top {Seuil} " + (Filtres() is { Length: > 0 } f ? "(" + f + ")" : "mondial");

    /// <summary>Le joueur entre-t-il dans le périmètre des filtres poste / pays / compétition ?</summary>
    public bool Correspond(EtatJoueurMonde e) =>
        (Poste.Length == 0 || string.Equals(e.Poste, Poste, StringComparison.OrdinalIgnoreCase)) &&
        (Pays.Length == 0 || string.Equals(e.Pays, Pays, StringComparison.OrdinalIgnoreCase)) &&
        (Competition.Length == 0 || string.Equals(e.CompetitionId, Competition, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Alerte déclenchée par une règle entre deux instantanés.</summary>
public sealed class AlerteMonde
{
    /// <summary>Clé unique (règle, joueur, date) : une même alerte n'est jamais stockée deux fois.</summary>
    public string Id { get; set; } = "";
    public string RegleId { get; set; } = "";
    public TypeRegleAlerte Type { get; set; }
    public long JoueurId { get; set; }
    public string Nom { get; set; } = "";
    public string Message { get; set; } = "";
    /// <summary>Clé de couleur du thème : Accent (hausse), Attention (baisse), Info (transfert).</summary>
    public string Niveau { get; set; } = "Info";
    public string DateReference { get; set; } = "";
    public string DatePrecedente { get; set; } = "";
    public string CreeeLe { get; set; } = "";
    public bool Lue { get; set; }
    /// <summary>Ampleur (sert au tri et au plafonnement par règle).</summary>
    public double Ampleur { get; set; }
}

/// <summary>Évaluation pure des règles entre deux instantanés (sans E/S : testable).</summary>
public static class EvaluateurAlertes
{
    /// <summary>Au-delà, une règle trop large (ex. « tous les joueurs ») ne noie pas l'utilisateur.</summary>
    public const int MaxParRegle = 50;

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static List<AlerteMonde> Evaluer(IEnumerable<RegleAlerte> regles, InstantaneForme precedent, InstantaneForme courant, IReadOnlySet<long> suivis)
    {
        var resultat = new List<AlerteMonde>();
        string maintenant = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        foreach (var r in regles.Where(r => r.Active))
        {
            var cand = Candidats(r, courant, suivis);
            var alertes = r.Type == TypeRegleAlerte.EntreeTop
                ? EntreesTop(r, precedent, courant, cand)
                : cand.Select(c => precedent.Joueurs.TryGetValue(c.Id, out var p) ? Comparer(r, p, c) : null).OfType<AlerteMonde>();
            foreach (var a in alertes.OrderByDescending(a => a.Ampleur).Take(MaxParRegle))
            {
                a.RegleId = r.Id;
                a.Type = r.Type;
                a.DateReference = courant.Date;
                a.DatePrecedente = precedent.Date;
                a.CreeeLe = maintenant;
                a.Id = r.Id + "|" + a.JoueurId.ToString(CultureInfo.InvariantCulture) + "|" + courant.Date;
                resultat.Add(a);
            }
        }
        return resultat;
    }

    private static IEnumerable<EtatJoueurMonde> Candidats(RegleAlerte r, InstantaneForme courant, IReadOnlySet<long> suivis) => r.Cible switch
    {
        CibleAlerte.Joueur => courant.Joueurs.TryGetValue(r.JoueurId, out var e) ? new[] { e } : Array.Empty<EtatJoueurMonde>(),
        CibleAlerte.Suivis => suivis.Select(id => courant.Joueurs.GetValueOrDefault(id)).OfType<EtatJoueurMonde>(),
        _ => courant.Joueurs.Values.Where(r.Correspond)
    };

    private static bool SensOk(SensAlerte s, double delta, double seuil) => s switch
    {
        SensAlerte.Hausse => delta >= seuil,
        SensAlerte.Baisse => delta <= -seuil,
        _ => Math.Abs(delta) >= seuil
    };

    private static AlerteMonde? Comparer(RegleAlerte r, EtatJoueurMonde p, EtatJoueurMonde c)
    {
        switch (r.Type)
        {
            case TypeRegleAlerte.SeuilForme:
            {
                bool monte = p.Indice < r.Seuil && c.Indice >= r.Seuil;
                bool descend = p.Indice >= r.Seuil && c.Indice < r.Seuil;
                if (r.Sens == SensAlerte.Hausse ? !monte : r.Sens == SensAlerte.Baisse ? !descend : !(monte || descend)) return null;
                return new AlerteMonde
                {
                    JoueurId = c.Id, Nom = c.Nom, Niveau = monte ? "Accent" : "Attention", Ampleur = Math.Abs(c.Indice - p.Indice),
                    Message = monte ? $"{c.Nom} dépasse {r.Seuil} de forme ({p.Indice} → {c.Indice})."
                                    : $"{c.Nom} passe sous {r.Seuil} de forme ({p.Indice} → {c.Indice})."
                };
            }
            case TypeRegleAlerte.VariationForme:
            {
                int d = c.Indice - p.Indice;
                if (d == 0 || !SensOk(r.Sens, d, r.Seuil)) return null;
                return new AlerteMonde
                {
                    JoueurId = c.Id, Nom = c.Nom, Niveau = d > 0 ? "Accent" : "Attention", Ampleur = Math.Abs(d),
                    Message = $"{c.Nom} : forme {(d > 0 ? "+" : "−")}{Math.Abs(d)} points ({p.Indice} → {c.Indice})."
                };
            }
            case TypeRegleAlerte.VariationValeur:
            {
                if (p.ValeurEur <= 0 || c.ValeurEur <= 0 || p.ValeurEur == c.ValeurEur) return null;
                double pct = ((double)c.ValeurEur / p.ValeurEur - 1) * 100;
                if (!SensOk(r.Sens, pct, r.Seuil)) return null;
                return new AlerteMonde
                {
                    JoueurId = c.Id, Nom = c.Nom, Niveau = pct > 0 ? "Accent" : "Attention", Ampleur = Math.Abs(pct),
                    Message = $"{c.Nom} : valeur {(pct > 0 ? "+" : "−")}{Math.Abs(pct).ToString("0", Fr)} % ({Euros(p.ValeurEur)} → {Euros(c.ValeurEur)})."
                };
            }
            case TypeRegleAlerte.Transfert:
            {
                // Un club inconnu (0) n'est pas un transfert : on évite les faux positifs des données incomplètes.
                if (p.ClubId <= 0 || c.ClubId <= 0 || p.ClubId == c.ClubId) return null;
                string avant = p.Club.Length > 0 ? p.Club : "club précédent", apres = c.Club.Length > 0 ? c.Club : "nouveau club";
                return new AlerteMonde
                {
                    JoueurId = c.Id, Nom = c.Nom, Niveau = "Info", Ampleur = c.ValeurEur,
                    Message = $"{c.Nom} change de club : {avant} → {apres}" + (c.Competition.Length > 0 ? $" ({ImportMonde.Lisible(c.Competition)})." : ".")
                };
            }
            default: return null;
        }
    }

    /// <summary>Classement des joueurs du périmètre : forme, puis valeur, puis identifiant (ordre stable).</summary>
    public static Dictionary<long, int> Rangs(InstantaneForme i, RegleAlerte r, int taille) =>
        i.Joueurs.Values.Where(r.Correspond)
            .OrderByDescending(e => e.Indice).ThenByDescending(e => e.ValeurEur).ThenBy(e => e.Id)
            .Take(taille).Select((e, k) => (e.Id, Rang: k + 1)).ToDictionary(x => x.Id, x => x.Rang);

    private static IEnumerable<AlerteMonde> EntreesTop(RegleAlerte r, InstantaneForme precedent, InstantaneForme courant, IEnumerable<EtatJoueurMonde> candidats)
    {
        var avant = Rangs(precedent, r, r.Seuil);
        var apres = Rangs(courant, r, r.Seuil);
        foreach (var c in candidats)
        {
            if (!apres.TryGetValue(c.Id, out int rang) || avant.ContainsKey(c.Id)) continue;
            yield return new AlerteMonde
            {
                JoueurId = c.Id, Nom = c.Nom, Niveau = "Accent", Ampleur = r.Seuil - rang + 1,
                Message = $"{c.Nom} entre dans le {r.PorteeTop()} de la forme (rang {rang}, indice {c.Indice})."
            };
        }
    }

    public static string Euros(long v) => v switch
    {
        <= 0 => "—",
        >= 1_000_000 => (v / 1_000_000.0).ToString(v >= 10_000_000 ? "0" : "0.#", Fr) + " M€",
        >= 1_000 => (v / 1_000.0).ToString("0", Fr) + " k€",
        _ => v.ToString(Fr) + " €"
    };
}
