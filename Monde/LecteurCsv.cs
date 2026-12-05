using System.IO.Compression;
using System.Text;
using ScoutLink.Ui;

/// <summary>
/// Lecteur CSV en flux (RFC 4180) : guillemets, guillemets doublés, retours à la ligne dans un champ.
/// Les colonnes sont lues par NOM d'en-tête, ce qui tolère l'ajout ou le déplacement de colonnes
/// dans les jeux de données publics.
/// </summary>
public sealed class LecteurCsv : IDisposable
{
    private readonly TextReader _lecteur;
    private readonly Dictionary<string, int> _index;
    private string[] _ligne = Array.Empty<string>();

    public IReadOnlyCollection<string> Colonnes => _index.Keys;
    public long LignesLues { get; private set; }

    public LecteurCsv(TextReader lecteur)
    {
        _lecteur = lecteur;
        var entete = LireEnregistrement() ?? throw new InvalidDataException(L.T("Fichier CSV vide : en-tête absent."));
        _index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < entete.Length; i++)
        {
            string nom = entete[i].Trim().TrimStart('﻿');
            _index.TryAdd(nom, i);
        }
    }

    /// <summary>Ouvre un fichier .csv ou .csv.gz.</summary>
    public static LecteurCsv Ouvrir(string chemin)
    {
        Stream flux = File.OpenRead(chemin);
        if (chemin.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            flux = new GZipStream(flux, CompressionMode.Decompress);
        return new LecteurCsv(new StreamReader(flux, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16));
    }

    public bool A(string colonne) => _index.ContainsKey(colonne);

    /// <summary>Vérifie la présence des colonnes indispensables, avec un message clair.</summary>
    public void Exiger(string fichier, params string[] colonnes)
    {
        var manquantes = colonnes.Where(c => !_index.ContainsKey(c)).ToList();
        if (manquantes.Count > 0)
            throw new InvalidDataException(L.F("{0} : colonnes manquantes ({1}). Le format du jeu de données a peut-être changé.", fichier, string.Join(", ", manquantes)));
    }

    public bool Suivant()
    {
        var e = LireEnregistrement();
        if (e == null) return false;
        _ligne = e;
        LignesLues++;
        return true;
    }

    public string Texte(string colonne) =>
        _index.TryGetValue(colonne, out int i) && i < _ligne.Length ? _ligne[i] : "";

    public long? Entier(string colonne)
    {
        string t = Texte(colonne);
        if (t.Length == 0) return null;
        if (long.TryParse(t, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long n)) return n;
        // Certaines exportations écrivent "12.0" pour un entier.
        return double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d)
            && !double.IsNaN(d) && !double.IsInfinity(d) ? (long)Math.Round(d) : null;
    }

    public int EntierOu(string colonne, int defaut = 0)
    {
        long? n = Entier(colonne);
        return n is long v && v is >= int.MinValue and <= int.MaxValue ? (int)v : defaut;
    }

    private string[]? LireEnregistrement()
    {
        var champs = new List<string>();
        var champ = new StringBuilder();
        bool entreGuillemets = false, quelqueChose = false;

        while (true)
        {
            int c = _lecteur.Read();
            if (c == -1)
            {
                if (!quelqueChose) return null;
                champs.Add(champ.ToString());
                return champs.ToArray();
            }
            quelqueChose = true;
            char ch = (char)c;

            if (entreGuillemets)
            {
                if (ch == '"')
                {
                    if (_lecteur.Peek() == '"') { _lecteur.Read(); champ.Append('"'); }
                    else entreGuillemets = false;
                }
                else champ.Append(ch);
                continue;
            }

            switch (ch)
            {
                case '"': entreGuillemets = true; break;
                case ',': champs.Add(champ.ToString()); champ.Clear(); break;
                case '\r':
                    if (_lecteur.Peek() == '\n') _lecteur.Read();
                    champs.Add(champ.ToString());
                    return champs.ToArray();
                case '\n':
                    champs.Add(champ.ToString());
                    return champs.ToArray();
                default: champ.Append(ch); break;
            }
        }
    }

    public void Dispose() => _lecteur.Dispose();
}
