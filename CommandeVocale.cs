using System.Globalization;
using System.Speech.Recognition;
using ScoutLink.Ui;

/// <summary>
/// Commande vocale 100 % locale (moteur Windows System.Speech).
/// Le matching des phrases est délégué à <see cref="MoteurCommandesVocales"/> et ne repose
/// sur aucun modèle entraîné sur des données inventées.
/// </summary>
public sealed class CommandeVocale : IVoiceCommandEngine
{
    private readonly Action<string, object?> _emettre;
    private readonly object _verrou = new();
    private SpeechRecognitionEngine? _moteur;
    private string _dernierTexte = "";
    private string _derniereCommande = "";
    private string _derniereSuggestion = "";
    private string _erreur = "";
    private string _cultureName = "";
    private string _texteIgnore = "";
    private DateTime _instantIgnore = DateTime.MinValue;

    public bool Disponible { get; private set; }
    public bool Ecoute { get; private set; }
    public string Culture => _cultureName;
    public string DernierTexte => _dernierTexte;
    public string DerniereCommande => _derniereCommande;
    public string Erreur => _erreur;

    public CommandeVocale(Action<string, object?> emettre)
    {
        _emettre = emettre;
        Initialiser();
    }

    private void Initialiser()
    {
        try
        {
            var recognizers = SpeechRecognitionEngine.InstalledRecognizers();
            var culture = recognizers
                .FirstOrDefault(r => r.Culture.Name.StartsWith("fr", StringComparison.OrdinalIgnoreCase))
                ?? recognizers.FirstOrDefault();
            if (culture == null)
            {
                _erreur = L.T("Aucun moteur de reconnaissance vocale Windows n'est installé. Installez une langue de reconnaissance dans les paramètres Windows.");
                Disponible = false;
                return;
            }

            _cultureName = culture.Culture.Name;
            _moteur = new SpeechRecognitionEngine(culture.Culture);
            _moteur.SetInputToDefaultAudioDevice();
            ConstruireGrammaire(culture.Culture);
            _moteur.SpeechRecognized += (_, e) => Traiter(e.Result.Text, e.Result.Confidence);
            _moteur.SpeechRecognitionRejected += (_, e) =>
            {
                string texte = e.Result?.Text ?? "";
                if (string.IsNullOrWhiteSpace(texte)) return;
                string? suggestion = MoteurCommandesVocales.SuggestionProche(texte)?.Phrase;
                _derniereSuggestion = suggestion ?? "";
                EmettreEtat("rejet", texte,
                    string.IsNullOrEmpty(suggestion)
                        ? L.T("Je n'ai pas reconnu une commande claire. Dites par exemple : ouvrir talents, rechercher joueur Messi, comparer Mbappé et Haaland.")
                        : L.F("Je n'ai pas reconnu la commande. Vouliez-vous dire : {0} ?", suggestion));
            };
            Disponible = true;
            _erreur = "";
            Journal.Info("Commande vocale initialisée: " + _cultureName);
        }
        catch (Exception ex)
        {
            Disponible = false;
            _erreur = L.F("Commande vocale indisponible: {0}", ex.Message);
            Journal.Erreur("Initialisation commande vocale", ex);
        }
    }

    private void ConstruireGrammaire(CultureInfo culture)
    {
        if (_moteur == null) return;
        var racine = new Choices();

        void Ajouter(params string[] phrases)
        {
            foreach (string p in phrases)
            {
                var gb = new GrammarBuilder(p);
                gb.Culture = culture;
                racine.Add(gb);
            }
        }

        Ajouter(
            "ouvrir talents", "afficher les talents", "montrer les talents", "aller aux talents", "talents",
            "ouvrir carriere", "afficher la carriere", "montrer la carriere", "carriere", "carrière",
            "ajouter un joueur", "ouvrir ajout", "nouveau joueur", "ajout",
            "ouvrir joueurs reels", "afficher les joueurs reels", "joueurs reels", "joueurs réels",
            "ouvrir comparer", "comparateur", "compare",
            "ouvrir style de jeu", "afficher le style de jeu", "style de jeu", "analyser le style de jeu", "capturer l'écran",
            "ouvrir aide", "afficher aide", "aide",
            "a propos", "à propos",
            "exporter json", "exporter csv", "importer sauvegarde", "importer",
            "actualiser", "rafraichir", "rafraîchir",
            "mettre a jour les donnees web", "mise a jour web", "maj web", "synchroniser les donnees"
        );

        // Commandes avec nom libre : « rechercher joueur <dictée> ».
        var rechercher = new GrammarBuilder("rechercher joueur");
        rechercher.Culture = culture;
        rechercher.AppendDictation();
        racine.Add(rechercher);

        var ouvrirJoueur = new GrammarBuilder("ouvrir joueur");
        ouvrirJoueur.Culture = culture;
        ouvrirJoueur.AppendDictation();
        racine.Add(ouvrirJoueur);

        var comparerAvec = new GrammarBuilder("comparer");
        comparerAvec.Culture = culture;
        comparerAvec.AppendDictation();
        racine.Add(comparerAvec);

        var grammaire = new Grammar(new GrammarBuilder(racine) { Culture = culture })
        {
            Name = "ScoutLinkCommandes"
        };
        _moteur.UnloadAllGrammars();
        _moteur.LoadGrammar(grammaire);

        // Dictée de secours : faible confiance, utile pour les noms propres.
        try
        {
            var dictee = new DictationGrammar { Name = "ScoutLinkDictation" };
            _moteur.LoadGrammar(dictee);
        }
        catch { /* pas toujours disponible */ }
    }

    public object Etat() => new
    {
        disponible = Disponible,
        ecoute = Ecoute,
        culture = _cultureName,
        dernierTexte = _dernierTexte,
        derniereCommande = _derniereCommande,
        derniereSuggestion = _derniereSuggestion,
        erreur = _erreur
    };

    public void Demarrer()
    {
        lock (_verrou)
        {
            if (!Disponible || _moteur == null || Ecoute) return;
            _moteur.RecognizeAsync(RecognizeMode.Multiple);
            Ecoute = true;
            _erreur = "";
            EmettreEtat("ecoute", "", L.T("Écoute vocale activée."));
        }
    }

    public void Arreter()
    {
        lock (_verrou)
        {
            if (_moteur == null || !Ecoute) return;
            try { _moteur.RecognizeAsyncStop(); } catch { }
            Ecoute = false;
            EmettreEtat("stop", "", L.T("Écoute vocale arrêtée."));
        }
    }

    private void Traiter(string texte, float confiance)
    {
        _dernierTexte = texte?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(_dernierTexte)) return;

        // Évite de rejouer deux fois la même commande en moins de 1,5 s (doublons du moteur).
        if (_dernierTexte == _texteIgnore && (DateTime.UtcNow - _instantIgnore).TotalSeconds < 1.5) return;
        _texteIgnore = _dernierTexte;
        _instantIgnore = DateTime.UtcNow;

        var commande = MoteurCommandesVocales.Interpreter(_dernierTexte);
        if (commande == null)
        {
            var suggestion = MoteurCommandesVocales.SuggestionProche(_dernierTexte);
            _derniereSuggestion = suggestion?.Phrase ?? "";
            if (confiance < 0.40f && suggestion == null) return;
            EmettreEtat("inconnu", _dernierTexte,
                suggestion == null
                    ? L.T("Commande non reconnue. Dites par exemple : ouvrir talents, rechercher joueur Messi, comparer Mbappé et Haaland.")
                    : L.F("Commande non reconnue. Vouliez-vous dire : {0} ?", suggestion.Phrase));
            return;
        }

        if (commande.Dictee && confiance < 0.30f) return;

        _derniereCommande = commande.Action;
        _derniereSuggestion = "";
        _emettre("voix", new
        {
            type = "commande",
            texte = _dernierTexte,
            confiance,
            action = commande.Action,
            parametre = commande.Parametre,
            score = Math.Round(commande.Score, 3),
            dictee = commande.Dictee
        });
    }

    private void EmettreEtat(string type, string texte, string message)
    {
        _emettre("voix", new { type, texte, message, etat = Etat() });
    }

    public void Dispose()
    {
        lock (_verrou)
        {
            try { _moteur?.RecognizeAsyncCancel(); } catch { }
            try { _moteur?.Dispose(); } catch { }
            _moteur = null;
            Ecoute = false;
        }
    }
}
