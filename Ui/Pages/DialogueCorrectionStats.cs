using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace ScoutLink.Ui.Pages;

/// <summary>
/// Vérification des statistiques lues par OCR avant l'enregistrement : incohérences et corrections
/// automatiques affichées, valeurs des deux équipes modifiables à la main, recalcul des indicateurs.
/// </summary>
internal static class DialogueCorrectionStats
{
    private static CultureInfo Fr => L.Culture;

    /// <summary>Bloc d'alerte (incohérences, corrections) affiché sur une carte de capture ou dans un dialogue.</summary>
    public static UIElement? Alertes(IReadOnlyList<string> incoherences, IReadOnlyList<string>? corrections = null)
    {
        if (incoherences.Count == 0 && (corrections == null || corrections.Count == 0)) return null;
        var pile = U.Pile(4,
            incoherences.Count > 0 ? U.T(L.F("⚠ {0} incohérence(s) à vérifier avant d'enregistrer :", incoherences.Count), Theme.TailleSm, FontWeights.SemiBold, "Danger") : null);
        foreach (var i in incoherences.Take(8)) pile.Children.Add(U.T("• " + i, Theme.TailleSm, null, "Danger").Marge(0, 4, 0, 0));
        if (corrections is { Count: > 0 })
            pile.Children.Add(U.T(L.F("Corrections automatiques : {0}", string.Join(" · ", corrections.Take(6))), Theme.TailleXs, null, "Texte2").Marge(0, 6, 0, 0));
        var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Child = pile };
        b.SetResourceReference(Border.BackgroundProperty, incoherences.Count > 0 ? "DangerDoux" : "Surface2");
        return b;
    }

    /// <summary>
    /// Ouvre le tableau des valeurs lues (gauche / droite). « Vérifier » recalcule sans fermer ;
    /// « Continuer » recalcule puis passe la nouvelle analyse à <paramref name="continuer"/>.
    /// </summary>
    public static void Ouvrir(AnalyseStyleJeuOcr analyse, Action<AnalyseStyleJeuOcr> continuer)
    {
        ArgumentNullException.ThrowIfNull(analyse);
        var cles = CoherenceStats.Libelles.Keys.Where(k => analyse.Valeurs.ContainsKey(k)).ToList();
        // Les statistiques clés restent proposées même si l'OCR ne les a pas lues.
        foreach (var k in new[] { "possession", "tirs", "tirsCadres", "passes", "passesReussies" })
            if (!cles.Contains(k)) cles.Add(k);

        var champs = new Dictionary<string, (TextBox G, TextBox D)>();
        var grille = new Grid();
        foreach (var w in new[] { "*", "110", "110" }) grille.ColumnDefinitions.Add(new ColumnDefinition { Width = U.Longueur(w) });
        void Ligne(UIElement a, UIElement b, UIElement c)
        {
            int r = grille.RowDefinitions.Count;
            grille.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            foreach (var (e, col) in new[] { (a, 0), (b, 1), (c, 2) })
            {
                if (e is FrameworkElement fe) fe.Margin = new Thickness(col == 0 ? 0 : 8, 3, 0, 3);
                Grid.SetRow(e, r); Grid.SetColumn(e, col); grille.Children.Add(e);
            }
        }
        Ligne(U.T(L.T("Statistique"), Theme.TailleSm, FontWeights.SemiBold, "Texte2"), U.T(L.T("Équipe gauche"), Theme.TailleSm, FontWeights.SemiBold, "Texte2"), U.T(L.T("Équipe droite"), Theme.TailleSm, FontWeights.SemiBold, "Texte2"));
        foreach (var k in cles)
        {
            analyse.Valeurs.TryGetValue(k, out var v);
            var g = U.Champ(L.F("{0} (gauche)", CoherenceStats.Libelle(k)), Texte(v?.Gauche));
            var d = U.Champ(L.F("{0} (droite)", CoherenceStats.Libelle(k)), Texte(v?.Droite));
            champs[k] = (g, d);
            Ligne(U.T(CoherenceStats.Libelle(k), Theme.TailleSm), g, d);
        }

        var zoneAlertes = new ContentControl { Content = Alertes(analyse.Incoherences, analyse.Corrections) };
        var resume = U.Sous(L.F("Mon équipe : {0} · confiance {1} %", analyse.Cote, analyse.Confiance));
        var defilement = new ScrollViewer { Content = grille, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var corps = U.Pile(12, U.Sous(L.T("Corrigez les valeurs mal lues (laisser vide si absente). Les indicateurs de style sont recalculés à partir de ces valeurs.")),
            zoneAlertes, defilement, resume);

        AnalyseStyleJeuOcr Recalculer()
        {
            var valeurs = new Dictionary<string, ValeursStat>(StringComparer.Ordinal);
            foreach (var (k, (g, d)) in champs)
            {
                double? vg = Nombre(g.Text), vd = Nombre(d.Text);
                if (vg != null || vd != null) valeurs[k] = new ValeursStat(vg, vd);
            }
            var a = ParseurStatsFifa.AnalyserValeurs(valeurs, analyse.Cote, analyse.TexteBrut) with { Variante = analyse.Variante };
            zoneAlertes.Content = Alertes(a.Incoherences, a.Corrections)
                ?? U.T(L.T("✓ Aucune incohérence détectée."), Theme.TailleSm, FontWeights.SemiBold, "Accent");
            resume.Text = L.F("Mon équipe : {0} · confiance {1} % · {2}", a.Cote, a.Confiance, StyleJeuEvaluator.Resume(a.Indicateurs));
            return a;
        }

        Dialogue.Ouvrir(L.T("Vérifier les statistiques lues"), corps, new (string, string, Func<bool>)[]
        {
            (L.T("Continuer vers l'enregistrement"), "BoutonPrimaire", () => { var a = Recalculer(); continuer(a); return true; }),
            (L.T("Vérifier"), "", () => { Recalculer(); return false; }),
            (L.T("Annuler"), "", () => true)
        }, null, null, 640);
    }

    private static string Texte(double? v) => v is double x ? x.ToString("0.##", Fr) : "";

    /// <summary>Nombre saisi (virgule ou point décimal) ; vide ou illisible → absent.</summary>
    public static double? Nombre(string? s)
    {
        string t = (s ?? "").Trim().TrimEnd('%').Trim().Replace(',', '.');
        return t.Length > 0 && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= 0 ? v : null;
    }
}
