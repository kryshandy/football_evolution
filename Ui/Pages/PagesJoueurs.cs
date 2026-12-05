using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ScoutLink.Ui.Pages;

/// <summary>Mes joueurs : liste filtrable des fiches locales (talents et joueurs réels suivis).</summary>
public sealed class PageJoueurs : PageBase
{
    public override string Titre => L.T("Mes joueurs");
    public override string SousTitre => L.T("Talents observés et joueurs réels suivis");
    public override string Cle => "joueurs";

    private static string _q = "", _vue = "tous", _tri = "score";
    private readonly StackPanel _resultats = new();
    private readonly DispatcherTimer _delai = new() { Interval = TimeSpan.FromMilliseconds(200) };

    public static readonly U.Choix[] PostesLocaux =
        { new("Attaquant", L.T("Attaquant")), new("Milieu", L.T("Milieu")), new("Défenseur", L.T("Défenseur")), new("Gardien", L.T("Gardien")) };

    public override Task ChargerAsync()
    {
        var recherche = U.Champ(L.T("Filtrer par nom, club, pays…"), _q, 260);
        recherche.TextChanged += (_, _) => { _delai.Stop(); _delai.Start(); };
        _delai.Tick += (_, _) => { _delai.Stop(); _q = recherche.Text; Remplir(); };

        var vues = U.Segments(
            U.Segment(L.T("Tous"), "vue", _vue == "tous", () => { _vue = "tous"; Remplir(); }),
            U.Segment(L.T("Suivis"), "vue", _vue == "suivis", () => { _vue = "suivis"; Remplir(); }),
            U.Segment(L.T("Joueurs réels"), "vue", _vue == "reels", () => { _vue = "reels"; Remplir(); }),
            U.Segment(L.T("Talents"), "vue", _vue == "talents", () => { _vue = "talents"; Remplir(); }),
            U.Segment(L.T("Écart jeu/réalité"), "vue", _vue == "ecart", () => { _vue = "ecart"; Remplir(); }));
        var tri = U.Liste(new U.Choix[] { new("score", L.T("Trier : score")), new("forme", L.T("Trier : forme réelle")), new("progression", L.T("Trier : progression")),
            new("valeur", L.T("Trier : valeur")), new("ecart", L.T("Trier : écart jeu/réalité")), new("nom", L.T("Trier : nom")) }, _tri, v => { _tri = v; Remplir(); }, 200);

        var barre = U.Grille("*,Auto", 0,
            U.Flux(10, recherche, vues, tri),
            U.Ligne(8,
                U.Bouton(L.T("Nouveau joueur"), () => NouveauJoueur(Shell), "BoutonPrimaire", Ic.Ajouter).Bulle("Ctrl+N"),
                U.BoutonAsync(L.T("Sources web"), () => MajWeb(Shell.Depot), "", Ic.Web).Bulle(L.T("Met à jour les fiches depuis Wikipedia, Wikidata, TheSportsDB…")),
                U.BoutonIcone(Ic.Exporter, L.T("Exporter en CSV (Excel)"), () => Tache.Lancer(() => ExporterCsv(Shell.Depot))),
                U.BoutonIcone(Ic.Notes, L.T("Sauvegarder (JSON)"), () => Tache.Lancer(() => ExporterJson(Shell.Depot))),
                U.BoutonIcone(Ic.Importer, L.T("Restaurer une sauvegarde (JSON)"), () => Tache.Lancer(() => ImporterJson(Shell.Depot)))).Col(1));
        Contenu(U.Pile(16, barre.Repere("joueurs.barre"), _resultats.Repere("joueurs.liste")));
        Remplir();
        return Task.CompletedTask;
    }

    private void Remplir()
    {
        var tous = Shell.Depot.Tous();
        string q = IdentiteJoueur.Normaliser(_q);
        IEnumerable<Joueur> l = tous.Where(j => q.Length == 0 || IdentiteJoueur.Normaliser($"{j.Nom} {j.Club} {j.Pays} {j.Poste}").Contains(q, StringComparison.Ordinal));
        l = _vue switch { "suivis" => l.Where(j => j.Suivi), "reels" => l.Where(j => j.Reel), "talents" => l.Where(j => !j.Reel), "ecart" => l.Where(j => j.NotesJeu.Count > 0), _ => l };
        l = _tri switch
        {
            "forme" => l.OrderByDescending(j => j.Forme),
            "progression" => l.OrderByDescending(j => j.Delta),
            "valeur" => l.OrderByDescending(j => j.ValeurEur),
            "ecart" => l.OrderByDescending(j => NoteJeuVsReel.Principale(j) is { Verdict: not VerdictJeu.Indetermine } c ? Math.Abs(c.Ecart) : -1),
            "nom" => l.OrderBy(j => j.Nom, StringComparer.CurrentCultureIgnoreCase),
            _ => l.OrderByDescending(j => j.Score)
        };
        var liste = l.ToList();

        _resultats.Children.Clear();
        if (tous.Count == 0)
        {
            _resultats.Children.Add(U.Vide(Ic.Groupe, L.T("Aucun joueur pour l'instant"),
                L.T("Ajoutez un talent que vous observez, ou suivez un joueur réel depuis le classement mondial : sa carrière et sa forme seront mises à jour automatiquement."),
                U.Bouton(L.T("Nouveau joueur"), () => NouveauJoueur(Shell), "BoutonPrimaire", Ic.Ajouter),
                U.Bouton(L.T("Explorer le classement mondial"), () => Shell.Aller(() => new PageClassement()), "", Ic.Monde)));
            return;
        }

        var t = new Tableau(new Colonne[]
        {
            new(L.T("Joueur"), "2.4*"), new(L.T("Âge"), "52", true), new(L.T("Poste"), "*"), new(L.T("Score"), "70", true), new(L.T("Évolution"), "1.3*"),
            new(L.T("Forme réelle"), "100", true), new(L.T("Jeu vs réel"), "110"), new(L.T("Valeur"), "90", true), new("", "96")
        });
        foreach (var j in liste)
        {
            int id = j.Id;
            var evol = j.Carriere.Count >= 2
                ? (UIElement)U.Ligne(8, new Sparkline(j.Carriere.Select(s => (double)s.Note).ToList(), j.Niveau == "bon" ? "Accent" : "Attention", 70, 24),
                    U.Pastille(j.Delta >= 0 ? "+" + j.Delta : j.Delta.ToString(CultureInfo.InvariantCulture), j.Niveau == "bon" ? "Accent" : j.Delta < 0 ? "Danger" : "Attention"))
                : Tableau.Txt("—", "Texte2");
            var suivre = U.BoutonIcone(j.Suivi ? Ic.EtoilePleine : Ic.Etoile, j.Suivi ? L.T("Ne plus suivre") : L.T("Suivre"), () => { Shell.Depot.Basculer(id); Remplir(); }, j.Suivi ? "Attention" : "Texte2");
            bool choisi = PageComparer.Selection.Contains(id);
            var comparer = U.BoutonIcone(Ic.Comparer, choisi ? L.T("Retirer de la comparaison") : L.T("Ajouter à la comparaison"), () =>
            {
                if (!PageComparer.Basculer(id)) Notif.Attention(L.T("La comparaison est limitée à 3 joueurs."));
                Remplir();
            }, choisi ? "Accent" : "Texte2");
            t.Ajouter(() => Shell.Aller(() => new PageFicheJoueur(id)),
                U.Ligne(10, U.Avatar(j.Nom, j.Photo, 32), Tableau.DeuxLignes(j.Nom, $"{j.Club} · {j.Pays}" + (j.Reel ? L.T(" · réel") : ""))),
                Tableau.Txt(j.Age > 0 ? j.Age.ToString(CultureInfo.InvariantCulture) : "—"),
                Tableau.Txt(L.T(j.Poste), "Texte2"),
                Tableau.Txt(j.Score > 0 ? j.Score.ToString(CultureInfo.InvariantCulture) : "—", "Texte", true),
                evol,
                j.Forme >= 0 ? Monde.PuceForme(j.Forme) : Tableau.Txt("—", "Texte2"),
                PuceJeu(j),
                Tableau.Txt(U.Euros(j.ValeurEur)),
                U.Ligne(2, suivre, comparer));
        }
        _resultats.Children.Add(liste.Count == 0 ? U.Vide(Ic.Recherche, L.T("Aucun résultat"), L.T("Aucun joueur ne correspond à ce filtre.")) : U.Carte(t, 8));
        var sel = PageComparer.Selection.Count;
        _resultats.Children.Add(U.Grille("*,Auto", 0,
            U.Sous(L.F("{0} joueur(s) affiché(s) sur {1} · {2} suivi(s)", liste.Count, tous.Count, tous.Count(x => x.Suivi))),
            sel > 0 ? U.Bouton(L.F("Comparer ({0})", sel), () => Shell.Aller(() => new PageComparer()), "", Ic.Comparer).Col(1) : new Border()).Marge(4, 12, 4, 0));
    }

    /// <summary>Verdict « note du jeu vs forme réelle » du joueur (le plus marqué des jeux saisis), ou un tiret.</summary>
    private static UIElement PuceJeu(Joueur j)
    {
        if (NoteJeuVsReel.Principale(j) is not { } c) return Tableau.Txt("—", "Texte2");
        string court = c.Verdict switch { VerdictJeu.SousNote => L.T("Sous-noté"), VerdictJeu.SurNote => L.T("Sur-noté"), VerdictJeu.Coherent => L.T("Cohérent"), _ => L.T("Forme ?") };
        return U.Pastille(court + (c.Verdict is VerdictJeu.SousNote or VerdictJeu.SurNote ? " " + c.Ecart.ToString("+0;-0", CultureInfo.InvariantCulture) : ""), CarteNoteJeu.Cle(c.Verdict)).Bulle(c.Libelle);
    }

    // ---------------------------------------------------------------- actions statiques (palette, voix, menus)

    public static void NouveauJoueur(FenetrePrincipale f)
    {
        var nom = U.Champ(L.T("Prénom Nom"));
        var pays = U.Champ(L.T("Pays"));
        var age = U.ChampNombre(18, 10, 40);
        var poste = U.Liste(PostesLocaux, "Attaquant", null, double.NaN);
        var club = U.Champ(L.T("Club (facultatif)"));
        string video = ""; long taille = 0;
        var libelleVideo = U.Sous(L.T("Aucune vidéo — les notes de départ seront estimées puis modifiables."));
        var erreur = U.T("", Theme.TailleSm, null, "Danger");
        var choisirVideo = U.Bouton(L.T("Joindre une vidéo…"), () =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = L.T("Vidéos|*.mp4;*.mov;*.avi;*.mkv;*.webm|Tous les fichiers|*.*") };
            if (d.ShowDialog(f) != true) return;
            video = Path.GetFileName(d.FileName);
            taille = new FileInfo(d.FileName).Length;
            libelleVideo.Text = $"{video} ({taille / 1_048_576.0:0.#} Mo)";
        }, "", Ic.Camera);
        var corps = U.Pile(14,
            U.Etiquette(L.T("Nom"), nom),
            U.Grille("*,110", 12, U.Etiquette(L.T("Pays"), pays), U.Etiquette(L.T("Âge"), age)),
            U.Grille("*,*", 12, U.Etiquette(L.T("Poste"), poste), U.Etiquette(L.T("Club"), club)),
            U.Pile(6, U.Ligne(10, choisirVideo), libelleVideo,
                U.T(AnalyseurVideo.Simule ? L.T("Analyse vidéo en mode démonstration : les notes sont une estimation de départ, à corriger dans la fiche.") : "", Theme.TailleXs, null, "Texte2")),
            erreur);

        Dialogue.Ouvrir(L.T("Nouveau joueur"), corps, new (string, string, Func<bool>)[]
        {
            (L.T("Créer la fiche"), "BoutonPrimaire", () =>
            {
                var n = new NouveauJoueur(nom.Text.Trim(), pays.Text.Trim(), U.Entier(age.Text, 18), poste.Valeur(), club.Text.Trim(), video, taille);
                if (string.IsNullOrWhiteSpace(n.Nom) || string.IsNullOrWhiteSpace(n.Pays)) { erreur.Text = L.T("Le nom et le pays sont obligatoires."); return false; }
                if (!Serveur.Valider(n, out string msg)) { erreur.Text = msg; return false; }
                var (v, t, p, pl) = AnalyseurVideo.Analyser(n.Nom!, n.Pays!, video, taille);
                var j = f.Depot.Ajouter(new Joueur
                {
                    Nom = n.Nom!, Pays = n.Pays!, Age = Math.Clamp(n.Age, 10, 40), Poste = n.Poste ?? "Attaquant",
                    Club = string.IsNullOrWhiteSpace(n.Club) ? "Sans club" : n.Club, Vitesse = v, Technique = t, Passes = p, Placement = pl
                });
                Notif.Info(L.F("{0} ajouté.", j.Nom));
                f.Aller(() => new PageFicheJoueur(j.Id));
                return true;
            }),
            (L.T("Annuler"), "", () => true)
        }, null, nom, 560);
    }

    private static string? CheminSauvegarde(string titre, string filtre, string nomParDefaut)
    {
        var d = new Microsoft.Win32.SaveFileDialog { Title = titre, Filter = filtre, FileName = nomParDefaut };
        return d.ShowDialog(FenetrePrincipale.Instance) == true ? d.FileName : null;
    }

    public static async Task ExporterJson(IDepot depot)
    {
        string? chemin = CheminSauvegarde(L.T("Sauvegarder mes joueurs"), L.T("Sauvegarde ScoutLink|*.json"), $"scoutlink-{DateTime.Now:yyyy-MM-dd}.json");
        if (chemin == null) return;
        await File.WriteAllTextAsync(chemin, depot.Exporter(), Encoding.UTF8);
        Notif.Info(L.F("Sauvegarde enregistrée : {0}", Path.GetFileName(chemin)));
    }

    private static readonly System.Buffers.SearchValues<char> SpeciauxCsv = System.Buffers.SearchValues.Create(";\"\n\r");

    /// <summary>Cellule CSV protégée contre l'injection de formules (Excel / LibreOffice).</summary>
    public static string CelluleCsv(string? s)
    {
        s ??= "";
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0], StringComparison.Ordinal)) s = "'" + s;
        return s.AsSpan().IndexOfAny(SpeciauxCsv) >= 0 ? "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : s;
    }

    public static async Task ExporterCsv(IDepot depot)
    {
        string? chemin = CheminSauvegarde(L.T("Exporter pour Excel"), L.T("CSV (point-virgule)|*.csv"), $"scoutlink-{DateTime.Now:yyyy-MM-dd}.csv");
        if (chemin == null) return;
        var sb = new StringBuilder("Nom;Pays;Age;Poste;Club;Score;Niveau;Progression;FormeReelle;ValeurEur;Suivi;Reel;Saisons\r\n");
        foreach (var j in depot.Tous())
            sb.Append(string.Join(';', new[]
            {
                CelluleCsv(j.Nom), CelluleCsv(j.Pays), j.Age.ToString(CultureInfo.InvariantCulture), CelluleCsv(j.Poste), CelluleCsv(j.Club),
                j.Score.ToString(CultureInfo.InvariantCulture), CelluleCsv(j.Niveau), CelluleCsv(j.TexteProgres),
                j.Forme >= 0 ? j.Forme.ToString(CultureInfo.InvariantCulture) : "", j.ValeurEur > 0 ? j.ValeurEur.ToString(CultureInfo.InvariantCulture) : "",
                j.Suivi ? "oui" : "non", j.Reel ? "oui" : "non", j.Carriere.Count.ToString(CultureInfo.InvariantCulture)
            })).Append("\r\n");
        // BOM UTF-8 : Excel reconnaît les accents.
        await File.WriteAllTextAsync(chemin, sb.ToString(), new UTF8Encoding(true));
        Notif.Info(L.F("Export CSV enregistré : {0}", Path.GetFileName(chemin)));
    }

    /// <summary>Lit et valide une sauvegarde : rejette les éléments nuls, borne les valeurs.</summary>
    public static List<Joueur>? LireSauvegarde(string json, out string erreur)
    {
        erreur = "";
        List<Joueur>? liste = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            liste = doc.RootElement.ValueKind == JsonValueKind.Array
                ? JsonSerializer.Deserialize<List<Joueur>>(json, Serveur.Json)
                : JsonSerializer.Deserialize<DepotFichier>(json, Serveur.Json)?.Joueurs;
        }
        catch (JsonException ex) { erreur = L.F("Fichier JSON invalide : {0}", ex.Message); return null; }
        if (liste == null) { erreur = L.T("Le fichier ne contient pas de liste de joueurs."); return null; }
        if (liste.Any(j => j == null)) { erreur = L.T("Le fichier contient des entrées vides."); return null; }
        if (liste.Any(j => string.IsNullOrWhiteSpace(j.Nom))) { erreur = L.T("Le fichier contient des joueurs sans nom."); return null; }
        if (liste.Count > 100_000) { erreur = L.T("Fichier trop volumineux."); return null; }
        foreach (var j in liste)
        {
            j.Age = Math.Clamp(j.Age, 0, 60);
            j.Vitesse = Math.Clamp(j.Vitesse, 0, 100); j.Technique = Math.Clamp(j.Technique, 0, 100);
            j.Passes = Math.Clamp(j.Passes, 0, 100); j.Placement = Math.Clamp(j.Placement, 0, 100);
            j.Forme = Math.Clamp(j.Forme, -1, 100);
            j.Carriere ??= new(); j.Commentaires ??= new();
            j.Carriere.RemoveAll(s => s == null);
            j.Commentaires.RemoveAll(c => c == null);
            foreach (var s in j.Carriere) s.Note = Math.Clamp(s.Note, 0, 100);
        }
        return liste;
    }

    public static async Task ImporterJson(IDepot depot)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = L.T("Restaurer une sauvegarde"), Filter = L.T("Sauvegarde ScoutLink|*.json") };
        if (d.ShowDialog(FenetrePrincipale.Instance) != true) return;
        if (new FileInfo(d.FileName).Length > 50_000_000) { Notif.Erreur(L.T("Fichier trop volumineux (50 Mo maximum).")); return; }
        var liste = LireSauvegarde(await File.ReadAllTextAsync(d.FileName), out string erreur);
        if (liste == null) { Notif.Erreur(erreur); return; }
        int actuels = depot.Tous().Count;
        if (!await Dialogue.Confirmer(L.T("Restaurer la sauvegarde ?"),
                L.F("Les {0} fiche(s) actuelle(s) seront remplacées par les {1} fiche(s) de « {2} ». ", actuels, liste.Count, Path.GetFileName(d.FileName)) +
                L.T("Pensez à sauvegarder d'abord si besoin."), L.T("Remplacer"), true)) return;
        depot.Remplacer(liste);
        Notif.Info(L.F("{0} joueur(s) restauré(s).", depot.Tous().Count));
        FenetrePrincipale.Instance?.Recharger();
    }

    public static async Task MajWeb(IDepot depot)
    {
        Notif.Info(L.T("Mise à jour depuis les sources web…"));
        dynamic r = await SourcesWeb.MettreAJourAsync(depot, "tout");
        string detail = L.F("{0} ajout(s), {1} mise(s) à jour, {2} fiche(s) lue(s).", (int)r.ajouts, (int)r.misesAJour, (int)r.lus);
        if ((bool)r.ok) Notif.Info(L.F("Sources web : {0}", detail));
        else Notif.Attention(L.F("Sources web (partiel) : {0}", detail) + ((string?)r.erreur is string e ? " " + e : ""));
        FenetrePrincipale.Instance?.Recharger();
    }
}

/// <summary>Fiche d'un joueur suivi : notes, évolution, saisons, commentaires, style de jeu, synchronisation réelle.</summary>
public sealed class PageFicheJoueur : PageBase
{
    private readonly int _id;
    public PageFicheJoueur(int id) { _id = id; }
    public override string Titre => L.T("Fiche joueur");
    public override string Cle => "joueurs";

    private static readonly string[] AxesNotes = { L.T("Vitesse"), L.T("Technique"), L.T("Passes"), L.T("Placement") };
    private static readonly string[] AxesStyle = { L.T("Construction"), L.T("Pression"), L.T("Possession"), L.T("Transition"), L.T("Finition"), L.T("Créativité"), L.T("Discipline") };

    private static long? IdMonde(Joueur j) =>
        j.IdExterne.StartsWith(ServiceMonde.PrefixeId, StringComparison.Ordinal) &&
        long.TryParse(j.IdExterne.AsSpan(ServiceMonde.PrefixeId.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : null;

    public override Task ChargerAsync()
    {
        var j = Shell.Depot.Trouver(_id);
        if (j == null)
        {
            Contenu(U.Vide(Ic.Personne, L.T("Joueur introuvable"), L.T("Cette fiche a été supprimée."),
                U.Bouton(L.T("Retour à mes joueurs"), () => Shell.Aller(() => new PageJoueurs()), "BoutonPrimaire")));
            return Task.CompletedTask;
        }
        Shell.DefinirTitre(j.Nom, $"{j.Club} · {j.Pays}");
        var fr = L.Culture;
        long? idMonde = IdMonde(j);

        // ---- En-tête et actions
        var actions = U.Flux(8,
            U.Bouton(j.Suivi ? L.T("Suivi") : L.T("Suivre"), () => { Shell.Depot.Basculer(_id); Shell.Recharger(); }, j.Suivi ? "" : "BoutonPrimaire", j.Suivi ? Ic.EtoilePleine : Ic.Etoile)
                .Bulle(j.Suivi ? L.T("Cliquer pour ne plus suivre") : L.T("Suivre ce joueur")),
            idMonde is long im ? U.BoutonAsync(L.T("Synchroniser"), async () =>
            {
                var s = await Task.Run(() => ServiceMonde.Construire(im));
                if (s == null) { Notif.Attention(L.T("Joueur absent des données réelles actuelles.")); return; }
                Shell.Depot.Synchroniser(_id, s);
                Notif.Info(L.T("Fiche synchronisée avec les données réelles."));
                Shell.Recharger();
            }, "", Ic.Actualiser).Bulle(L.T("Met à jour club, âge, forme, valeur et saisons depuis l'Observatoire")) : null,
            idMonde is long im2 ? U.Bouton(L.T("Fiche Observatoire"), () => Shell.Aller(() => new PageFicheMonde(im2)), "", Ic.Monde) : null,
            idMonde is long im3 ? VuesHistorique.BoutonAlerte(im3, j.Nom) : null,
            U.BoutonAsync(L.T("Exporter en PDF"), () => ExportPdfUi.ExporterJoueur(j), "", Ic.Exporter).Bulle(L.T("Fiche de recrutement A4 : forme, notes, courbe, saisons, commentaires")),
            U.BoutonAsync(L.T("Importer API-Football"), () => ImporterApi(j), "", Ic.Telecharger).Bulle(L.T("Saisons détaillées (clé API-Football requise)")),
            U.BoutonAsync(L.T("ID API"), async () =>
            {
                var v = await Dialogue.Saisir(L.T("Identifiant API-Football"), L.T("ID numérique du joueur sur API-Football"), j.IdApi);
                if (v == null) return;
                if (v.Length == 0 || v.Length > 40 || !v.All(char.IsDigit)) { Notif.Erreur(L.T("L'identifiant doit être numérique.")); return; }
                Shell.Depot.DefinirIdApi(_id, v);
                Shell.Recharger();
            }, "BoutonFantome"),
            U.BoutonAsync(L.T("Supprimer"), async () =>
            {
                if (!await Dialogue.Confirmer(L.F("Supprimer {0} ?", j.Nom), L.T("La fiche, ses saisons et ses commentaires seront supprimés. Vous pourrez annuler pendant quelques secondes."), L.T("Supprimer"), true)) return;
                var copie = JsonSerializer.Deserialize<Joueur>(JsonSerializer.Serialize(j, Serveur.Json), Serveur.Json)!;
                Shell.Depot.Supprimer(_id);
                var depot = Shell.Depot;
                var f = Shell;
                Notif.Afficher(L.F("{0} supprimé.", j.Nom), "Attention", Ic.Supprimer, L.T("Annuler"), () =>
                {
                    var r = depot.Restaurer(copie);
                    if (r != null) f.Aller(() => new PageFicheJoueur(r.Id));
                }, 8);
                Shell.Aller(() => new PageJoueurs());
            }, "BoutonDanger", Ic.Supprimer));

        var pastilles = U.Flux(8, U.Pastille(L.T(j.Poste), "Info"), j.Age > 0 ? U.Pastille(L.F("{0} ans", j.Age), "Info") : null, U.Pastille(j.Pays, "Info"),
            j.Reel ? U.Pastille(L.T("Joueur réel"), "Accent", Ic.Monde) : U.Pastille(L.T("Talent observé"), "Info", Ic.Personne),
            j.ValeurEur > 0 ? U.Pastille(U.Euros(j.ValeurEur), "Info") : null,
            string.IsNullOrEmpty(j.SynchroLe) ? null : U.Pastille(L.F("Synchronisé le {0}", j.SynchroLe), "Info", Ic.Actualiser));
        var entete = U.Carte(U.Grille("Auto,*,Auto", 24,
            U.Avatar(j.Nom, j.Photo, 96),
            U.Pile(10, U.Titre(j.Nom, Theme.Taille3Xl), U.T(j.Club, Theme.TailleLg, null, "Texte2"), pastilles, actions),
            U.Ligne(18,
                j.Forme >= 0 ? new Anneau(j.Forme, 104, null, L.T("forme réelle")) : null,
                new Anneau(j.Score, 104, null, "score"))), 24);

        // ---- Notes (radar + édition)
        var champs = new[] { U.ChampNombre(j.Vitesse, 0, 100, 70), U.ChampNombre(j.Technique, 0, 100, 70), U.ChampNombre(j.Passes, 0, 100, 70), U.ChampNombre(j.Placement, 0, 100, 70) };
        var notes = U.Carte(U.Pile(10,
            U.Section(L.T("Notes d'observation")),
            new Radar(AxesNotes, new (string, IReadOnlyList<double>)[] { ("Accent", new double[] { j.Vitesse, j.Technique, j.Passes, j.Placement }) }, 250).Centre(),
            U.Grille("*,*,*,*", 8, AxesNotes.Select((a, i) => (UIElement)U.Etiquette(a, champs[i])).ToArray()),
            U.Bouton(L.T("Enregistrer les notes"), () =>
            {
                var n = new NotesEntree(U.Entier(champs[0].Text), U.Entier(champs[1].Text), U.Entier(champs[2].Text), U.Entier(champs[3].Text));
                if (!Serveur.Valider(n, out string m)) { Notif.Erreur(m); return; }
                Shell.Depot.MettreNotes(_id, n);
                Notif.Info(L.T("Notes enregistrées."));
                Shell.Recharger();
            }, "BoutonPrimaire").Gauche()));

        // ---- Évolution
        var carriere = j.Carriere;
        UIElement courbe;
        if (carriere.Count >= 2)
        {
            var pts = carriere.Select(s => (s.Periode, (double)s.Note)).ToList();
            // Projection linéaire prudente sur la saison suivante (bornée 0-100).
            double proj = Math.Clamp(carriere[^1].Note + j.Delta, 0, 100);
            pts.Add((L.T("proj."), proj));
            courbe = new Courbe(pts, derniereEstProjection: true, min: 0, max: 100);
        }
        else courbe = U.Sous(L.T("Ajoutez au moins deux saisons pour voir la courbe d'évolution et la projection."));
        var evolution = U.Carte(U.Pile(8,
            U.Grille("*,Auto", 0, U.Section(L.T("Évolution de la note")),
                U.Pastille(j.TexteProgres, j.Niveau == "bon" ? "Accent" : j.Niveau == "inconnu" ? "Info" : "Attention").Col(1)),
            courbe,
            carriere.Count >= 1 ? new Barres(carriere.Select(s => s.Periode).ToList(), new (string, string, IReadOnlyList<double>)[]
            {
                (L.T("Buts"), "Serie1", carriere.Select(s => (double)s.Buts).ToList()),
                (L.T("Passes décisives"), "Serie2", carriere.Select(s => (double)s.PassesDecisives).ToList())
            }, 200) : null));

        // ---- Saisons
        var ts = new Tableau(new Colonne[] { new(L.T("Saison"), "*"), new(L.T("Club"), "2*"), new(L.T("Matchs"), "*", true), new(L.T("Buts"), "*", true), new(L.T("PD"), "*", true), new(L.T("Note"), "*", true), new("", "48") });
        for (int i = carriere.Count - 1; i >= 0; i--)
        {
            var s = carriere[i];
            int index = i;
            ts.Ajouter(null, Tableau.Txt(s.Periode, "Texte", true), Tableau.Txt(s.Club, "Texte2"), Tableau.Txt(s.Matchs.ToString(fr)), Tableau.Txt(s.Buts.ToString(fr)),
                Tableau.Txt(s.PassesDecisives.ToString(fr)), Tableau.Txt(s.Note > 0 ? s.Note.ToString(fr) : "—", "Texte", true),
                U.BoutonIcone(Ic.Supprimer, L.F("Supprimer la saison {0}", s.Periode), () => { Shell.Depot.SupprimerSaison(_id, index); Shell.Recharger(); }, "Danger"));
        }
        int an = DateTime.Today.Month >= 7 ? DateTime.Today.Year : DateTime.Today.Year - 1;
        var periode = U.Champ("2025-26", $"{an}-{(an + 1) % 100:00}", 100);
        var clubS = U.Champ(L.T("Club"), j.Club, 160);
        var matchs = U.ChampNombre(0, 0, 200, 70); var buts = U.ChampNombre(0, 0, 200, 70); var pd = U.ChampNombre(0, 0, 200, 70); var note = U.ChampNombre(70, 0, 100, 70);
        var ajout = U.Flux(10, U.Etiquette(L.T("Saison"), periode), U.Etiquette(L.T("Club"), clubS), U.Etiquette(L.T("Matchs"), matchs), U.Etiquette(L.T("Buts"), buts),
            U.Etiquette(L.T("PD"), pd), U.Etiquette(L.T("Note /100"), note),
            U.Bouton(L.T("Ajouter"), () =>
            {
                string p = periode.Text.Trim();
                if (!System.Text.RegularExpressions.Regex.IsMatch(p, @"^\d{4}(-\d{2})?$")) { Notif.Erreur(L.T("Saison au format 2025-26 (ou 2025).")); return; }
                var ns = new NouvelleSaison(p, clubS.Text.Trim(), U.Entier(matchs.Text), U.Entier(buts.Text), U.Entier(pd.Text), U.Entier(note.Text));
                if (!Serveur.Valider(ns, out string m)) { Notif.Erreur(m); return; }
                Shell.Depot.AjouterSaison(_id, ns);
                Shell.Recharger();
            }, "BoutonPrimaire", Ic.Ajouter).Marge(0, 20, 0, 0));
        var saisons = U.Carte(U.Pile(10, U.Section(L.T("Saisons")), ts.Nombre > 0 ? ts : U.Sous(L.T("Aucune saison enregistrée.")), U.Separateur(6), ajout));

        // ---- Commentaires
        var com = new StackPanel();
        foreach (var c in j.Commentaires.AsEnumerable().Reverse().Take(30))
            com.Children.Add(U.Pile(2, U.Sous(c.Date), U.T(c.Texte, Theme.TailleMd)).Marge(0, 0, 0, 12));
        var saisie = U.Champ(L.T("Observation, point fort, contexte du match…"));
        saisie.AcceptsReturn = true; saisie.MinHeight = 64; saisie.TextWrapping = TextWrapping.Wrap; saisie.MaxLength = 1000;
        var commentaires = U.Carte(U.Pile(10, U.Section(L.T("Commentaires")), saisie,
            U.Bouton(L.T("Ajouter le commentaire"), () =>
            {
                if (string.IsNullOrWhiteSpace(saisie.Text)) return;
                Shell.Depot.AjouterCommentaire(_id, saisie.Text.Trim());
                Shell.Recharger();
            }, "").Gauche(),
            com.Children.Count > 0 ? com : U.Sous(L.T("Aucun commentaire."))));

        // ---- Style de jeu (sessions EA FC / eFootball liées)
        var sessions = StyleJeuService.PourJoueur(_id);
        UIElement style;
        if (sessions.Count > 0)
        {
            var m = MoyenneStyle(sessions);
            style = U.Carte(U.Pile(10, U.Section(L.F("Style de jeu ({0} session(s))", sessions.Count)),
                new Radar(AxesStyle, new (string, IReadOnlyList<double>)[] { ("Serie2", ValeursStyle(m)) }, 250).Centre(),
                U.T(StyleJeuEvaluator.Resume(m), Theme.TailleMd, null, "Texte2"),
                U.Flux(6, StyleJeuEvaluator.Forces(m).Select(x => (UIElement)U.Pastille(L.T(x), "Accent")).Concat(StyleJeuEvaluator.Faiblesses(m).Select(x => (UIElement)U.Pastille(L.T(x), "Attention"))).ToArray())));
        }
        else style = U.Carte(U.Pile(8, U.Section(L.T("Style de jeu")),
            U.Sous(L.T("Aucune session de jeu liée. Capturez l'écran de stats de fin de match dans « Mode jeu » et associez-la à ce joueur.")),
            U.Bouton(L.T("Ouvrir le mode jeu"), () => Shell.Aller(() => new PageJeu()), "", Ic.Manette).Gauche()));

        Contenu(U.Pile(18, entete.Repere("fichej.entete"),
            U.Grille("*,1.5*", 18, U.Pile(18, notes.Repere("fichej.notes"), style), U.Pile(18, evolution.Repere("fichej.evolution"), idMonde is long ih ? VuesHistorique.CarteHistorique(ih) : null, saisons)),
            CarteNoteJeu.Construire(this, j).Repere("fichej.notejeu"),
            commentaires));
        return Task.CompletedTask;
    }

    public static StyleJeu MoyenneStyle(IReadOnlyCollection<EvaluationSession> s) => new()
    {
        Construction = (int)Math.Round(s.Average(x => x.Indicateurs.Construction), MidpointRounding.AwayFromZero),
        Pression = (int)Math.Round(s.Average(x => x.Indicateurs.Pression), MidpointRounding.AwayFromZero),
        Possession = (int)Math.Round(s.Average(x => x.Indicateurs.Possession), MidpointRounding.AwayFromZero),
        Transition = (int)Math.Round(s.Average(x => x.Indicateurs.Transition), MidpointRounding.AwayFromZero),
        Finition = (int)Math.Round(s.Average(x => x.Indicateurs.Finition), MidpointRounding.AwayFromZero),
        Creativite = (int)Math.Round(s.Average(x => x.Indicateurs.Creativite), MidpointRounding.AwayFromZero),
        Discipline = (int)Math.Round(s.Average(x => x.Indicateurs.Discipline), MidpointRounding.AwayFromZero)
    };

    public static double[] ValeursStyle(StyleJeu m) =>
        new double[] { m.Construction, m.Pression, m.Possession, m.Transition, m.Finition, m.Creativite, m.Discipline };

    private async Task ImporterApi(Joueur joueur)
    {
        if (!Secrets.EstConfiguree)
        {
            Notif.Attention(L.T("Ajoutez d'abord votre clé API-Football (page Recherche en ligne ou Paramètres)."));
            return;
        }
        try
        {
            string idApi = joueur.IdApi;
            if (idApi == "")
            {
                var trouves = await ApiFootball.RechercherAsync(joueur.Nom);
                var exacts = trouves.Where(t => string.Equals(t.Nom, joueur.Nom, StringComparison.OrdinalIgnoreCase)).ToList();
                var choix = exacts.Count == 1 ? exacts[0] : trouves.Count == 1 ? trouves[0] : null;
                if (choix == null) { Notif.Attention(L.T("Plusieurs joueurs correspondent : renseignez l'ID API-Football de la fiche.")); return; }
                idApi = choix.IdApi;
            }
            var (saisons, avertissement) = await ApiFootball.SaisonsAsync(idApi);
            if (saisons.Count == 0) { Notif.Attention(avertissement ?? L.T("Aucune saison trouvée pour ce joueur.")); return; }
            Shell.Depot.ImporterSaisons(_id, saisons, idApi);
            Notif.Info(L.F("{0} saison(s) importée(s).", saisons.Count) + (avertissement != null ? " " + avertissement : ""));
            Shell.Recharger();
        }
        catch (ApiException ex) { Notif.Erreur(ex.Message); }
        catch (TaskCanceledException) { Notif.Erreur(L.T("L'import met trop de temps à répondre. Réessayez.")); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException) { Notif.Erreur(L.T("Import impossible : vérifiez votre connexion.")); }
    }
}

/// <summary>Comparaison de 2 ou 3 joueurs : radars superposés et tableau.</summary>
public sealed class PageComparer : PageBase
{
    public override string Titre => L.T("Comparer");
    public override string SousTitre => L.T("Jusqu'à 3 joueurs côte à côte");
    public override string Cle => "comparer";

    public static List<int> Selection { get; } = new();
    private static readonly string[] Couleurs = { "Serie1", "Serie2", "Serie3" };

    /// <summary>Ajoute ou retire un joueur ; false si la limite de 3 est atteinte.</summary>
    public static bool Basculer(int id)
    {
        if (Selection.Remove(id)) return true;
        if (Selection.Count >= 3) return false;
        Selection.Add(id);
        return true;
    }

    public override Task ChargerAsync()
    {
        var tous = Shell.Depot.Tous();
        Selection.RemoveAll(id => tous.All(j => j.Id != id));
        var choisis = Selection.Select(id => tous.First(j => j.Id == id)).ToList();

        var options = new List<U.Choix> { new("", L.T("Ajouter un joueur…")) };
        options.AddRange(tous.Where(j => !Selection.Contains(j.Id)).OrderBy(j => j.Nom, StringComparer.CurrentCultureIgnoreCase)
            .Select(j => new U.Choix(j.Id.ToString(CultureInfo.InvariantCulture), $"{j.Nom} ({j.Club})")));
        var ajout = U.Liste(options, "", v => { if (v.Length > 0 && Basculer(int.Parse(v, CultureInfo.InvariantCulture))) Shell.Recharger(); }, 320);
        ajout.IsEnabled = Selection.Count < 3 && options.Count > 1;

        var puces = U.Flux(8, choisis.Select((j, i) =>
        {
            var b = U.Bouton(j.Nom + "  ✕", () => { Selection.Remove(j.Id); Shell.Recharger(); }, "BoutonFantome").Bulle(L.T("Retirer de la comparaison"));
            b.SetResourceReference(Control.ForegroundProperty, Couleurs[i]);
            return (UIElement)b;
        }).ToArray());
        var barre = U.Flux(12, ajout, puces,
            choisis.Count >= 2 ? U.BoutonAsync(L.T("Exporter en PDF"), () => ExportPdfUi.ExporterJoueurs(choisis), "", Ic.Exporter).Bulle(L.T("Rapport PDF : comparaison puis fiche de chaque joueur")) : null);

        if (choisis.Count < 2)
        {
            Contenu(U.Pile(16, barre, U.Vide(Ic.Comparer, L.T("Choisissez au moins deux joueurs"),
                L.T("Ajoutez-les avec la liste ci-dessus, ou depuis « Mes joueurs » (icône de comparaison sur chaque ligne)."))));
            return Task.CompletedTask;
        }

        string[] axes = { L.T("Vitesse"), L.T("Technique"), L.T("Passes"), L.T("Placement") };
        var radar = new Radar(axes, choisis.Select((j, i) => (Couleurs[i], (IReadOnlyList<double>)new double[] { j.Vitesse, j.Technique, j.Passes, j.Placement })).ToList(), 320);
        var legende = U.Flux(14, choisis.Select((j, i) => (UIElement)U.Ligne(6, U.Icone("●", 12, Couleurs[i]), U.T(j.Nom, Theme.TailleSm))).ToArray());

        var cols = new List<Colonne> { new(L.T("Critère"), "1.3*") };
        cols.AddRange(choisis.Select(j => new Colonne(j.Nom, "*", true)));
        var t = new Tableau(cols);
        void Ligne(string critere, Func<Joueur, double> v, Func<Joueur, string> f, bool plusEstMieux = true)
        {
            var valeurs = choisis.Select(v).ToList();
            double best = plusEstMieux ? valeurs.Max() : valeurs.Min();
            var cellules = new List<UIElement> { Tableau.Txt(critere, "Texte2") };
            cellules.AddRange(choisis.Select((j, i) => (UIElement)Tableau.Txt(f(j), valeurs[i] == best && valeurs.Distinct().Count() > 1 ? "Accent" : "Texte", valeurs[i] == best)));
            t.Ajouter(null, cellules.ToArray());
        }
        var fr = L.Culture;
        Ligne(L.T("Score global"), j => j.Score, j => j.Score.ToString(fr));
        Ligne(L.T("Forme réelle"), j => j.Forme, j => j.Forme >= 0 ? j.Forme.ToString(fr) : "—");
        Ligne(L.T("Vitesse"), j => j.Vitesse, j => j.Vitesse.ToString(fr));
        Ligne(L.T("Technique"), j => j.Technique, j => j.Technique.ToString(fr));
        Ligne(L.T("Passes"), j => j.Passes, j => j.Passes.ToString(fr));
        Ligne(L.T("Placement"), j => j.Placement, j => j.Placement.ToString(fr));
        Ligne(L.T("Progression (pente)"), j => j.Delta, j => j.Carriere.Count >= 2 ? (j.Delta >= 0 ? "+" : "") + j.Delta : "—");
        Ligne(L.T("Âge"), j => j.Age, j => j.Age > 0 ? j.Age.ToString(fr) : "—", false);
        Ligne(L.T("Valeur marchande"), j => j.ValeurEur, j => U.Euros(j.ValeurEur));
        Ligne(L.T("Buts (total suivi)"), j => j.Carriere.Sum(s => s.Buts), j => j.Carriere.Sum(s => s.Buts).ToString(fr));
        Ligne(L.T("Passes décisives"), j => j.Carriere.Sum(s => s.PassesDecisives), j => j.Carriere.Sum(s => s.PassesDecisives).ToString(fr));
        Ligne(L.T("Saisons suivies"), j => j.Carriere.Count, j => j.Carriere.Count.ToString(fr));

        Contenu(U.Pile(16, barre,
            U.Grille("Auto,*", 18, U.Carte(U.Pile(10, U.Section(L.T("Profil d'observation")), radar, legende)), U.Carte(t, 8)).Repere("comparer.vue")));
        return Task.CompletedTask;
    }
}
