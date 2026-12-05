using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace ScoutLink.Ui;

/// <summary>Base des graphiques : redessin automatique au changement de thème.</summary>
public abstract class GraphiqueBase : FrameworkElement
{
    protected GraphiqueBase()
    {
        Loaded += (_, _) => Theme.Change += Redessiner;
        Unloaded += (_, _) => Theme.Change -= Redessiner;
    }

    private void Redessiner() => InvalidateVisual();

    protected static readonly Typeface Fonte = new(Theme.Police, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    protected static readonly Typeface FonteGras = new(Theme.Police, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    protected FormattedText Texte(string t, double taille, Brush b, bool gras = false) =>
        new(t, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, gras ? FonteGras : Fonte, taille, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected static Pen Trait(Brush b, double e, bool pointille = false)
    {
        var p = new Pen(b, e) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        if (pointille) p.DashStyle = new DashStyle(new double[] { 3, 3 }, 0);
        p.Freeze();
        return p;
    }

    protected static Brush Alpha(Brush b, byte a)
    {
        if (b is not SolidColorBrush s) return b;
        var c = s.Color; c.A = a;
        var r = new SolidColorBrush(c); r.Freeze();
        return r;
    }
}

/// <summary>Anneau de score 0-100 avec la valeur au centre.</summary>
public sealed class Anneau : GraphiqueBase
{
    private readonly int _valeur;
    private readonly string _cle;
    private readonly string? _legende;

    public Anneau(int valeur, double taille, string? cleCouleur = null, string? legende = null)
    {
        _valeur = valeur; _cle = cleCouleur ?? Theme.CleNiveau(valeur); _legende = legende;
        Width = Height = taille;
        System.Windows.Automation.AutomationProperties.SetName(this, (legende ?? L.T("Score")) + " " + (valeur < 0 ? L.T("inconnu") : L.F("{0} sur 100", valeur)));
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double t = Math.Min(ActualWidth, ActualHeight), e = Math.Max(4, t * 0.09), r = (t - e) / 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        drawingContext.DrawEllipse(null, Trait(Theme.B("Surface2"), e), c, r, r);
        if (_valeur > 0)
        {
            double a = Math.Clamp(_valeur, 0, 100) / 100.0 * 359.99;
            var debut = new Point(c.X, c.Y - r);
            double rad = (a - 90) * Math.PI / 180;
            var fin = new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(debut, false, false);
                ctx.ArcTo(fin, new Size(r, r), 0, a > 180, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            drawingContext.DrawGeometry(null, Trait(Theme.B(_cle), e), g);
        }
        var txt = Texte(_valeur < 0 ? "—" : _valeur.ToString(CultureInfo.InvariantCulture), t * (_legende == null ? 0.3 : 0.27), Theme.B("Texte"), true);
        double dy = _legende == null ? 0 : -t * 0.07;
        drawingContext.DrawText(txt, new Point(c.X - txt.Width / 2, c.Y - txt.Height / 2 + dy));
        if (_legende != null)
        {
            var l = Texte(_legende, Math.Max(9, t * 0.11), Theme.B("Texte2"));
            drawingContext.DrawText(l, new Point(c.X - l.Width / 2, c.Y + t * 0.1));
        }
    }
}

/// <summary>Courbe temporelle avec aire, points, valeurs et projection en pointillés.</summary>
public sealed class Courbe : GraphiqueBase
{
    private readonly IReadOnlyList<(string Etiquette, double Valeur)> _pts;
    private readonly Func<double, string> _format;
    private readonly bool _projection;
    private readonly double? _min, _max;
    private readonly string _cle;
    private readonly bool _valeurs;

    public Courbe(IReadOnlyList<(string, double)> points, Func<double, string>? format = null, bool derniereEstProjection = false,
        double? min = null, double? max = null, string cleCouleur = "Accent", double hauteur = 240, bool afficherValeurs = true)
    {
        _pts = points; _format = format ?? (v => v.ToString("0", CultureInfo.InvariantCulture)); _projection = derniereEstProjection;
        _min = min; _max = max; _cle = cleCouleur; Height = hauteur; _valeurs = afficherValeurs;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double W = ActualWidth, H = ActualHeight;
        if (W < 40 || _pts.Count == 0) return;
        const double L = 56, R = 18, T = 24, B = 30;
        double mn = _min ?? _pts.Min(p => p.Valeur), mx = _max ?? _pts.Max(p => p.Valeur);
        if (mx - mn < 1e-9) { mx += 1; mn = Math.Max(0, mn - 1); }
        double marge = (mx - mn) * 0.08;
        if (_min == null) mn = Math.Max(0, mn - marge);
        if (_max == null) mx += marge;
        double X(int i) => _pts.Count == 1 ? (L + W - R) / 2 : L + 10 + i * (W - L - R - 20) / (_pts.Count - 1);
        double Y(double v) => T + (H - T - B) * (1 - (v - mn) / (mx - mn));

        var grille = Trait(Theme.B("Bordure"), 1);
        var texte2 = Theme.B("Texte2");
        for (int k = 0; k <= 4; k++)
        {
            double v = mn + (mx - mn) * k / 4, y = Y(v);
            drawingContext.DrawLine(grille, new Point(L, y), new Point(W - R, y));
            var t = Texte(_format(v), 11, texte2);
            drawingContext.DrawText(t, new Point(L - 8 - t.Width, y - t.Height / 2));
        }

        var couleur = Theme.B(_cle);
        int reels = _projection ? _pts.Count - 1 : _pts.Count;
        if (reels >= 2)
        {
            var aire = new StreamGeometry();
            using (var ctx = aire.Open())
            {
                ctx.BeginFigure(new Point(X(0), H - B), true, true);
                for (int i = 0; i < reels; i++) ctx.LineTo(new Point(X(i), Y(_pts[i].Valeur)), true, true);
                ctx.LineTo(new Point(X(reels - 1), H - B), true, true);
            }
            aire.Freeze();
            drawingContext.DrawGeometry(Alpha(couleur, 0x30), null, aire);
        }
        var trait = Trait(couleur, 2.5);
        for (int i = 1; i < _pts.Count; i++)
            drawingContext.DrawLine(_projection && i == _pts.Count - 1 ? Trait(couleur, 2.5, true) : trait,
                new Point(X(i - 1), Y(_pts[i - 1].Valeur)), new Point(X(i), Y(_pts[i].Valeur)));

        int pas = Math.Max(1, (int)Math.Ceiling(_pts.Count / Math.Max(1, (W - L - R) / 70)));
        var fond = Theme.B("Surface");
        for (int i = 0; i < _pts.Count; i++)
        {
            var p = new Point(X(i), Y(_pts[i].Valeur));
            bool proj = _projection && i == _pts.Count - 1;
            if (_pts.Count <= 40) drawingContext.DrawEllipse(proj ? fond : couleur, Trait(couleur, 2), p, 4, 4);
            if (i % pas == 0 || i == _pts.Count - 1)
            {
                var e = Texte(_pts[i].Etiquette, 10.5, texte2);
                drawingContext.DrawText(e, new Point(Math.Clamp(p.X - e.Width / 2, 0, W - e.Width), H - B + 8));
                if (_valeurs)
                {
                    var v = Texte(_format(_pts[i].Valeur), 11.5, couleur, true);
                    drawingContext.DrawText(v, new Point(Math.Clamp(p.X - v.Width / 2, 0, W - v.Width), p.Y - v.Height - 6));
                }
            }
        }
    }
}

/// <summary>Barres groupées (jusqu'à 3 séries) avec légende.</summary>
public sealed class Barres : GraphiqueBase
{
    private readonly IReadOnlyList<string> _etiquettes;
    private readonly IReadOnlyList<(string Nom, string Cle, IReadOnlyList<double> Valeurs)> _series;

    public Barres(IReadOnlyList<string> etiquettes, IReadOnlyList<(string, string, IReadOnlyList<double>)> series, double hauteur = 240)
    {
        _etiquettes = etiquettes; _series = series; Height = hauteur;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double W = ActualWidth, H = ActualHeight;
        if (W < 40 || _etiquettes.Count == 0) return;
        const double L = 40, R = 12, T = 30, B = 30;
        double mx = Math.Max(4, _series.SelectMany(s => s.Valeurs).DefaultIfEmpty(0).Max());
        double pas = mx <= 10 ? 2 : mx <= 25 ? 5 : mx <= 60 ? 10 : mx <= 150 ? 25 : 50;
        mx = Math.Ceiling(mx / pas) * pas;
        double Y(double v) => T + (H - T - B) * (1 - v / mx);
        var grille = Trait(Theme.B("Bordure"), 1);
        var texte2 = Theme.B("Texte2");
        for (double v = 0; v <= mx; v += pas)
        {
            drawingContext.DrawLine(grille, new Point(L, Y(v)), new Point(W - R, Y(v)));
            var t = Texte(v.ToString("0", CultureInfo.InvariantCulture), 11, texte2);
            drawingContext.DrawText(t, new Point(L - 6 - t.Width, Y(v) - t.Height / 2));
        }
        double gw = (W - L - R) / _etiquettes.Count, bw = Math.Min(26, gw / (_series.Count + 1.5));
        for (int i = 0; i < _etiquettes.Count; i++)
        {
            double cx = L + gw * (i + 0.5), x0 = cx - bw * _series.Count / 2.0;
            for (int s = 0; s < _series.Count; s++)
            {
                double v = i < _series[s].Valeurs.Count ? _series[s].Valeurs[i] : 0;
                var b = Theme.B(_series[s].Cle);
                var rect = new Rect(x0 + s * bw + 1, Y(v), bw - 2, Math.Max(0, H - B - Y(v)));
                drawingContext.DrawRoundedRectangle(b, null, rect, 3, 3);
                if (v > 0 && bw >= 14)
                {
                    var t = Texte(v.ToString("0", CultureInfo.InvariantCulture), 10.5, b, true);
                    drawingContext.DrawText(t, new Point(rect.X + rect.Width / 2 - t.Width / 2, rect.Y - t.Height - 2));
                }
            }
            if (gw >= 44 || i % 2 == 0)
            {
                var e = Texte(_etiquettes[i], 10.5, texte2);
                drawingContext.DrawText(e, new Point(cx - e.Width / 2, H - B + 8));
            }
        }
        double lx = W - R;
        for (int s = _series.Count - 1; s >= 0; s--)
        {
            var t = Texte(_series[s].Nom, 11.5, Theme.B("Texte"));
            lx -= t.Width;
            drawingContext.DrawText(t, new Point(lx, 4));
            lx -= 16;
            drawingContext.DrawRoundedRectangle(Theme.B(_series[s].Cle), null, new Rect(lx, 7, 10, 10), 2, 2);
            lx -= 14;
        }
    }
}

/// <summary>Radar multi-axes (0-100), jusqu'à 3 séries superposées.</summary>
public sealed class Radar : GraphiqueBase
{
    private readonly IReadOnlyList<string> _axes;
    private readonly IReadOnlyList<(string Cle, IReadOnlyList<double> Valeurs)> _series;

    public Radar(IReadOnlyList<string> axes, IReadOnlyList<(string, IReadOnlyList<double>)> series, double taille = 280)
    {
        _axes = axes; _series = series; Width = taille; Height = taille * 0.9;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        int n = _axes.Count;
        if (n < 3) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2 + 4);
        double r = Math.Min(ActualWidth, ActualHeight) / 2 - 34;
        Point P(int i, double v) { double a = -Math.PI / 2 + i * 2 * Math.PI / n; return new Point(c.X + Math.Cos(a) * r * v / 100, c.Y + Math.Sin(a) * r * v / 100); }
        var grille = Trait(Theme.B("Bordure"), 1);
        foreach (int k in new[] { 25, 50, 75, 100 })
            for (int i = 0; i < n; i++) drawingContext.DrawLine(grille, P(i, k), P((i + 1) % n, k));
        for (int i = 0; i < n; i++) drawingContext.DrawLine(grille, c, P(i, 100));

        foreach (var (cle, vals) in _series)
        {
            var b = Theme.B(cle);
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(P(0, vals.Count > 0 ? vals[0] : 0), true, true);
                for (int i = 1; i < n; i++) ctx.LineTo(P(i, i < vals.Count ? vals[i] : 0), true, true);
            }
            g.Freeze();
            drawingContext.DrawGeometry(Alpha(b, 0x3A), Trait(b, 2.2), g);
            for (int i = 0; i < n; i++) drawingContext.DrawEllipse(b, null, P(i, i < vals.Count ? vals[i] : 0), 3.5, 3.5);
        }
        for (int i = 0; i < n; i++)
        {
            string lib = _axes[i] + (_series.Count == 1 && i < _series[0].Valeurs.Count ? " " + _series[0].Valeurs[i].ToString("0", CultureInfo.InvariantCulture) : "");
            var t = Texte(lib, 11.5, Theme.B("Texte2"));
            var p = P(i, 118);
            drawingContext.DrawText(t, new Point(Math.Clamp(p.X - t.Width / 2, 0, ActualWidth - t.Width), p.Y - t.Height / 2));
        }
    }
}

/// <summary>Mini-courbe de tendance pour les listes.</summary>
public sealed class Sparkline : GraphiqueBase
{
    private readonly IReadOnlyList<double> _v;
    private readonly string _cle;
    public Sparkline(IReadOnlyList<double> valeurs, string cle = "Accent", double l = 90, double h = 28) { _v = valeurs; _cle = cle; Width = l; Height = h; }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (_v.Count < 2) return;
        double mn = _v.Min(), mx = _v.Max(), W = ActualWidth, H = ActualHeight;
        if (mx - mn < 1e-9) mx = mn + 1;
        var p = Trait(Theme.B(_cle), 2);
        for (int i = 1; i < _v.Count; i++)
            drawingContext.DrawLine(p, new Point((i - 1) * (W - 4) / (_v.Count - 1) + 2, H - 3 - (_v[i - 1] - mn) / (mx - mn) * (H - 6)),
                           new Point(i * (W - 4) / (_v.Count - 1) + 2, H - 3 - (_v[i] - mn) / (mx - mn) * (H - 6)));
    }
}

/// <summary>Jauge horizontale 0-100 avec libellé et valeur.</summary>
public sealed class Jauge : GraphiqueBase
{
    private readonly string _libelle;
    private readonly int _v;
    private readonly string? _cle;
    public Jauge(string libelle, int valeur, string? cle = null) { _libelle = libelle; _v = valeur; _cle = cle; Height = 26; System.Windows.Automation.AutomationProperties.SetName(this, libelle + " " + valeur); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double W = ActualWidth;
        const double lib = 150, val = 36;
        var t = Texte(_libelle, 12.5, Theme.B("Texte2"));
        t.MaxTextWidth = lib - 8; t.Trimming = TextTrimming.CharacterEllipsis; t.MaxLineCount = 1;
        drawingContext.DrawText(t, new Point(0, (ActualHeight - t.Height) / 2));
        double x = lib, w = Math.Max(10, W - lib - val), y = ActualHeight / 2 - 4;
        drawingContext.DrawRoundedRectangle(Theme.B("Surface2"), null, new Rect(x, y, w, 8), 4, 4);
        drawingContext.DrawRoundedRectangle(Theme.B(_cle ?? Theme.CleNiveau(_v)), null, new Rect(x, y, w * Math.Clamp(_v, 0, 100) / 100.0, 8), 4, 4);
        var v = Texte(_v.ToString(CultureInfo.InvariantCulture), 13, Theme.B("Texte"), true);
        drawingContext.DrawText(v, new Point(W - v.Width, (ActualHeight - v.Height) / 2));
    }
}
