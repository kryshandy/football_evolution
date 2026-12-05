using System.Globalization;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using ScoutLink.Ui;

namespace ScoutLink.Rapports;

/// <summary>Palette du PDF : couleurs fixes, pensées pour l'impression (fond blanc).</summary>
internal static class CouleursPdf
{
    public static readonly XColor Encre = XColor.FromArgb(31, 41, 55);
    public static readonly XColor Gris = XColor.FromArgb(107, 114, 128);
    public static readonly XColor GrisClair = XColor.FromArgb(229, 231, 235);
    public static readonly XColor Zebre = XColor.FromArgb(246, 247, 249);
    public static readonly XColor Accent = XColor.FromArgb(16, 150, 94);
    public static readonly XColor AccentPale = XColor.FromArgb(220, 244, 233);
    public static readonly XColor Bleu = XColor.FromArgb(37, 99, 235);
    public static readonly XColor Orange = XColor.FromArgb(217, 119, 6);
    public static readonly XColor Rouge = XColor.FromArgb(200, 40, 40);
    public static readonly XColor Entete = XColor.FromArgb(17, 24, 39);
    public static readonly XColor[] Series = { Accent, Bleu, Orange };
}

/// <summary>
/// Mise en page A4 à flux vertical : curseur, sauts de page automatiques, texte retourné à la ligne,
/// tableaux, graphiques vectoriels (radar, courbe, barres) et pied de page numéroté.
/// </summary>
internal sealed class MisePageur : IDisposable
{
    public const double Largeur = 595.28, Hauteur = 841.89, Marge = 42, Pied = 44;
    public static double LargeurUtile => Largeur - 2 * Marge;

    private readonly PdfDocument _doc = new();
    private PdfPage? _page;
    private XGraphics? _g;
    private double _y;
    private readonly string _piedTexte;

    public MisePageur(string titre, string piedTexte)
    {
        PolicesPdf.Installer();
        _doc.Info.Title = titre;
        _doc.Info.Creator = "ScoutLink";
        _doc.Info.Author = "ScoutLink";
        _piedTexte = piedTexte;
        NouvellePage();
    }

    public int NbPages => _doc.PageCount;
    public double Y { get => _y; set => _y = value; }
    public XGraphics G => _g!;
    public double Reste => Hauteur - Pied - _y;

    // ---- polices
    public static XFont Police(double taille, bool gras = false) => new(PolicesPdf.Famille, taille, gras ? XFontStyleEx.Bold : XFontStyleEx.Regular);

    public static string Nettoyer(string? s) =>
        (s ?? "").Replace(' ', ' ').Replace(' ', ' ').Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');

    public void NouvellePage()
    {
        _g?.Dispose();
        _page = _doc.AddPage();
        _page.Size = PageSize.A4;
        _g = XGraphics.FromPdfPage(_page);
        _y = Marge;
    }

    /// <summary>Saute de page si la hauteur demandée ne tient pas.</summary>
    public void Besoin(double h)
    {
        if (_y + h > Hauteur - Pied) NouvellePage();
    }

    public void Espace(double h) => _y += h;

    // ---- texte

    public double Mesure(string texte, XFont f) => _g!.MeasureString(Nettoyer(texte), f).Width;

    public List<string> Lignes(string texte, XFont f, double largeur)
    {
        var res = new List<string>();
        foreach (var brut in (texte ?? "").Split((char)10))
        {
            string para = Nettoyer(brut);
            string ligne = "";
            foreach (string mot in para.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string essai = ligne.Length == 0 ? mot : ligne + " " + mot;
                if (ligne.Length > 0 && Mesure(essai, f) > largeur) { res.Add(ligne); ligne = mot; }
                else ligne = essai;
            }
            if (ligne.Length > 0) res.Add(ligne);
        }
        return res;
    }

    public string Tronquer(string texte, XFont f, double largeur)
    {
        texte = Nettoyer(texte);
        if (Mesure(texte, f) <= largeur) return texte;
        while (texte.Length > 1 && Mesure(texte + "…", f) > largeur) texte = texte[..^1];
        return texte.TrimEnd() + "…";
    }

    /// <summary>Paragraphe qui peut s'étendre sur plusieurs pages ; renvoie la hauteur occupée.</summary>
    public void Paragraphe(string texte, double taille = 10, XColor? couleur = null, bool gras = false, double x = Marge, double? largeur = null, double interligne = 1.35)
    {
        var f = Police(taille, gras);
        var pinceau = new XSolidBrush(couleur ?? CouleursPdf.Encre);
        double h = taille * interligne;
        foreach (string l in Lignes(texte, f, largeur ?? LargeurUtile))
        {
            Besoin(h);
            _g!.DrawString(l, f, pinceau, x, _y, XStringFormats.TopLeft);
            _y += h;
        }
    }

    public void Texte(string texte, double x, double y, XFont f, XColor couleur, XStringFormat? format = null) =>
        _g!.DrawString(Nettoyer(texte), f, new XSolidBrush(couleur), x, y, format ?? XStringFormats.TopLeft);

    public void TexteDroite(string texte, double xDroite, double y, XFont f, XColor couleur)
    {
        texte = Nettoyer(texte);
        _g!.DrawString(texte, f, new XSolidBrush(couleur), xDroite - Mesure(texte, f), y, XStringFormats.TopLeft);
    }

    public void TexteCentre(string texte, double xCentre, double y, XFont f, XColor couleur)
    {
        texte = Nettoyer(texte);
        _g!.DrawString(texte, f, new XSolidBrush(couleur), xCentre - Mesure(texte, f) / 2, y, XStringFormats.TopLeft);
    }

    // ---- structure

    public void Titre(string texte)
    {
        Besoin(40);
        Espace(10);
        Texte(texte, Marge, _y, Police(13, true), CouleursPdf.Entete);
        _y += 19;
        _g!.DrawRectangle(new XSolidBrush(CouleursPdf.Accent), Marge, _y, 34, 2.2);
        _g.DrawLine(new XPen(CouleursPdf.GrisClair, 0.8), Marge + 36, _y + 1, Largeur - Marge, _y + 1);
        _y += 10;
    }

    /// <summary>Bandeau d'en-tête de document : fond sombre, titre, sous-titre.</summary>
    public void Bandeau(string titre, string sousTitre, string? droite = null)
    {
        const double h = 78;
        _g!.DrawRectangle(new XSolidBrush(CouleursPdf.Entete), 0, 0, Largeur, h + 14);
        _g.DrawRectangle(new XSolidBrush(CouleursPdf.Accent), 0, h + 14, Largeur, 3);
        string t = Tronquer(titre, Police(24, true), LargeurUtile - (droite != null ? 110 : 0));
        Texte(t, Marge, 20, Police(24, true), XColors.White);
        Texte(Tronquer(sousTitre, Police(10.5), LargeurUtile), Marge, 56, Police(10.5), XColor.FromArgb(209, 213, 219));
        if (droite != null)
        {
            double r = Largeur - Marge;
            _g.DrawEllipse(new XSolidBrush(CouleursPdf.Accent), r - 62, 14, 62, 62);
            TexteCentre(droite, r - 31, 26, Police(22, true), XColors.White);
            TexteCentre(L.T("forme /100"), r - 31, 54, Police(7.5), XColors.White);
        }
        _y = h + 32;
    }

    public void Pastilles(IEnumerable<string> textes)
    {
        var f = Police(8.5, true);
        double x = Marge;
        Besoin(22);
        foreach (string t in textes.Where(t => !string.IsNullOrWhiteSpace(t)))
        {
            double w = Mesure(t, f) + 14;
            if (x + w > Largeur - Marge) { x = Marge; _y += 22; Besoin(22); }
            _g!.DrawRoundedRectangle(new XSolidBrush(CouleursPdf.AccentPale), x, _y, w, 17, 8, 8);
            Texte(t, x + 7, _y + 3, f, CouleursPdf.Entete);
            x += w + 6;
        }
        _y += 24;
    }

    // ---- tableau

    public void Tableau(IReadOnlyList<string> entetes, IReadOnlyList<double> poids, IReadOnlyList<IReadOnlyList<string>> lignes, IReadOnlyList<bool>? droite = null, double tailleTexte = 8.5)
    {
        double total = poids.Sum();
        var largeurs = poids.Select(p => p / total * LargeurUtile).ToArray();
        var fEnt = Police(tailleTexte, true);
        var fCell = Police(tailleTexte);
        double h = tailleTexte + 9;

        void Entete()
        {
            Besoin(h * 2);
            _g!.DrawRectangle(new XSolidBrush(CouleursPdf.Entete), Marge, _y, LargeurUtile, h);
            double x = Marge;
            for (int c = 0; c < entetes.Count; c++)
            {
                if (droite?[c] == true) TexteDroite(Tronquer(entetes[c], fEnt, largeurs[c] - 10), x + largeurs[c] - 5, _y + 4, fEnt, XColors.White);
                else Texte(Tronquer(entetes[c], fEnt, largeurs[c] - 10), x + 5, _y + 4, fEnt, XColors.White);
                x += largeurs[c];
            }
            _y += h;
        }

        Entete();
        for (int i = 0; i < lignes.Count; i++)
        {
            if (_y + h > Hauteur - Pied) { NouvellePage(); Entete(); }
            if (i % 2 == 1) _g!.DrawRectangle(new XSolidBrush(CouleursPdf.Zebre), Marge, _y, LargeurUtile, h);
            double x = Marge;
            for (int c = 0; c < entetes.Count && c < lignes[i].Count; c++)
            {
                string cell = Tronquer(lignes[i][c], fCell, largeurs[c] - 10);
                if (droite?[c] == true) TexteDroite(cell, x + largeurs[c] - 5, _y + 4, fCell, CouleursPdf.Encre);
                else Texte(cell, x + 5, _y + 4, fCell, CouleursPdf.Encre);
                x += largeurs[c];
            }
            _y += h;
        }
        _g!.DrawLine(new XPen(CouleursPdf.GrisClair, 0.8), Marge, _y, Largeur - Marge, _y);
        _y += 8;
    }

    // ---- graphiques

    /// <summary>Barre horizontale 0-100 avec libellé et valeur.</summary>
    public void Jauge(string libelle, int valeur, XColor? couleur = null, double x = Marge, double largeur = 250)
    {
        Besoin(20);
        var f = Police(8.5);
        Texte(libelle, x, _y + 2, f, CouleursPdf.Gris);
        double bx = x + 118, bw = largeur - 118 - 28;
        _g!.DrawRoundedRectangle(new XSolidBrush(CouleursPdf.GrisClair), bx, _y + 4, bw, 8, 4, 4);
        double w = Math.Max(0, Math.Min(100, valeur)) / 100.0 * bw;
        if (w > 1) _g.DrawRoundedRectangle(new XSolidBrush(couleur ?? CouleursPdf.Accent), bx, _y + 4, w, 8, 4, 4);
        TexteDroite(valeur.ToString(CultureInfo.InvariantCulture), x + largeur, _y + 2, Police(8.5, true), CouleursPdf.Encre);
        _y += 18;
    }

    /// <summary>Radar (toiles d'araignée) ; plusieurs séries superposées. Hauteur occupée : taille.</summary>
    public void Radar(IReadOnlyList<string> axes, IReadOnlyList<(string Nom, IReadOnlyList<double> Valeurs)> series, double taille = 190, double? xCentre = null, double max = 100)
    {
        Besoin(taille + 24);
        int n = axes.Count;
        double cx = xCentre ?? Largeur / 2, cy = _y + taille / 2 + 8, r = taille / 2 - 24;
        XPoint P(int i, double rayon) =>
            new(cx + rayon * Math.Sin(2 * Math.PI * i / n), cy - rayon * Math.Cos(2 * Math.PI * i / n));
        var grille = new XPen(CouleursPdf.GrisClair, 0.7);
        for (int k = 1; k <= 4; k++)
            _g!.DrawPolygon(grille, Enumerable.Range(0, n).Select(i => P(i, r * k / 4)).ToArray());
        for (int i = 0; i < n; i++) _g!.DrawLine(grille, new XPoint(cx, cy), P(i, r));
        var fe = Police(8, true);
        for (int i = 0; i < n; i++)
        {
            var p = P(i, r + 12);
            string t = Nettoyer(axes[i]);
            double w = Mesure(t, fe);
            double tx = Math.Abs(p.X - cx) < 4 ? p.X - w / 2 : p.X > cx ? p.X - 2 : p.X - w + 2;
            _g!.DrawString(t, fe, new XSolidBrush(CouleursPdf.Gris), tx, p.Y - 5, XStringFormats.TopLeft);
        }
        for (int s = 0; s < series.Count; s++)
        {
            var c = CouleursPdf.Series[s % CouleursPdf.Series.Length];
            var pts = Enumerable.Range(0, n).Select(i => P(i, r * Math.Clamp(series[s].Valeurs[i] / max, 0, 1))).ToArray();
            _g!.DrawPolygon(new XPen(c, 1.8), new XSolidBrush(XColor.FromArgb(55, c.R, c.G, c.B)), pts, XFillMode.Winding);
            foreach (var p in pts) _g.DrawEllipse(new XSolidBrush(c), p.X - 2.2, p.Y - 2.2, 4.4, 4.4);
        }
        _y += taille + 8;
    }

    /// <summary>Légende horizontale de séries colorées.</summary>
    public void Legende(IReadOnlyList<string> noms, double? xCentre = null)
    {
        var f = Police(8.5, true);
        double total = noms.Sum(n => Mesure(n, f) + 24);
        double x = (xCentre ?? Largeur / 2) - total / 2;
        Besoin(16);
        for (int i = 0; i < noms.Count; i++)
        {
            var c = CouleursPdf.Series[i % CouleursPdf.Series.Length];
            _g!.DrawEllipse(new XSolidBrush(c), x, _y + 3, 7, 7);
            Texte(noms[i], x + 11, _y + 1, f, CouleursPdf.Encre);
            x += Mesure(noms[i], f) + 24;
        }
        _y += 18;
    }

    /// <summary>Courbe avec axes, quadrillage, points et valeurs.</summary>
    public void Courbe(IReadOnlyList<(string Etiquette, double Valeur)> points, double hauteur = 130, double? min = null, double? max = null,
        Func<double, string>? format = null, XColor? couleur = null, double x = Marge, double? largeur = null)
    {
        Besoin(hauteur + 12);
        double w = largeur ?? LargeurUtile;
        format ??= v => v.ToString("0", CultureInfo.InvariantCulture);
        var f = Police(7.5);
        const double gauche = 34, bas = 18, haut = 10;
        double mn = min ?? points.Min(p => p.Valeur), mx = max ?? points.Max(p => p.Valeur);
        if (mx - mn < 1e-9) { mx += 1; mn = Math.Max(0, mn - 1); }
        double pad = (mx - mn) * 0.1;
        if (min == null) mn = Math.Max(0, mn - pad);
        if (max == null) mx += pad;
        double top = _y + haut, hh = hauteur - haut - bas, ww = w - gauche - 10;
        double X(int i) => points.Count == 1 ? x + gauche + ww / 2 : x + gauche + 6 + i * (ww - 12) / (points.Count - 1);
        double Y(double v) => top + hh * (1 - (v - mn) / (mx - mn));
        var grille = new XPen(CouleursPdf.GrisClair, 0.6);
        for (int k = 0; k <= 4; k++)
        {
            double v = mn + (mx - mn) * k / 4, y = Y(v);
            _g!.DrawLine(grille, x + gauche, y, x + w - 10, y);
            TexteDroite(format(v), x + gauche - 4, y - 5, f, CouleursPdf.Gris);
        }
        var c = couleur ?? CouleursPdf.Accent;
        var pts = points.Select((p, i) => new XPoint(X(i), Y(p.Valeur))).ToArray();
        if (pts.Length >= 2) _g!.DrawLines(new XPen(c, 2), pts);
        int pas = Math.Max(1, (int)Math.Ceiling(points.Count / 9.0));
        for (int i = 0; i < pts.Length; i++)
        {
            _g!.DrawEllipse(new XSolidBrush(XColors.White), pts[i].X - 3, pts[i].Y - 3, 6, 6);
            _g.DrawEllipse(new XPen(c, 1.6), pts[i].X - 3, pts[i].Y - 3, 6, 6);
            if (i % pas == 0 || i == pts.Length - 1)
            {
                TexteCentre(points[i].Etiquette, pts[i].X, top + hh + 4, f, CouleursPdf.Gris);
                if (points.Count <= 10) TexteCentre(format(points[i].Valeur), pts[i].X, pts[i].Y - 13, Police(7.5, true), CouleursPdf.Encre);
            }
        }
        _y += hauteur + 6;
    }

    /// <summary>Barres horizontales groupées : une paire (série 1, série 2) par ligne.</summary>
    public void BarresComparees(IReadOnlyList<string> libelles, IReadOnlyList<double> a, IReadOnlyList<double?> b, string nomA, string nomB, double max = 100)
    {
        double ligne = b.Any(v => v.HasValue) ? 26 : 16;
        Besoin(Math.Min(libelles.Count * ligne + 22, 260));
        var f = Police(8.5);
        double bx = Marge + 92, bw = LargeurUtile - 92 - 34;
        for (int i = 0; i < libelles.Count; i++)
        {
            Besoin(ligne);
            Texte(libelles[i], Marge, _y + 2, f, CouleursPdf.Encre);
            double wa = Math.Clamp(a[i] / max, 0, 1) * bw;
            _g!.DrawRectangle(new XSolidBrush(CouleursPdf.Accent), bx, _y + 2, Math.Max(wa, 1), 7);
            TexteDroite(a[i].ToString("0", CultureInfo.InvariantCulture), Largeur - Marge, _y, Police(8, true), CouleursPdf.Encre);
            if (b[i] is double vb)
            {
                double wb = Math.Clamp(vb / max, 0, 1) * bw;
                _g.DrawRectangle(new XSolidBrush(CouleursPdf.Gris), bx, _y + 11, Math.Max(wb, 1), 6);
                TexteDroite(vb.ToString("0", CultureInfo.InvariantCulture), Largeur - Marge, _y + 9, Police(7.5), CouleursPdf.Gris);
            }
            _y += ligne;
        }
        var fl = Police(8);
        _g!.DrawRectangle(new XSolidBrush(CouleursPdf.Accent), bx, _y + 4, 8, 6);
        Texte(nomA, bx + 12, _y + 2, fl, CouleursPdf.Encre);
        if (b.Any(v => v.HasValue))
        {
            double x2 = bx + 12 + Mesure(nomA, fl) + 16;
            _g.DrawRectangle(new XSolidBrush(CouleursPdf.Gris), x2, _y + 4, 8, 6);
            Texte(nomB, x2 + 12, _y + 2, fl, CouleursPdf.Gris);
        }
        _y += 18;
    }

    // ---- sortie

    /// <summary>Dessine le pied de page de chaque page (numéros « 1/3 ») puis enregistre le fichier.</summary>
    public void Enregistrer(string chemin)
    {
        _g?.Dispose();
        _g = null;
        int total = _doc.PageCount;
        var f = Police(7.5);
        for (int i = 0; i < total; i++)
        {
            using var g = XGraphics.FromPdfPage(_doc.Pages[i]);
            g.DrawLine(new XPen(CouleursPdf.GrisClair, 0.8), Marge, Hauteur - Pied + 8, Largeur - Marge, Hauteur - Pied + 8);
            g.DrawString(Nettoyer(_piedTexte), f, new XSolidBrush(CouleursPdf.Gris), Marge, Hauteur - Pied + 14, XStringFormats.TopLeft);
            string num = $"{i + 1}/{total}";
            g.DrawString(num, f, new XSolidBrush(CouleursPdf.Gris), Largeur - Marge - g.MeasureString(num, f).Width, Hauteur - Pied + 14, XStringFormats.TopLeft);
        }
        _doc.Save(chemin);
    }

    public void Dispose()
    {
        _g?.Dispose();
        _doc.Dispose();
    }
}
