using System.Globalization;
using ScoutLink.Ui;

public enum TypeConstat { Force, Faiblesse }

/// <summary>Un point fort ou un point faible détecté par une règle, avec son explication chiffrée et un conseil.</summary>
public sealed record Constat(TypeConstat Type, string Axe, string Titre, string Detail, string Conseil);

/// <summary>Évolution d'un indicateur : moyenne récente, moyenne de la période précédente, série chronologique.</summary>
public sealed record LigneAxe(string Axe, string Precision, double Recent, double? Precedent, IReadOnlyList<double> Serie)
{
    public double? Ecart => Precedent is double p ? Recent - p : null;
    public string Tendance => Ecart is not double e ? "inconnue" : e >= AnalyseSessions.SeuilTendance ? "hausse" : e <= -AnalyseSessions.SeuilTendance ? "baisse" : "stable";
}

public sealed record ResultatAnalyse(
    string Jeu, int Fenetre, int NbSessions, int NbRecentes, int NbPrecedentes,
    IReadOnlyList<LigneAxe> Axes, LigneAxe Global, IReadOnlyList<DateTime> Dates,
    IReadOnlyList<Constat> Forces, IReadOnlyList<Constat> Faiblesses, string Resume)
{
    public bool Suffisant => NbRecentes >= AnalyseSessions.MinSessions;
}

/// <summary>
/// Analyse de l'historique des sessions de style de jeu : tendances, comparaison période récente / précédente,
/// points forts et faibles détectés par des règles transparentes (seuils constants, aucun apprentissage).
/// Les sessions ne portent que les 7 indicateurs de style (0-100) calculés depuis les statistiques de fin de match :
/// « Construction » reflète la qualité de passe, « Finition » les tirs et leur efficacité, etc.
/// </summary>
public static class AnalyseSessions
{
    public const int MinSessions = 3;
    public const int FenetreParDefaut = 7;
    /// <summary>Un indicateur sous ce seuil est « faible » pour une session.</summary>
    public const int SeuilBas = 50;
    /// <summary>Un indicateur à ce niveau ou plus est « fort » pour une session.</summary>
    public const int SeuilHaut = 70;
    /// <summary>Part des sessions récentes qui doit franchir un seuil pour déclencher un constat (60 %).</summary>
    public const double PartRequise = 0.6;
    /// <summary>Écart de moyenne (points) entre périodes pour parler de hausse ou de baisse.</summary>
    public const double SeuilTendance = 5;
    /// <summary>Écart de moyenne (points) déclenchant un constat de progression / de recul.</summary>
    public const double SeuilEvolution = 8;

    private sealed record DefAxe(string Nom, string Precision, Func<StyleJeu, int> Lire, string ConseilFaible, string ConseilFort);

    private static readonly DefAxe[] Defs =
    {
        new("Construction", L.T("qualité de passe et relance"), s => s.Construction,
            L.T("Jouez plus court : privilégiez les passes simples vers le partenaire le plus proche, évitez les passes en profondeur sous pression et utilisez le maintien de passe (R1/RB) pour ressortir proprement."),
            L.T("Votre relance est fiable : exploitez-la en variant les angles et en cherchant le troisième homme.")),
        new("Pression", L.T("récupérations et pressing"), s => s.Pression,
            L.T("Pressez plus tôt : activez le pressing d'équipe (bouton de pression) dès la perte du ballon et resserrez les lignes pour réduire l'espace."),
            L.T("Votre pressing est efficace : gardez-le en alternant pressing haut et bloc médian pour ménager l'endurance.")),
        new("Possession", L.T("part de possession"), s => s.Possession,
            L.T("Gardez le ballon plus longtemps : multipliez les passes latérales et de retrait, ralentissez le tempo quand vous êtes devant et ne tentez pas de jouer long à chaque récupération."),
            L.T("Vous contrôlez le ballon : transformez cette maîtrise en occasions en accélérant dans le dernier tiers.")),
        new("Transition", L.T("vitesse de projection"), s => s.Transition,
            L.T("Accélérez après la récupération : cherchez immédiatement un joueur lancé dans la profondeur et libérez un attaquant rapide plutôt que de reconstruire."),
            L.T("Vos transitions sont rapides : continuez à punir les équipes qui montent, en gardant deux joueurs prêts à courir.")),
        new("Finition", L.T("tirs, tirs cadrés et buts"), s => s.Finition,
            L.T("Soignez la conclusion : tirez dans la surface plutôt que de loin, utilisez la frappe placée (R1/RB + tir) et attendez que le tir soit cadré avant de forcer."),
            L.T("Vous concrétisez bien vos occasions : maintenez le volume de tirs de qualité dans la surface.")),
        new("Créativité", L.T("dribbles et passes clés"), s => s.Creativite,
            L.T("Osez davantage : provoquez en 1 contre 1 avec vos ailiers, tentez des passes clés entre les lignes et utilisez les appels de balle (R1/RB sur un coéquipier)."),
            L.T("Votre créativité fait la différence : variez vos schémas pour rester imprévisible.")),
        new("Discipline", L.T("fautes et cartons"), s => s.Discipline,
            L.T("Réduisez les fautes : évitez le tacle glissé et le pressing à deux joueurs, privilégiez le placement (jockey) avant d'engager le duel."),
            L.T("Votre équipe reste propre : cette discipline vous évite les cartons et les coups francs dangereux."))
    };

    public static IReadOnlyList<string> NomsAxes { get; } = Defs.Select(d => d.Nom).ToArray();

    /// <summary>Jeux présents dans l'historique, du plus joué au moins joué.</summary>
    public static List<string> Jeux(IEnumerable<EvaluationSession> sessions) =>
        sessions.Where(s => !string.IsNullOrWhiteSpace(s.Jeu))
            .GroupBy(s => s.Jeu.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Key).ToList();

    /// <summary>
    /// Analyse les <paramref name="fenetre"/> dernières sessions (du jeu demandé, ou de tous si null)
    /// et les compare aux <paramref name="fenetre"/> précédentes.
    /// </summary>
    public static ResultatAnalyse Analyser(IEnumerable<EvaluationSession> sessions, string? jeu = null, int fenetre = FenetreParDefaut)
    {
        fenetre = Math.Clamp(fenetre, MinSessions, 50);
        var tri = sessions
            .Where(s => string.IsNullOrWhiteSpace(jeu) || string.Equals(s.Jeu.Trim(), jeu.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Date).ToList();
        var recentes = tri.Skip(Math.Max(0, tri.Count - fenetre)).ToList();
        var precedentes = tri.Take(Math.Max(0, tri.Count - fenetre)).TakeLast(fenetre).ToList();
        bool comparable = precedentes.Count >= 2;

        LigneAxe Ligne(string nom, string precision, Func<StyleJeu, int> lire) => new(
            nom, precision,
            recentes.Count == 0 ? 0 : recentes.Average(s => lire(s.Indicateurs)),
            comparable ? precedentes.Average(s => lire(s.Indicateurs)) : null,
            recentes.Select(s => (double)lire(s.Indicateurs)).ToList());

        var axes = Defs.Select(d => Ligne(d.Nom, d.Precision, d.Lire)).ToList();
        var global = Ligne("Score global", L.T("moyenne pondérée des 7 indicateurs"), s => s.ScoreGlobal);

        var forces = new List<(double Poids, Constat C)>();
        var faiblesses = new List<(double Poids, Constat C)>();
        if (recentes.Count >= MinSessions)
        {
            int n = recentes.Count;
            int requis = (int)Math.Ceiling(PartRequise * n);
            for (int i = 0; i < Defs.Length; i++)
            {
                var d = Defs[i]; var a = axes[i];
                int bas = a.Serie.Count(v => v < SeuilBas), haut = a.Serie.Count(v => v >= SeuilHaut);
                if (bas >= requis)
                    faiblesses.Add((bas / (double)n + 1, new Constat(TypeConstat.Faiblesse, d.Nom,
                        L.F("{0} sous {1} sur {2} des {3} dernières sessions", L.T(d.Nom), SeuilBas, bas, n),
                        L.F("{0} ({1}) : moyenne de {2}/100, sous {3} sur {4} des {5} dernières sessions.", L.T(d.Nom), d.Precision, Fmt(a.Recent), SeuilBas, bas, n), d.ConseilFaible)));
                else if (haut >= requis)
                    forces.Add((haut / (double)n + 1, new Constat(TypeConstat.Force, d.Nom,
                        L.F("{0} à {1} ou plus sur {2} des {3} dernières sessions", L.T(d.Nom), SeuilHaut, haut, n),
                        L.F("{0} ({1}) : moyenne de {2}/100, à {3} ou plus sur {4} des {5} dernières sessions.", L.T(d.Nom), d.Precision, Fmt(a.Recent), SeuilHaut, haut, n), d.ConseilFort)));

                if (a.Ecart is double e)
                {
                    if (e <= -SeuilEvolution)
                        faiblesses.Add((Math.Abs(e) / 100, new Constat(TypeConstat.Faiblesse, d.Nom,
                            L.F("{0} en recul ({1} → {2})", L.T(d.Nom), Fmt(a.Precedent!.Value), Fmt(a.Recent)),
                            L.F("{0} ({1}) perd {2} points par rapport aux {3} sessions précédentes.", L.T(d.Nom), d.Precision, Fmt(-e), precedentes.Count), d.ConseilFaible)));
                    else if (e >= SeuilEvolution)
                        forces.Add((e / 100, new Constat(TypeConstat.Force, d.Nom,
                            L.F("{0} en progression ({1} → {2})", L.T(d.Nom), Fmt(a.Precedent!.Value), Fmt(a.Recent)),
                            L.F("{0} ({1}) gagne {2} points par rapport aux {3} sessions précédentes.", L.T(d.Nom), d.Precision, Fmt(e), precedentes.Count), d.ConseilFort)));
                }
            }

            double Moy(string nom) => axes.First(x => x.Axe == nom).Recent;
            if (Moy("Possession") >= 65 && Moy("Finition") < SeuilBas)
                faiblesses.Add((1.5, new Constat(TypeConstat.Faiblesse, "Finition",
                    L.T("Domination sans efficacité"),
                    L.F("Possession élevée ({0}) mais finition faible ({1}) : vous avez le ballon sans le transformer en buts.", Fmt(Moy("Possession")), Fmt(Moy("Finition"))),
                    L.T("Accélérez dans les 30 derniers mètres : centrez plus tôt, cherchez la passe en retrait vers un tireur placé et tirez dès que l'angle s'ouvre."))));
            if (Moy("Pression") >= 65 && Moy("Discipline") < SeuilBas)
                faiblesses.Add((1.4, new Constat(TypeConstat.Faiblesse, "Discipline",
                    L.T("Pressing coûteux en fautes"),
                    L.F("Pression élevée ({0}) mais discipline faible ({1}) : vos récupérations se paient en fautes et en cartons.", Fmt(Moy("Pression")), Fmt(Moy("Discipline"))),
                    L.T("Gardez le pressing mais engagez les duels avec le bouton de jockey et évitez les tacles par derrière."))));
        }

        var fortes = forces.OrderByDescending(x => x.Poids).Select(x => x.C).ToList();
        var faibles = faiblesses.OrderByDescending(x => x.Poids).Select(x => x.C).ToList();
        string libelleJeu = string.IsNullOrWhiteSpace(jeu) ? "Tous les jeux" : jeu.Trim();
        return new ResultatAnalyse(libelleJeu, fenetre, tri.Count, recentes.Count, comparable ? precedentes.Count : 0,
            axes, global, recentes.Select(s => s.Date).ToList(), fortes, faibles, Resume(libelleJeu, recentes.Count, global, fortes, faibles));
    }

    private static string Resume(string jeu, int nb, LigneAxe global, List<Constat> forces, List<Constat> faiblesses)
    {
        if (nb == 0) return jeu == "Tous les jeux" ? L.T("Aucune session enregistrée.") : L.F("Aucune session enregistrée pour {0}.", jeu);
        if (nb < MinSessions) return L.F("{0} session(s) seulement : il en faut au moins {1} pour détecter des tendances fiables.", nb, MinSessions);
        string tendance = global.Ecart is double e
            ? L.F(" Score global {0}/100, {1} ({2}{3} pts vs période précédente).", Fmt(global.Recent), e >= SeuilTendance ? L.T("en hausse") : e <= -SeuilTendance ? L.T("en baisse") : L.T("stable"), e >= 0 ? "+" : "", Fmt(e))
            : L.F(" Score global {0}/100 (pas encore de période précédente à comparer).", Fmt(global.Recent));
        return L.F("{0} dernière(s) session(s) analysée(s).{1} {2} point(s) fort(s), {3} point(s) à améliorer.", nb, tendance, forces.Count, faiblesses.Count);
    }

    private static string Fmt(double v) => v.ToString("0.#", L.Culture);
}
