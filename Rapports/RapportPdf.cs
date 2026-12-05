using System.Globalization;
using PdfSharp.Drawing;

namespace ScoutLink.Rapports;

/// <summary>
/// Génération des rapports PDF (PDFsharp, licence MIT) : fiche de recrutement d'un joueur,
/// comparaison multi-joueurs et analyse des sessions de jeu. Les accents sont gérés par l'incorporation
/// d'une police Windows (voir <see cref="PolicesPdf"/>).
/// </summary>
public static class RapportPdf
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly double[] PoidsSaisons = { 1.1, 2.2, 1, 1, 0.8, 1 };
    private static readonly bool[] DroiteSaisons = { false, false, true, true, true, true };
    private static readonly string[] EntetesMatchs = { "Date", "Compétition", "Minutes", "Buts", "PD", "Cartons" };
    private static readonly double[] PoidsMatchs = { 1.1, 2.6, 0.9, 0.7, 0.7, 1 };
    private static readonly bool[] DroiteMatchs = { false, false, true, true, true, false };
    private static readonly string[] AxesComposantes = { "Temps de jeu", "Production", "Valeur", "Discipline" };
    private static readonly string[] EntetesAxes = { "Indicateur", "Récent", "Précédent", "Écart", "Tendance" };
    private static readonly double[] PoidsAxes = { 2.2, 1, 1, 1, 1.2 };
    private static readonly bool[] DroiteAxes = { false, true, true, true, false };

    private static string Pied(DateTime generation, string extra = "") =>
        $"ScoutLink · Rapport généré le {generation.ToString("dd/MM/yyyy HH:mm", Fr)} · {ConstructeurRapports.Source}{extra}";

    /// <summary>Texte tel qu'écrit dans le PDF : espaces insécables remplacés (absents de certaines polices), sauts de ligne aplatis.</summary>
    public static string NettoyerTexte(string? s) => MisePageur.Nettoyer(s);

    // ------------------------------------------------------------------ joueur

    /// <summary>Fiche de recrutement d'un joueur (A4, une ou plusieurs pages).</summary>
    public static void GenererJoueur(DonneesJoueurPdf d, string chemin, DateTime? generation = null)
    {
        using var m = new MisePageur("Rapport joueur : " + d.Nom, Pied(generation ?? DateTime.Now));
        EcrireJoueur(m, d, generation ?? DateTime.Now);
        m.Enregistrer(chemin);
    }

    /// <summary>Comparaison de 2 ou 3 joueurs (radar superposé, tableau) suivie de la fiche de chacun.</summary>
    public static void GenererComparaison(IReadOnlyList<DonneesJoueurPdf> joueurs, string chemin, DateTime? generation = null)
    {
        if (joueurs.Count < 2) throw new ArgumentException("Une comparaison demande au moins deux joueurs.", nameof(joueurs));
        var date = generation ?? DateTime.Now;
        using var m = new MisePageur("Comparaison de joueurs", Pied(date));
        m.Bandeau("Comparaison de joueurs", string.Join("  ·  ", joueurs.Select(j => j.Nom)));

        var avecNotes = joueurs.Where(j => j.NotesObservation != null).ToList();
        if (avecNotes.Count > 0)
        {
            m.Titre("Profil d'observation");
            m.Radar(ConstructeurRapports.AxesNotes,
                avecNotes.Select(j => (j.Nom, (IReadOnlyList<double>)j.NotesObservation!.Select(x => (double)x).ToArray())).ToList(), 210);
            m.Legende(avecNotes.Select(j => j.Nom).ToList());
        }

        m.Titre("Tableau comparatif");
        var entetes = new List<string> { "Critère" }; entetes.AddRange(joueurs.Select(j => j.Nom));
        var droite = new List<bool> { false }; droite.AddRange(joueurs.Select(_ => true));
        var poids = new List<double> { 1.3 }; poids.AddRange(joueurs.Select(_ => 1.0));
        var lignes = new List<IReadOnlyList<string>>();
        void Ligne(string critere, Func<DonneesJoueurPdf, string> f) =>
            lignes.Add(new[] { critere }.Concat(joueurs.Select(f)).ToArray());
        Ligne("Poste", j => j.Poste);
        Ligne("Club", j => j.Club);
        Ligne("Âge", j => j.Age > 0 ? j.Age.ToString(Fr) : "—");
        Ligne("Valeur marchande", j => ConstructeurRapports.Euros(j.ValeurEur));
        Ligne("Score global", j => j.Score > 0 ? j.Score.ToString(Fr) : "—");
        Ligne("Forme réelle", j => j.Forme >= 0 ? j.Forme.ToString(Fr) : "—");
        Ligne("Percentile Observatoire", j => j.Percentile >= 0 ? "Top " + Math.Max(1, 100 - j.Percentile) + " %" : "—");
        for (int a = 0; a < 4; a++)
        {
            int idx = a;
            Ligne(ConstructeurRapports.AxesNotes[a], j => j.NotesObservation != null ? j.NotesObservation[idx].ToString(Fr) : "—");
        }
        Ligne("Progression", j => j.NbSaisons >= 2 ? (j.Delta >= 0 ? "+" : "") + j.Delta : "—");
        Ligne("Buts (saisons)", j => j.NbSaisons > 0 ? j.Buts.ToString(Fr) : "—");
        Ligne("Passes décisives", j => j.NbSaisons > 0 ? j.PassesDecisives.ToString(Fr) : "—");
        Ligne("Saisons suivies", j => j.NbSaisons.ToString(Fr));
        m.Tableau(entetes, poids, lignes, droite);
        m.Paragraphe("Les notes d'observation sont saisies par le scout ; la forme réelle et le percentile proviennent de l'Observatoire.", 8.5, CouleursPdf.Gris);

        foreach (var j in joueurs)
        {
            m.NouvellePage();
            EcrireJoueur(m, j, date);
        }
        m.Enregistrer(chemin);
    }

    private static void EcrireJoueur(MisePageur m, DonneesJoueurPdf d, DateTime date)
    {
        m.Bandeau(d.Nom, string.Join("  ·  ", new[] { d.Poste, d.Club, d.Pays }.Where(x => !string.IsNullOrWhiteSpace(x))),
            d.Forme >= 0 ? d.Forme.ToString(Fr) : null);
        m.Pastilles(new[]
        {
            d.Origine, d.Age > 0 ? d.Age + " ans" : "", d.Poste, d.Pays,
            d.ValeurEur > 0 ? "Valeur : " + ConstructeurRapports.Euros(d.ValeurEur) : "", d.Club
        });

        // ---- Indice de forme
        m.Titre("Indice de forme");
        if (d.Forme >= 0)
        {
            m.Texte(d.Forme.ToString(Fr), MisePageur.Marge, m.Y, MisePageur.Police(30, true), CouleursPdf.Accent);
            m.Texte("/ 100" + (d.Percentile >= 0 ? $"   ·   Top {Math.Max(1, 100 - d.Percentile)} %" : ""), MisePageur.Marge + 62, m.Y + 14, MisePageur.Police(11, true), CouleursPdf.Gris);
            m.Espace(40);
        }
        m.Paragraphe(d.TexteForme, 9.5);
        m.Espace(4);
        m.Paragraphe(ConstructeurRapports.ExplicationIndice, 8.5, CouleursPdf.Gris);

        // ---- Notes / radar (+ composantes)
        bool radarNotes = d.NotesObservation != null, composantes = d.Composantes.Count > 0;
        if (radarNotes || composantes)
        {
            m.Titre(radarNotes ? "Notes d'observation" : "Composantes de l'indice");
            m.Besoin(235);
            double y0 = m.Y;
            if (radarNotes)
                m.Radar(ConstructeurRapports.AxesNotes, new[] { (d.Nom, (IReadOnlyList<double>)d.NotesObservation!.Select(x => (double)x).ToArray()) },
                    200, MisePageur.Marge + 128);
            else
                m.Radar(AxesComposantes,
                    new[] { (d.Nom, (IReadOnlyList<double>)d.Composantes.Select(c => (double)c.Valeur).ToArray()) }, 200, MisePageur.Marge + 128);
            double yRadar = m.Y;
            m.Y = y0 + 20;
            double x = MisePageur.Marge + 262, l = MisePageur.LargeurUtile - 262;
            if (composantes) foreach (var (lib, val) in d.Composantes) m.Jauge(lib, val, null, x, l);
            if (radarNotes)
            {
                m.Espace(4);
                for (int i = 0; i < 4; i++) m.Jauge(ConstructeurRapports.AxesNotes[i], d.NotesObservation![i], CouleursPdf.Bleu, x, l);
                if (d.Score > 0) m.Texte($"Score global d'observation : {d.Score}/100", x, m.Y + 2, MisePageur.Police(9, true), CouleursPdf.Encre);
            }
            m.Y = Math.Max(m.Y + 18, yRadar);
        }

        // ---- Courbe de progression
        if (d.CourbeNotes.Count >= 2)
        {
            m.Titre("Courbe de progression (note par saison)");
            var pts = d.CourbeNotes.ToList();
            m.Courbe(pts, 135, 0, 100);
            if (!string.IsNullOrWhiteSpace(d.Progression)) m.Paragraphe("Tendance : " + d.Progression + ".", 9, CouleursPdf.Gris);
        }
        if (d.CourbeValeur.Count >= 2)
        {
            m.Titre("Évolution de la valeur marchande (M€)");
            m.Courbe(d.CourbeValeur, 125, null, null, v => v.ToString(v >= 10 ? "0" : "0.#", Fr), CouleursPdf.Bleu);
        }

        // ---- Saisons
        if (d.Saisons.Count > 0)
        {
            m.Titre("Saisons");
            m.Tableau(d.EnteteSaisons, PoidsSaisons, d.Saisons, DroiteSaisons);
        }

        // ---- Derniers matchs
        if (d.DerniersMatchs.Count > 0)
        {
            m.Titre("Derniers matchs");
            m.Tableau(EntetesMatchs, PoidsMatchs, d.DerniersMatchs, DroiteMatchs);
        }

        // ---- Note en jeu vs réalité
        if (d.NotesJeu.Count > 0)
        {
            m.Titre("Note en jeu vs réalité");
            foreach (string l in d.NotesJeu) { m.Paragraphe(l, 9, l.StartsWith("Règles", StringComparison.Ordinal) ? CouleursPdf.Gris : null); m.Espace(3); }
        }

        // ---- Commentaires
        m.Titre("Commentaires du scout");
        if (d.Commentaires.Count == 0) m.Paragraphe("Aucun commentaire enregistré.", 9.5, CouleursPdf.Gris);
        foreach (var (dateC, texte) in d.Commentaires)
        {
            m.Besoin(34);
            m.Paragraphe(dateC, 8, CouleursPdf.Gris);
            m.Paragraphe(texte, 9.5);
            m.Espace(6);
        }
        m.Espace(8);
        m.Paragraphe($"Rapport généré le {date.ToString("dd/MM/yyyy à HH:mm", Fr)}. {ConstructeurRapports.Source}. " +
                     "Les notes d'observation et commentaires sont ceux du scout ; l'indice de forme est calculé par ScoutLink.", 8, CouleursPdf.Gris);
    }

    // ------------------------------------------------------------------ analyse des sessions

    /// <summary>Rapport « Analyse de mon jeu » : tendances, comparaison de périodes, points forts et faibles avec conseils.</summary>
    public static void GenererAnalyse(ResultatAnalyse r, string chemin, DateTime? generation = null)
    {
        var date = generation ?? DateTime.Now;
        using var m = new MisePageur("Analyse de mon jeu", $"ScoutLink · Analyse de mon jeu ({r.Jeu}) · généré le {date.ToString("dd/MM/yyyy HH:mm", Fr)} · calculé localement à partir de vos sessions");
        m.Bandeau("Analyse de mon jeu", $"{r.Jeu}  ·  {r.NbRecentes} session(s) récente(s) sur {r.NbSessions} enregistrée(s)", r.NbRecentes > 0 ? ((int)Math.Round(r.Global.Recent)).ToString(Fr) : null);
        m.Paragraphe(r.Resume, 10);

        if (r.NbRecentes == 0) { m.Enregistrer(chemin); return; }

        m.Titre("Évolution du score global");
        if (r.Global.Serie.Count >= 2)
            m.Courbe(r.Global.Serie.Select((v, i) => ($"{r.Dates[i]:dd/MM}", v)).ToList(), 135, 0, 100);
        else m.Paragraphe("Une seule session : enregistrez-en d'autres pour voir une courbe.", 9, CouleursPdf.Gris);

        m.Titre("Indicateurs : période récente et précédente");
        m.Besoin(120);
        m.BarresComparees(r.Axes.Select(a => a.Axe).ToList(), r.Axes.Select(a => a.Recent).ToList(), r.Axes.Select(a => a.Precedent).ToList(),
            $"{r.NbRecentes} dernières sessions", $"{r.NbPrecedentes} sessions précédentes");
        m.Tableau(EntetesAxes, PoidsAxes,
            r.Axes.Select(a => (IReadOnlyList<string>)new[]
            {
                $"{a.Axe} ({a.Precision})", a.Recent.ToString("0.#", Fr), a.Precedent is double p ? p.ToString("0.#", Fr) : "—",
                a.Ecart is double e ? (e >= 0 ? "+" : "") + e.ToString("0.#", Fr) : "—", a.Tendance
            }).ToList(), DroiteAxes);

        m.Titre("Points forts");
        if (r.Forces.Count == 0) m.Paragraphe(r.Suffisant ? "Aucun point fort net détecté sur cette période." : $"Il faut au moins {AnalyseSessions.MinSessions} sessions pour détecter des points forts.", 9.5, CouleursPdf.Gris);
        EcrireConstats(m, r.Forces, CouleursPdf.Accent);
        m.Titre("Points à améliorer");
        if (r.Faiblesses.Count == 0) m.Paragraphe(r.Suffisant ? "Aucun point faible net détecté sur cette période." : $"Il faut au moins {AnalyseSessions.MinSessions} sessions pour détecter des points faibles.", 9.5, CouleursPdf.Gris);
        EcrireConstats(m, r.Faiblesses, CouleursPdf.Rouge);

        m.Espace(8);
        m.Paragraphe($"Règles utilisées : un indicateur est « faible » sous {AnalyseSessions.SeuilBas} et « fort » à partir de {AnalyseSessions.SeuilHaut} ; " +
                     $"un constat est déclenché quand au moins {(int)(AnalyseSessions.PartRequise * 100)} % des sessions récentes franchissent le seuil, " +
                     $"ou quand la moyenne varie d'au moins {AnalyseSessions.SeuilEvolution} points entre les deux périodes. " +
                     "Les indicateurs (0-100) sont calculés par ScoutLink à partir des statistiques de fin de match : aucune donnée n'est lue dans le jeu.", 8, CouleursPdf.Gris);
        m.Enregistrer(chemin);
    }

    private static void EcrireConstats(MisePageur m, IReadOnlyList<Constat> constats, XColor couleur)
    {
        foreach (var c in constats)
        {
            m.Besoin(52);
            double y = m.Y;
            m.G.DrawRectangle(new XSolidBrush(couleur), MisePageur.Marge, y + 1, 3, 12);
            m.Texte(c.Titre, MisePageur.Marge + 10, y, MisePageur.Police(10, true), CouleursPdf.Encre);
            m.Y = y + 15;
            m.Paragraphe(c.Detail, 9, CouleursPdf.Gris, false, MisePageur.Marge + 10, MisePageur.LargeurUtile - 10);
            m.Paragraphe("Conseil : " + c.Conseil, 9, null, false, MisePageur.Marge + 10, MisePageur.LargeurUtile - 10);
            m.Espace(7);
        }
    }
}
