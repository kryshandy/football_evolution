using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ScoutLink.Rapports;

namespace ScoutLink.Ui.Pages;

/// <summary>
/// Section « Analyse de mon jeu » de la page Mode jeu : tendances sur les N dernières sessions (par jeu),
/// comparaison avec la période précédente, points forts et faibles détectés par des règles transparentes, export PDF.
/// </summary>
internal static class CarteAnalyseJeu
{
    private static string _jeu = "";
    private static int _fenetre = AnalyseSessions.FenetreParDefaut;
    private static CultureInfo Fr => L.Culture;

    public static Border Construire()
    {
        var sessions = StyleJeuService.Toutes();
        if (sessions.Count == 0)
            return U.Carte(U.Pile(8, U.Section(L.T("Analyse de mon jeu")),
                U.Sous(L.F("Enregistrez au moins {0} sessions (capture ou saisie manuelle) pour voir vos tendances, vos points forts et vos points faibles.", AnalyseSessions.MinSessions))), 16);

        var jeux = AnalyseSessions.Jeux(sessions);
        if (_jeu.Length > 0 && !jeux.Contains(_jeu, StringComparer.OrdinalIgnoreCase)) _jeu = "";
        var corps = new StackPanel();
        ResultatAnalyse Analyse() => AnalyseSessions.Analyser(sessions, _jeu.Length == 0 ? null : _jeu, _fenetre);
        void Rendre() { corps.Children.Clear(); corps.Children.Add(Corps(Analyse())); }

        var choixJeu = U.Liste(jeux.Select(j => new U.Choix(j, j)).Prepend(new U.Choix("", L.T("Tous les jeux"))), _jeu, v => { _jeu = v; Rendre(); }, 200);
        var choixFenetre = U.Liste(new U.Choix[] { new("5", L.T("5 dernières sessions")), new("7", L.T("7 dernières sessions")), new("10", L.T("10 dernières sessions")), new("15", L.T("15 dernières sessions")) },
            _fenetre.ToString(CultureInfo.InvariantCulture), v => { _fenetre = U.Entier(v, AnalyseSessions.FenetreParDefaut); Rendre(); }, 190);
        var export = U.BoutonAsync(L.T("Exporter en PDF"), () =>
        {
            var r = Analyse();
            return ExportPdfUi.Exporter(L.T("Enregistrer l'analyse de mon jeu"), ExportPdfUi.NomFichier("analyse-de-mon-jeu", r.Jeu == "Tous les jeux" ? "" : r.Jeu), chemin => RapportPdf.GenererAnalyse(r, chemin));
        }, "", Ic.Exporter).Bulle(L.T("Rapport PDF : tendances, points forts et faibles, conseils"));

        Rendre();
        return U.Carte(U.Pile(14,
            U.Grille("*,Auto", 0, U.Pile(2, U.Section(L.T("Analyse de mon jeu")), U.Sous(L.T("Tendances de vos sessions de style : règles simples et lisibles, calculées sur votre ordinateur."))),
                U.Ligne(10, choixJeu, choixFenetre, export).Col(1)),
            corps), 16);
    }

    private static StackPanel Corps(ResultatAnalyse r)
    {
        var sortie = new List<UIElement?> { U.T(r.Resume, Theme.TailleMd) };
        if (r.NbRecentes == 0) return U.Pile(10, sortie.ToArray());

        // Score global : anneau + courbe
        UIElement courbe = r.Global.Serie.Count >= 2
            ? new Courbe(r.Global.Serie.Select((v, i) => ($"{r.Dates[i]:dd/MM}", v)).ToList(), null, false, 0, 100, "Accent", 180, r.Global.Serie.Count <= 12)
            : U.Sous(L.T("Une seule session : la courbe apparaîtra dès la deuxième."));
        sortie.Add(U.Grille("Auto,*", 20,
            new Anneau((int)Math.Round(r.Global.Recent), 120, null, L.T("score global")).Centre(), courbe));

        // Indicateurs : barres récent / précédent + tableau
        var etiquettes = r.Axes.Select(a => L.T(a.Axe)).ToList();
        var series = new List<(string, string, IReadOnlyList<double>)> { (L.F("{0} dernières", r.NbRecentes), "Serie1", r.Axes.Select(a => a.Recent).ToList()) };
        if (r.NbPrecedentes >= 2) series.Add((L.F("{0} précédentes", r.NbPrecedentes), "Serie2", r.Axes.Select(a => a.Precedent ?? 0).ToList()));
        sortie.Add(new Barres(etiquettes, series, 210));

        var t = new Tableau(new Colonne[] { new(L.T("Indicateur"), "2*"), new(L.T("Récent"), "80", true), new(L.T("Précédent"), "90", true), new(L.T("Écart"), "80", true), new(L.T("Tendance"), "110"), new(L.T("Évolution"), "90") });
        foreach (var a in r.Axes.Append(r.Global))
        {
            string cle = a.Tendance == "hausse" ? "Accent" : a.Tendance == "baisse" ? "Danger" : "Texte2";
            t.Ajouter(null,
                Tableau.DeuxLignes(L.T(a.Axe), a.Precision),
                Tableau.Txt(a.Recent.ToString("0.#", Fr), "Texte", true),
                Tableau.Txt(a.Precedent is double p ? p.ToString("0.#", Fr) : "—", "Texte2"),
                Tableau.Txt(a.Ecart is double e ? (e > 0 ? "+" : "") + e.ToString("0.#", Fr) : "—", cle, true),
                a.Ecart == null ? Tableau.Txt("—", "Texte2") : U.Pastille(L.T(a.Tendance), a.Tendance == "baisse" ? "Danger" : a.Tendance == "hausse" ? "Accent" : "Info",
                    a.Tendance == "hausse" ? Ic.Hausse : a.Tendance == "baisse" ? Ic.Baisse : null),
                a.Serie.Count >= 2 ? new Sparkline(a.Serie, "Serie2", 70, 22) : Tableau.Txt("—", "Texte2"));
        }
        sortie.Add(t);

        // Points forts / faibles
        sortie.Add(U.Grille("*,*", 16,
            ColonneConstats(L.T("Points forts"), r.Forces, "Accent", Ic.Hausse,
                r.Suffisant ? L.T("Aucun point fort net détecté sur cette période.") : L.F("Il faut au moins {0} sessions pour détecter des points forts.", AnalyseSessions.MinSessions)),
            ColonneConstats(L.T("Points à améliorer"), r.Faiblesses, "Attention", Ic.Alerte,
                r.Suffisant ? L.T("Aucun point faible net détecté sur cette période.") : L.F("Il faut au moins {0} sessions pour détecter des points faibles.", AnalyseSessions.MinSessions))));

        sortie.Add(U.T(L.F("Règles : un indicateur est « faible » sous {0} et « fort » à partir de {1} ; ", AnalyseSessions.SeuilBas, AnalyseSessions.SeuilHaut) +
            L.F("un constat apparaît quand au moins {0} % des sessions récentes franchissent le seuil, ou quand la moyenne varie d'au moins ", (int)(AnalyseSessions.PartRequise * 100)) +
            L.F("{0} points par rapport à la période précédente. Les indicateurs (0-100) sont calculés à partir des statistiques de fin de match.", AnalyseSessions.SeuilEvolution),
            Theme.TailleXs, null, "Texte2"));
        return U.Pile(14, sortie.ToArray());
    }

    private static StackPanel ColonneConstats(string titre, IReadOnlyList<Constat> constats, string cle, string icone, string vide)
    {
        var p = new StackPanel();
        p.Children.Add(U.Ligne(8, U.Icone(icone, 14, cle), U.T(titre, Theme.TailleLg, FontWeights.SemiBold)));
        if (constats.Count == 0) p.Children.Add(U.Sous(vide).Marge(0, 8, 0, 0));
        foreach (var c in constats)
            p.Children.Add(U.Carte(U.Pile(4,
                U.T(c.Titre, Theme.TailleMd, FontWeights.SemiBold, cle),
                U.T(c.Detail, Theme.TailleSm, null, "Texte2"),
                U.T(L.F("Conseil : {0}", c.Conseil), Theme.TailleSm)), 12).Marge(0, 8, 0, 0));
        return p;
    }
}
