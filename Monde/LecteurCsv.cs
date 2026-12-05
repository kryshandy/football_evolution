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

    /// <summary>Longueur maximale d'un champ (caractères).</summary>
    public const int TailleMaxChamp = 64 * 1024;
    /// <summary>Nombre maximal de champs par enregistrement.</summary>
    public const int NbMaxChamps = 512;
    /// <summary>Enregistrements ignorés car hors limites.</summary>
    public long EnregistrementsIgnores { get; private set; }

    public LecteurCsv(TextReader lecteur)
    {
        _lecteur = lecteur;
        var entete = LireEnregistrement(out bool enteteInvalide) ?? throw new InvalidDataException(L.T("Fichier CSV vide : en-tête absent."));
        if (enteteInvalide) throw new InvalidDataException(L.T("Fichier CSV invalide : en-tête hors limites."));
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
        while (true)
        {
            var e = LireEnregistrement(out bool invalide);
            if (e == null) return false;
            if (invalide)
            {
                EnregistrementsIgnores++;
                if (EnregistrementsIgnores == 1)
                    Journal.Info($"CSV : enregistrement ignoré (champ de plus de {TailleMaxChamp} caractères ou plus de {NbMaxChamps} champs) ; les suivants seront comptés sans nouveau message.");
                continue;
            }
            _ligne = e;
            LignesLues++;
            return true;
        }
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

    /// <summary>Lit un enregistrement ; <paramref name="invalide"/> vaut true si un champ ou l'enregistrement dépasse les limites.</summary>
    private string[]? LireEnregistrement(out bool invalide)
    {
        var champs = new List<string>();
        var champ = new StringBuilder();
        bool entreGuillemets = false, quelqueChose = false;
        bool depasse = false;
        invalide = false;

        void Ajouter(char ch)
        {
            if (champ.Length >= TailleMaxChamp) depasse = true;
            else champ.Append(ch);
        }

        void Terminer()
        {
            if (champs.Count >= NbMaxChamps) depasse = true;
            else champs.Add(champ.ToString());
            champ.Clear();
        }

        while (true)
        {
            int c = _lecteur.Read();
            if (c == -1)
            {
                if (!quelqueChose) return null;
                Terminer();
                { invalide = depasse; return champs.ToArray(); }
            }
            quelqueChose = true;
            char ch = (char)c;

            if (entreGuillemets)
            {
                if (ch == '"')
                {
                    if (_lecteur.Peek() == '"') { _lecteur.Read(); Ajouter('"'); }
                    else entreGuillemets = false;
                }
                else Ajouter(ch);
                continue;
            }

            switch (ch)
            {
                case '"': entreGuillemets = true; break;
                case ',': Terminer(); break;
                case '\r':
                    if (_lecteur.Peek() == '\n') _lecteur.Read();
                    Terminer();
                    { invalide = depasse; return champs.ToArray(); }
                case '\n':
                    Terminer();
                    { invalide = depasse; return champs.ToArray(); }
                default: Ajouter(ch); break;
            }
        }
    }

    public void Dispose() => _lecteur.Dispose();
}
