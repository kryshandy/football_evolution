using System.Drawing;
using System.Collections.Specialized;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using ScoutLink.Ui;

/// <summary>Routage des demandes de l'interface. Aucun serveur HTTP n'est nécessaire.</summary>
public static class Serveur
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static IDepot _donnees = new Depot();
    private const string TypeJson = "application/json; charset=utf-8";

    public static string ErreurChargement => _donnees.ErreurChargement;
    public static CommandeVocale? Voix { get; set; }

    /// <summary>Remplace le dépôt (utilisé par les tests d'intégration).</summary>
    public static void DefinirDepot(IDepot depot) => _donnees = depot;

    private static string Ser(object o) => JsonSerializer.Serialize(o, Json);
    private static (int, string, string) Ok(object o) => (200, Ser(o), TypeJson);
    private static (int, string, string) Erreur(int code, string message) => (code, Ser(new { erreur = message }), TypeJson);

    private static T? Lire<T>(string corps) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(corps, Json); }
        catch (JsonException) { return null; }
    }

    public static bool Valider<T>(T objet, out string message) where T : class
    {
        var resultats = new List<ValidationResult>();
        if (Validator.TryValidateObject(objet, new ValidationContext(objet), resultats, true))
        {
            message = "";
            return true;
        }
        message = string.Join(" ", resultats.Select(r => r.ErrorMessage).Where(m => m != null).Select(m => L.T(m!)));
        return false;
    }

    private static readonly HttpClient HttpMiseAJour = new() { Timeout = TimeSpan.FromSeconds(8) };

    /// <summary>Vérification optionnelle : renseigner UrlMiseAJour dans appsettings.json.</summary>
    private static async Task<(int, string, string)> VerifierMiseAJour()
    {
        if (string.IsNullOrWhiteSpace(Config.UrlMiseAJour))
            return Ok(new { disponible = false, version = "", url = "" });
        try
        {
            string json = await HttpMiseAJour.GetStringAsync(Config.UrlMiseAJour);
            using var doc = JsonDocument.Parse(json);
            string distante = doc.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? "" : "";
            string url = doc.RootElement.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String
                ? u.GetString() ?? "" : Config.UrlMiseAJour;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var lien) || lien.Scheme != Uri.UriSchemeHttps) url = "";
            bool plusRecent = Version.TryParse(distante, out var dist) && Version.TryParse(Config.Version, out var local) && dist > local;
            return Ok(new { disponible = plusRecent, version = distante, url });
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is JsonException)
        {
            return Ok(new { disponible = false, version = "", url = "" });
        }
    }

    public static async Task<(int code, string contenu, string type)> Router(string m, string chemin, NameValueCollection q, string corps)
    {
        try
        {
            return await RouterInterne(m, chemin, q, corps);
        }
        catch (Exception ex)
        {
            Journal.Erreur($"{m} {chemin}", ex);
            return Erreur(500, "Erreur interne. Le détail est dans le journal.");
        }
    }

    private static async Task<(int, string, string)> RouterInterne(string m, string chemin, NameValueCollection q, string corps)
    {
        var seg = chemin.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (seg.Length == 0 || seg[0] != "api") return Erreur(404, "Route inconnue.");

        if (seg.Length == 2 && seg[1] == "version" && m == "GET")
            return Ok(new { version = Config.Version, simulation = AnalyseurVideo.Simule });

        if (seg.Length == 2 && seg[1] == "apropos" && m == "GET")
            return Ok(new
            {
                version = Config.Version,
                simulation = AnalyseurVideo.Simule,
                donnees = Emplacements.Dossier,
                systeme = Environment.OSVersion.VersionString,
                runtime = Environment.Version.ToString()
            });

        if (seg.Length == 2 && seg[1] == "voix")
        {
            if (Voix == null) return Erreur(503, "Commande vocale indisponible.");
            if (m == "GET") return Ok(Voix.Etat());
            if (m == "POST")
            {
                var action = Lire<ConfigEntree>(corps)?.Cle?.Trim().ToLowerInvariant();
                if (action == "demarrer" || action == "start") { Voix.Demarrer(); return Ok(Voix.Etat()); }
                if (action == "arreter" || action == "stop") { Voix.Arreter(); return Ok(Voix.Etat()); }
                return Erreur(400, "Action vocale invalide.");
            }
        }

        if (seg.Length == 3 && seg[1] == "web" && seg[2] == "mettreajour" && m == "POST")
        {
            var source = Lire<IdApiEntree>(corps)?.IdApi?.Trim() ?? "tout";
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            var resultat = await SourcesWeb.MettreAJourAsync(_donnees, source, null, cts.Token);
            return Ok(resultat);
        }

        if (seg.Length == 3 && seg[1] == "web" && seg[2] == "sources" && m == "GET")
            return Ok(SourcesWeb.Sources.Select(s => new { s.Nom, s.Active, s.CleCache }));

        if (seg.Length == 3 && seg[1] == "web" && seg[2] == "statut" && m == "GET")
            return Ok(SourcesWeb.Statut());

        if (seg.Length == 2 && seg[1] == "miseajour" && m == "GET")
            return await VerifierMiseAJour();

        if (seg.Length == 2 && seg[1] == "quota" && m == "GET")
            return Ok(new { restantes = CacheApi.Restantes(), maximum = Config.QuotaJournalier });

        if (seg.Length == 2 && seg[1] == "alertes" && m == "GET")
            return Ok(_donnees.Alertes());

        if (seg.Length == 2 && seg[1] == "export" && m == "GET")
            return (200, _donnees.Exporter(), TypeJson);

        if (seg.Length == 2 && seg[1] == "import" && m == "POST")
        {
            var fichier = Lire<DepotFichier>(corps);
            var liste = fichier?.Joueurs ?? Lire<List<Joueur>>(corps);
            if (liste == null) return Erreur(400, "Fichier de sauvegarde invalide.");
            _donnees.Remplacer(liste);
            return Ok(new { joueurs = _donnees.Tous().Count });
        }

        if (seg.Length == 2 && seg[1] == "config")
        {
            if (m == "GET") return Ok(new { cleConfiguree = Secrets.EstConfiguree, parametres = Config.Exporter() });
            if (m == "POST")
            {
                var c = Lire<ConfigEntree>(corps);
                if (c == null) return Erreur(400, "Requête invalide.");
                if (!string.IsNullOrWhiteSpace(c.Cle)) Secrets.Definir(c.Cle);
                if (c.Parametres != null) Config.Enregistrer(c.Parametres);
                if (string.IsNullOrWhiteSpace(c.Cle) && c.Parametres == null)
                    return Erreur(400, "Aucun paramètre fourni.");
                return Ok(new { cleConfiguree = Secrets.EstConfiguree, parametres = Config.Exporter() });
            }
        }

        if (seg.Length == 2 && seg[1] == "recherche" && m == "GET")
        {
            string nom = (q["nom"] ?? "").Trim();
            if (nom == "") return Erreur(400, "Tapez le nom d'un joueur.");
            try
            {
                return Ok(Secrets.EstConfiguree
                    ? await ApiFootball.RechercherAsync(nom)
                    : await TheSportsDb.RechercherAsync(nom));
            }
            catch (ApiException ex)
            {
                return Erreur(502, ex.Message);
            }
            catch (TaskCanceledException)
            {
                return Erreur(504, "La recherche met trop de temps à répondre. Vérifiez votre connexion et réessayez.");
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is JsonException)
            {
                return Erreur(502, "Recherche impossible. Vérifiez votre connexion internet et réessayez.");
            }
        }

        if (seg.Length >= 2 && seg[1] == "monde") return await RouterMonde(m, seg, q, corps);
        if (seg.Length >= 2 && seg[1] == "jeu") return RouterJeu(m, seg, corps);

        if (seg.Length < 2) return Erreur(404, "Route inconnue.");
        if (seg[1] != "joueurs" && seg[1] != "style-jeu") return Erreur(404, "Route inconnue.");

        if (seg[1] == "joueurs")
        {

        if (seg.Length == 2)
        {
            if (m == "GET") return Ok(_donnees.Tous());
            if (m == "POST")
            {
                var n = Lire<NouveauJoueur>(corps);
                if (n == null) return Erreur(400, "Données invalides.");
                if (!Valider(n, out string message)) return Erreur(400, message);
                if (string.IsNullOrWhiteSpace(n.Nom) || string.IsNullOrWhiteSpace(n.Pays))
                    return Erreur(400, "Le nom et le pays sont obligatoires.");
                var (v, t, p, pl) = AnalyseurVideo.Analyser(n.Nom.Trim(), n.Pays.Trim(), n.Video ?? "", n.Taille);
                return Ok(_donnees.Ajouter(new Joueur
                {
                    Nom = n.Nom.Trim(), Pays = n.Pays.Trim(), Age = Math.Clamp(n.Age, 10, 40),
                    Poste = string.IsNullOrWhiteSpace(n.Poste) ? "Attaquant" : n.Poste,
                    Club = string.IsNullOrWhiteSpace(n.Club) ? "Sans club" : n.Club.Trim(),
                    Vitesse = v, Technique = t, Passes = p, Placement = pl
                }));
            }
        }

        if (seg.Length == 3 && seg[2] == "reel" && m == "POST")
        {
            var r = Lire<JoueurReel>(corps);
            if (r == null || !Valider(r, out _)) return Erreur(400, "Joueur invalide.");
            var existant = _donnees.TrouverReel(r.IdExterne, r.IdApi);
            if (existant != null) return Ok(existant);
            return Ok(_donnees.Ajouter(new Joueur
            {
                Nom = r.Nom!.Trim(), Pays = r.Pays ?? "", Age = r.Age, Poste = r.Poste ?? "Inconnu",
                Club = string.IsNullOrWhiteSpace(r.Club) ? "Sans club" : r.Club, Reel = true,
                IdExterne = r.IdExterne ?? "", IdApi = r.IdApi ?? "", Photo = r.Photo ?? "", Suivi = true
            }));
        }

        if (seg.Length == 3 && seg[2] == "restaurer" && m == "POST")
        {
            var j = Lire<Joueur>(corps);
            if (j == null) return Erreur(400, "Joueur invalide.");
            return Ok(_donnees.Restaurer(j)!);
        }

        if (seg.Length >= 3 && int.TryParse(seg[2], out int id))
        {
            if (seg.Length == 3 && m == "DELETE")
                return _donnees.Supprimer(id) ? Ok(new { ok = true }) : Erreur(404, "Joueur introuvable.");

            if (seg.Length == 4 && seg[3] == "suivre" && m == "POST")
            {
                var j = _donnees.Basculer(id);
                return j == null ? Erreur(404, "Joueur introuvable.") : Ok(j);
            }

            if (seg.Length == 4 && seg[3] == "notes" && m == "POST")
            {
                var notes = Lire<NotesEntree>(corps);
                if (notes == null || !Valider(notes, out _)) return Erreur(400, "Notes invalides (0 à 100).");
                var j = _donnees.MettreNotes(id, notes);
                return j == null ? Erreur(404, "Joueur introuvable.") : Ok(j);
            }

            if (seg.Length == 4 && seg[3] == "commentaires" && m == "POST")
            {
                var c = Lire<CommentaireEntree>(corps);
                if (c == null || !Valider(c, out _) || string.IsNullOrWhiteSpace(c.Texte)) return Erreur(400, "Commentaire vide.");
                var j = _donnees.AjouterCommentaire(id, c.Texte!.Trim());
                return j == null ? Erreur(404, "Joueur introuvable.") : Ok(j);
            }

            if (seg.Length == 4 && seg[3] == "idapi" && m == "POST")
            {
                var c = Lire<IdApiEntree>(corps);
                if (c == null || !Valider(c, out _) || string.IsNullOrWhiteSpace(c.IdApi)) return Erreur(400, "ID API invalide.");
                var j = _donnees.DefinirIdApi(id, c.IdApi);
                return j == null ? Erreur(404, "Joueur introuvable.") : Ok(j);
            }

            if (seg.Length == 4 && seg[3] == "importer" && m == "POST")
            {
                var joueur = _donnees.Trouver(id);
                if (joueur == null) return Erreur(404, "Joueur introuvable.");
                if (!Secrets.EstConfiguree)
                    return Erreur(400, "Clé API-Football manquante : ajoutez-la dans l'onglet Joueurs réels.");
                try
                {
                    string idApi = joueur.IdApi;
                    if (idApi == "")
                    {
                        var trouves = await ApiFootball.RechercherAsync(joueur.Nom);
                        var exacts = trouves.Where(t => string.Equals(t.Nom, joueur.Nom, StringComparison.OrdinalIgnoreCase)).ToList();
                        var choix = exacts.Count == 1 ? exacts[0] : trouves.Count == 1 ? trouves[0] : null;
                        if (choix == null)
                            return Erreur(409, "Joueur ambigu : saisissez son ID API-Football dans la fiche.");
                        idApi = choix.IdApi;
                    }
                    var (saisons, avertissement) = await ApiFootball.SaisonsAsync(idApi);
                    if (saisons.Count == 0)
                        return Erreur(404, avertissement ?? "Aucune saison trouvée pour ce joueur.");
                    var maj = _donnees.ImporterSaisons(id, saisons, idApi)!;
                    return Ok(new { joueur = maj, importees = saisons.Count, avertissement });
                }
                catch (ApiException ex)
                {
                    return Erreur(502, ex.Message);
                }
                catch (TaskCanceledException)
                {
                    return Erreur(504, "L'import met trop de temps à répondre. Vérifiez votre connexion et réessayez.");
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is JsonException)
                {
                    return Erreur(502, "Import impossible. Vérifiez votre connexion internet et réessayez.");
                }
            }

            if (seg.Length == 4 && seg[3] == "saisons" && m == "POST")
            {
                var s = Lire<NouvelleSaison>(corps);
                if (s == null) return Erreur(400, "Données invalides.");
                if (!Valider(s, out string messageSaison)) return Erreur(400, messageSaison);
                if (string.IsNullOrWhiteSpace(s.Periode))
                    return Erreur(400, "Indiquez la saison, par exemple 2026-27.");
                var j = _donnees.AjouterSaison(id, s);
                return j == null ? Erreur(404, "Joueur introuvable.") : Ok(j);
            }

            if (seg.Length == 5 && seg[3] == "saisons" && m == "DELETE" && int.TryParse(seg[4], out int index))
            {
                var j = _donnees.SupprimerSaison(id, index);
                return j == null ? Erreur(404, "Saison introuvable.") : Ok(j);
            }
        }
        }

        // ---------- Style de jeu : capture d'écran + OCR local ----------
        if (seg.Length == 3 && seg[1] == "style-jeu" && seg[2] == "ocr")
        {
            if (m == "GET")
                return Ok(new
                {
                    disponible = OcrEcran.Disponible,
                    langues = OcrEcran.Langues,
                    langue = Config.OcrLangue,
                    delaiSecondes = Config.OcrDelaiSecondes,
                    cote = "droite",
                    zone = new { x = Config.OcrZoneX, y = Config.OcrZoneY, largeur = Config.OcrZoneLargeur, hauteur = Config.OcrZoneHauteur }
                });

            if (m == "POST")
            {
                if (!OcrEcran.Disponible)
                    return Erreur(503, "Aucun moteur OCR Windows n'est installé. Ajoutez une langue d'OCR dans les paramètres Windows (Langue et région), puis relancez ScoutLink.");

                var entree = Lire<OcrEntree>(corps) ?? new OcrEntree(null, null, null, null, null, null, null);
                int delai = Math.Clamp(entree.DelaiSecondes ?? Config.OcrDelaiSecondes, 0, 15);
                Rectangle? zone = ZoneDepuisEntree(entree) ?? OcrEcran.ZoneConfiguree();

                if (delai > 0) await Task.Delay(TimeSpan.FromSeconds(delai));

                AnalyseStyleJeuOcr analyse;
                string? imageBase64 = null;
                try
                {
                    var res = await Task.Run(async () =>
                    {
                        using var image = OcrEcran.Capturer(zone);
                        string b64 = "";
                        if (entree.Apercu == true)
                        {
                            using var ms = new MemoryStream();
                            image.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                            b64 = Convert.ToBase64String(ms.ToArray());
                        }
                        return (Analyse: await LectureStatsRobuste.LireAsync(image, entree.Cote).ConfigureAwait(false), B64: b64);
                    });
                    analyse = res.Analyse;
                    imageBase64 = string.IsNullOrEmpty(res.B64) ? null : res.B64;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Journal.Erreur("OCR style de jeu", ex);
                    return Erreur(500, "Lecture OCR impossible : " + ex.Message);
                }

                return Ok(ProjeterAnalyse(analyse, delai, imageBase64));
            }
        }

        // ---------- OCR d'une image importée (photo de TV, capture console, mobile) ----------
        if (seg.Length == 3 && seg[1] == "style-jeu" && seg[2] == "ocr-image" && m == "POST")
        {
            if (!OcrEcran.Disponible)
                return Erreur(503, "Aucun moteur OCR Windows n'est installé. Ajoutez une langue d'OCR dans les paramètres Windows.");
            var e = Lire<OcrImageEntree>(corps);
            if (e == null || string.IsNullOrWhiteSpace(e.ImageBase64)) return Erreur(400, "Image manquante.");
            Bitmap image;
            try { image = CaptureFenetre.DepuisBase64(e.ImageBase64); }
            catch (Exception ex) when (ex is FormatException or InvalidDataException or ArgumentException)
            { return Erreur(400, ex is FormatException ? "Image illisible." : ex.Message); }
            using (image)
            {
                var c = await Task.Run(() => ServiceJeu.TraiterAsync(image, string.IsNullOrWhiteSpace(e.Jeu) ? "Import d'image" : e.Jeu!.Trim(), "image", e.Cote));
                return c.Erreur != null ? Erreur(500, c.Erreur) : Ok(c);
            }
        }

        // ---------- Style de jeu ----------
        if (seg.Length == 2 && seg[1] == "style-jeu" && m == "GET")
        {
            _ = int.TryParse(q["joueurId"], out int joueurIdFiltre);
            var sessions = joueurIdFiltre > 0 ? StyleJeuService.PourJoueur(joueurIdFiltre) : StyleJeuService.Toutes();
            return Ok(sessions.Select(ProjeterSession).ToList());
        }

        if (seg.Length == 2 && seg[1] == "style-jeu" && m == "POST")
        {
            var entree = Lire<NouvelleEvaluation>(corps);
            string msg = "";
            if (entree == null || !Valider(entree, out msg))
                return Erreur(400, string.IsNullOrEmpty(msg) ? "Données d'évaluation invalides." : msg);

            Joueur? joueur = null;
            if (entree.JoueurId is int jid && jid > 0)
                joueur = _donnees.Trouver(jid);
            joueur ??= _donnees.Tous().FirstOrDefault(j => string.Equals(j.Nom, entree.NomJoueur, StringComparison.OrdinalIgnoreCase));
            string nom = joueur?.Nom ?? entree.NomJoueur!.Trim();
            var session = StyleJeuService.Ajouter(entree, joueur?.Id ?? 0, nom);
            return Ok(new
            {
                session.Id,
                joueurId = session.JoueurId,
                score = StyleJeuEvaluator.CalculerScoreGlobal(session.Indicateurs),
                resume = StyleJeuEvaluator.Resume(session.Indicateurs),
                profil = StyleJeuEvaluator.ComparerProfils(session.Indicateurs)
            });
        }

        if (seg.Length == 3 && seg[1] == "style-jeu" && seg[2] == "synthese" && m == "GET")
        {
            if (!int.TryParse(q["joueurId"], out int jid) || jid <= 0)
                return Erreur(400, "joueurId requis.");
            var sessions = StyleJeuService.PourJoueur(jid);
            return Ok(StyleJeuEvaluator.Agreger(sessions));
        }

        if (seg.Length == 3 && seg[1] == "style-jeu" && int.TryParse(seg[2], out int evalId))
        {
            if (m == "DELETE")
                return StyleJeuService.Supprimer(evalId) ? Ok(new { ok = true }) : Erreur(404, "Évaluation introuvable.");
        }

        if (seg.Length == 3 && seg[1] == "style-jeu" && seg[2] == "exporter" && m == "GET")
            return Ok(new { json = StyleJeuService.ExporterJson() });

        if (seg.Length == 3 && seg[1] == "style-jeu" && seg[2] == "importer" && m == "POST")
        {
            var entree = Lire<StyleJeuImportEntree>(corps);
            if (entree == null || string.IsNullOrWhiteSpace(entree.Json))
                return Erreur(400, "JSON d'import invalide.");
            if (!StyleJeuService.ImporterJson(entree.Json))
                return Erreur(400, "Échec de l'import du JSON.");
            return Ok(new { importe = true });
        }

        if (seg.Length == 3 && seg[1] == "style-jeu" && seg[2] == "profils" && m == "GET")
            return Ok(StyleJeuEvaluator.NomsProfils.Select(p => new { profil = p, indicateurs = StyleJeuEvaluator.Profil(p) }));

        return Erreur(404, "Route inconnue.");
    }

    /// <summary>Sélecteur de dossier (posé par la fenêtre, null en tests).</summary>
    public static Func<string?>? ChoisirDossier { get; set; }

    private static async Task<(int, string, string)> RouterMonde(string m, string[] seg, NameValueCollection q, string corps)
    {
        if (seg.Length == 3 && seg[2] == "etat" && m == "GET") return Ok(ServiceMonde.Etat());

        if (seg.Length == 3 && seg[2] == "actualiser" && m == "POST")
        {
            var e = Lire<MondeActualiserEntree>(corps) ?? new MondeActualiserEntree();
            string? dossier = null;
            if (e.DossierLocal)
            {
                dossier = ChoisirDossier?.Invoke();
                if (string.IsNullOrWhiteSpace(dossier)) return Erreur(400, "Aucun dossier choisi.");
            }
            if (!ServiceMonde.Demarrer(dossier, _donnees)) return Erreur(409, "Une actualisation est déjà en cours.");
            return Ok(ServiceMonde.Etat());
        }

        if (!ServiceMonde.Base.Existe && !(seg.Length == 3 && seg[2] == "filtres"))
            return Erreur(404, "Observatoire vide : lancez « Télécharger les données réelles ».");

        if (seg.Length == 3 && seg[2] == "filtres" && m == "GET") return Ok(await Task.Run(ServiceMonde.Base.Filtres));
        if (seg.Length == 3 && seg[2] == "tableau" && m == "GET") return Ok(await Task.Run(ServiceMonde.Base.Tableau));

        if (seg.Length == 3 && seg[2] == "classement" && m == "GET")
        {
            static int N(string? v, int d) => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : d;
            var f = new FiltreMonde(
                Q: (q["q"] ?? "").Trim() is { Length: > 0 and <= 80 } t ? t : null,
                Pays: q["pays"], Poste: q["poste"], Competition: q["competition"],
                AgeMin: Math.Clamp(N(q["ageMin"], 0), 0, 60), AgeMax: Math.Clamp(N(q["ageMax"], 99), 0, 99),
                Tri: q["tri"] ?? "forme", Page: Math.Max(1, N(q["page"], 1)), Taille: Math.Clamp(N(q["taille"], 50), 1, 200),
                MinutesMin: Math.Clamp(N(q["minutesMin"], 0), 0, 5000));
            var (lignes, total) = await Task.Run(() => ServiceMonde.Base.Classement(f));
            return Ok(new { total, page = f.Page, taille = f.Taille, lignes });
        }

        if (seg.Length >= 4 && seg[2] == "joueurs" && long.TryParse(seg[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out long idMonde))
        {
            if (seg.Length == 4 && m == "GET")
            {
                var fiche = await Task.Run(() => ServiceMonde.Base.Fiche(idMonde));
                if (fiche == null) return Erreur(404, "Joueur introuvable dans l'Observatoire.");
                var local = _donnees.TrouverReel(ServiceMonde.PrefixeId + idMonde.ToString(CultureInfo.InvariantCulture), null);
                return Ok(new { fiche, suiviLocalId = local?.Suivi == true ? local.Id : (int?)null });
            }
            if (seg.Length == 5 && seg[4] == "suivre" && m == "POST")
            {
                var j = await Task.Run(() => ServiceMonde.Suivre(idMonde, _donnees));
                return j == null ? Erreur(404, "Joueur introuvable dans l'Observatoire.") : Ok(j);
            }
        }
        return Erreur(404, "Route inconnue.");
    }

    private static (int, string, string) RouterJeu(string m, string[] seg, string corps)
    {
        if (seg.Length == 3 && seg[2] == "etat" && m == "GET") return Ok(ServiceJeu.Etat());
        if (seg.Length == 3 && seg[2] == "capturer" && m == "POST") { ServiceJeu.CaptureRaccourci(); return Ok(ServiceJeu.Etat()); }
        if (seg.Length == 4 && seg[2] == "captures" && m == "DELETE" && int.TryParse(seg[3], out int id))
            return ServiceJeu.Supprimer(id) ? Ok(new { ok = true }) : Erreur(404, "Capture introuvable.");
        return Erreur(404, "Route inconnue.");
    }

    /// <summary>Vue d'une analyse OCR pour l'interface (partagée par capture d'écran, raccourci jeu et import d'image).</summary>
    public static object ProjeterAnalyse(AnalyseStyleJeuOcr analyse, int delai, string? imageBase64) => new
    {
        analyse.Ok,
        analyse.Cote,
        analyse.Confiance,
        indicateurs = new
        {
            analyse.Indicateurs.Construction,
            analyse.Indicateurs.Pression,
            analyse.Indicateurs.Possession,
            analyse.Indicateurs.Transition,
            analyse.Indicateurs.Finition,
            analyse.Indicateurs.Creativite,
            analyse.Indicateurs.Discipline,
            score = StyleJeuEvaluator.CalculerScoreGlobal(analyse.Indicateurs),
            resume = StyleJeuEvaluator.Resume(analyse.Indicateurs)
        },
        analyse.Stats,
        analyse.Avertissements,
        analyse.Incoherences,
        analyse.Corrections,
        texte = analyse.TexteBrut,
        delai,
        imageBase64
    };

    private static object ProjeterSession(EvaluationSession s) => new
    {
        s.Id, s.JoueurId, s.NomJoueur, s.Jeu, s.Plateforme,
        date = s.Date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        s.Matchs, s.Commentaire, s.Tags,
        indicateurs = new
        {
            s.Indicateurs.Construction, s.Indicateurs.Pression, s.Indicateurs.Possession,
            s.Indicateurs.Transition, s.Indicateurs.Finition, s.Indicateurs.Creativite,
            s.Indicateurs.Discipline,
            score = StyleJeuEvaluator.CalculerScoreGlobal(s.Indicateurs),
            resume = StyleJeuEvaluator.Resume(s.Indicateurs)
        },
        profil = StyleJeuEvaluator.ComparerProfils(s.Indicateurs)
    };

    private static Rectangle? ZoneDepuisEntree(OcrEntree e)
    {
        if (e.ZoneLargeur is not int l || e.ZoneHauteur is not int h || l < 40 || h < 40) return null;
        return new Rectangle(e.ZoneX ?? 0, e.ZoneY ?? 0, l, h);
    }
}

/// <summary>Image à lire par OCR (base64, éventuellement préfixée data:image/...).</summary>
public record OcrImageEntree(string? ImageBase64, string? Cote, string? Jeu);

/// <summary>Demande d'actualisation de l'Observatoire mondial.</summary>
public record MondeActualiserEntree(bool DossierLocal = false);

/// <summary>Entrée pour l'import JSON de sessions d'évaluation.</summary>
public record StyleJeuImportEntree([property: Required] string? Json);

/// <summary>Paramètres de la capture OCR : côté, délai, zone optionnelle et aperçu.</summary>
public record OcrEntree(string? Cote, int? DelaiSecondes, int? ZoneX = null, int? ZoneY = null, int? ZoneLargeur = null, int? ZoneHauteur = null, bool? Apercu = null);
