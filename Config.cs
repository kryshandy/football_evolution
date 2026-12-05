using System.Text.Json;

/// <summary>Paramètres généraux, modifiables sans recompiler.</summary>
public static class Config
{
    private static readonly object _verrou = new();
    private static readonly JsonSerializerOptions _json = new() { WriteIndented = true };
    private static string _cheminUtilisateur = Emplacements.Chemin("config.json");

    public static string Version { get; private set; } = "2.1.0";
    public static int SeuilBonneProgression { get; private set; } = 3;
    public static int SeuilElite { get; private set; } = 90;
    public static int DureeCacheHeures { get; private set; } = 24;
    public static int QuotaJournalier { get; private set; } = 100;
    public static string CleTheSportsDb { get; private set; } = "123";
    public static string UrlMiseAJour { get; private set; } = "";
    public static int TimeoutWebSecondes { get; private set; } = 15;
    public static int NbTentativesWeb { get; private set; } = 3;
    public static int DelaiRetryMillises { get; private set; } = 500;
    public static string UserAgent { get; private set; } = "ScoutLink/2.1 (+local desktop app)";
    public static bool SourceWikipediaActive { get; private set; } = true;
    public static bool SourceTheSportsDbActive { get; private set; } = true;
    public static bool SourceWikidataActive { get; private set; } = true;
    public static bool SourceFootballDataActive { get; private set; }
    public static string CleFootballData { get; private set; } = "";
    public static string FootballDataCompetition { get; private set; } = "PL";
    public static int FootballDataSaison { get; private set; } = DateTime.Today.Year;
    public static int OcrDelaiSecondes { get; private set; } = 5;
    public static string OcrLangue { get; private set; } = "fr-FR";
    public static string MondeUrlBase { get; private set; } = "https://pub-e682421888d945d684bcae8890b0ec20.r2.dev/data/";
    public static int MondeActualisationAutoJours { get; private set; } = 7;
    /// <summary>Vérifie aussi les nouvelles données toutes les 6 h pendant que l'application tourne.</summary>
    public static bool MondeVerificationPeriodique { get; private set; } = true;
    /// <summary>Force des clubs (ClubElo) dans l'indice de forme et les pages clubs.</summary>
    public static bool MondeClubElo { get; private set; } = true;
    public static bool JeuSurveillanceActive { get; private set; } // désactivée par défaut : activée par l'utilisateur
    public static bool JeuEnregistrementAuto { get; private set; }
    public static int JeuConfianceMin { get; private set; } = 60;
    /// <summary>Méthode de capture des fenêtres de jeu : auto, wgc, printwindow ou ecran (voir CaptureFenetre).</summary>
    public static string JeuMethodeCapture { get; private set; } = "auto";
    public static string[] JeuxConnus { get; private set; } = { "FC26", "FC25", "FC24", "FIFA23", "eFootball", "fm", "UFL" };
    public static int OcrZoneX { get; private set; }
    public static int OcrZoneY { get; private set; }
    public static int OcrZoneLargeur { get; private set; }
    public static int OcrZoneHauteur { get; private set; }

    static Config() => Charger();

    /// <summary>Recharge la config depuis appsettings.json puis la surcharge utilisateur locale.</summary>
    public static void Charger()
    {
        lock (_verrou)
        {
            string chemin = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            if (!File.Exists(chemin)) chemin = Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json");
            AppliquerFichier(chemin, true);
            AppliquerFichier(_cheminUtilisateur, false);
        }
    }

    /// <summary>Enregistre les paramètres modifiables dans %LOCALAPPDATA%\ScoutLink\config.json.</summary>
    public static void Enregistrer(ParametresEntree p)
    {
        lock (_verrou)
        {
            if (p.TimeoutWebSecondes is int t) TimeoutWebSecondes = Math.Clamp(t, 5, 120);
            if (p.OcrDelaiSecondes is int d) OcrDelaiSecondes = Math.Clamp(d, 0, 15);
            if (!string.IsNullOrWhiteSpace(p.OcrLangue)) OcrLangue = p.OcrLangue.Trim();
            if (p.SourceTheSportsDbActive is bool a1) SourceTheSportsDbActive = a1;
            if (p.SourceWikipediaActive is bool a2) SourceWikipediaActive = a2;
            if (p.SourceWikidataActive is bool a3) SourceWikidataActive = a3;
            if (p.SourceFootballDataActive is bool a4) SourceFootballDataActive = a4;
            if (p.CleFootballData != null) CleFootballData = p.CleFootballData.Trim();
            if (!string.IsNullOrWhiteSpace(p.FootballDataCompetition)) FootballDataCompetition = p.FootballDataCompetition.Trim().ToUpperInvariant();
            if (p.FootballDataSaison is int s) FootballDataSaison = Math.Clamp(s, 2000, 2100);
            if (p.MondeActualisationAutoJours is int mj) MondeActualisationAutoJours = Math.Clamp(mj, 0, 90);
            if (p.MondeVerificationPeriodique is bool mv) MondeVerificationPeriodique = mv;
            if (p.MondeClubElo is bool ce) MondeClubElo = ce;
            if (p.JeuSurveillanceActive is bool js) JeuSurveillanceActive = js;
            if (p.JeuEnregistrementAuto is bool ja) JeuEnregistrementAuto = ja;
            if (p.JeuConfianceMin is int jc) JeuConfianceMin = Math.Clamp(jc, 0, 100);
            if (p.JeuMethodeCapture != null) JeuMethodeCapture = CaptureFenetre.Code(CaptureFenetre.DepuisCode(p.JeuMethodeCapture));
            if (p.JeuxConnus != null)
                JeuxConnus = p.JeuxConnus.Select(x => (x ?? "").Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase))
                    .Where(x => x.Length is > 0 and <= 60).Distinct(StringComparer.OrdinalIgnoreCase).Take(30).ToArray();
            if (p.OcrZoneX is int zx) OcrZoneX = Math.Max(0, zx);
            if (p.OcrZoneY is int zy) OcrZoneY = Math.Max(0, zy);
            if (p.OcrZoneLargeur is int zw) OcrZoneLargeur = Math.Max(0, zw);
            if (p.OcrZoneHauteur is int zh) OcrZoneHauteur = Math.Max(0, zh);

            var obj = new Dictionary<string, object>
            {
                ["TimeoutWebSecondes"] = TimeoutWebSecondes,
                ["OcrDelaiSecondes"] = OcrDelaiSecondes,
                ["OcrLangue"] = OcrLangue,
                ["SourceTheSportsDbActive"] = SourceTheSportsDbActive,
                ["SourceWikipediaActive"] = SourceWikipediaActive,
                ["SourceWikidataActive"] = SourceWikidataActive,
                ["SourceFootballDataActive"] = SourceFootballDataActive,
                ["CleFootballData"] = Secrets.Proteger(CleFootballData),
                ["FootballDataCompetition"] = FootballDataCompetition,
                ["FootballDataSaison"] = FootballDataSaison,
                ["MondeActualisationAutoJours"] = MondeActualisationAutoJours,
                ["MondeVerificationPeriodique"] = MondeVerificationPeriodique,
                ["MondeClubElo"] = MondeClubElo,
                ["JeuSurveillanceActive"] = JeuSurveillanceActive,
                ["JeuEnregistrementAuto"] = JeuEnregistrementAuto,
                ["JeuConfianceMin"] = JeuConfianceMin,
                ["JeuMethodeCapture"] = JeuMethodeCapture,
                ["JeuxConnus"] = JeuxConnus,
                ["OcrZoneX"] = OcrZoneX,
                ["OcrZoneY"] = OcrZoneY,
                ["OcrZoneLargeur"] = OcrZoneLargeur,
                ["OcrZoneHauteur"] = OcrZoneHauteur
            };
            Emplacements.EcrireAtomique(_cheminUtilisateur,
                JsonSerializer.Serialize(obj, _json), sauvegarde: false); // peut avoir contenu une clé en clair (ancien format)
        }
    }

    public static object Exporter()
    {
        lock (_verrou)
        {
            return new
            {
                Version, SeuilBonneProgression, SeuilElite, DureeCacheHeures, QuotaJournalier,
                TimeoutWebSecondes, OcrDelaiSecondes, OcrLangue,
                SourceTheSportsDbActive, SourceWikipediaActive, SourceWikidataActive, SourceFootballDataActive,
                FootballDataCompetition, FootballDataSaison,
                cleFootballDataConfiguree = !string.IsNullOrWhiteSpace(CleFootballData),
                OcrZoneX, OcrZoneY, OcrZoneLargeur, OcrZoneHauteur,
                MondeUrlBase, MondeActualisationAutoJours, MondeVerificationPeriodique, MondeClubElo,
                JeuSurveillanceActive, JeuEnregistrementAuto, JeuConfianceMin, JeuxConnus
            };
        }
    }

    private static void AppliquerFichier(string chemin, bool appsettings)
    {
        if (!File.Exists(chemin)) return;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(chemin));
            var r = document.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return;
            if (appsettings)
            {
                Version = Texte(r, "Version", Version);
                SeuilBonneProgression = Nombre(r, "SeuilBonneProgression", SeuilBonneProgression);
                SeuilElite = Nombre(r, "SeuilElite", SeuilElite);
                DureeCacheHeures = Nombre(r, "DureeCacheHeures", DureeCacheHeures);
                QuotaJournalier = Nombre(r, "QuotaJournalier", QuotaJournalier);
                CleTheSportsDb = Texte(r, "CleTheSportsDb", CleTheSportsDb);
                string maj = Texte(r, "UrlMiseAJour", UrlMiseAJour);
                // Mise à jour : HTTPS uniquement (une URL http permettrait de détourner le lien proposé).
                UrlMiseAJour = maj.Length == 0 || (Uri.TryCreate(maj, UriKind.Absolute, out var um) && um.Scheme == Uri.UriSchemeHttps) ? maj : "";
                NbTentativesWeb = Nombre(r, "NbTentativesWeb", NbTentativesWeb);
                DelaiRetryMillises = Nombre(r, "DelaiRetryMillises", DelaiRetryMillises);
                UserAgent = Texte(r, "UserAgent", UserAgent);
                string url = Texte(r, "MondeUrlBase", MondeUrlBase);
                if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps) MondeUrlBase = url;
            }
            TimeoutWebSecondes = Math.Clamp(Nombre(r, "TimeoutWebSecondes", TimeoutWebSecondes), 5, 120);
            OcrDelaiSecondes = Math.Clamp(Nombre(r, "OcrDelaiSecondes", OcrDelaiSecondes), 0, 15);
            OcrLangue = Texte(r, "OcrLangue", OcrLangue);
            SourceWikipediaActive = Bool(r, "SourceWikipediaActive", SourceWikipediaActive);
            SourceTheSportsDbActive = Bool(r, "SourceTheSportsDbActive", SourceTheSportsDbActive);
            SourceWikidataActive = Bool(r, "SourceWikidataActive", SourceWikidataActive);
            SourceFootballDataActive = Bool(r, "SourceFootballDataActive", SourceFootballDataActive);
            CleFootballData = Secrets.Deproteger(Texte(r, "CleFootballData", ""), CleFootballData);
            FootballDataCompetition = Texte(r, "FootballDataCompetition", FootballDataCompetition);
            FootballDataSaison = Nombre(r, "FootballDataSaison", FootballDataSaison);
            MondeActualisationAutoJours = Math.Clamp(Nombre(r, "MondeActualisationAutoJours", MondeActualisationAutoJours), 0, 90);
            MondeVerificationPeriodique = Bool(r, "MondeVerificationPeriodique", MondeVerificationPeriodique);
            MondeClubElo = Bool(r, "MondeClubElo", MondeClubElo);
            JeuSurveillanceActive = Bool(r, "JeuSurveillanceActive", JeuSurveillanceActive);
            JeuEnregistrementAuto = Bool(r, "JeuEnregistrementAuto", JeuEnregistrementAuto);
            JeuConfianceMin = Math.Clamp(Nombre(r, "JeuConfianceMin", JeuConfianceMin), 0, 100);
            JeuMethodeCapture = CaptureFenetre.Code(CaptureFenetre.DepuisCode(Texte(r, "JeuMethodeCapture", JeuMethodeCapture)));
            if (r.TryGetProperty(nameof(JeuxConnus), out var jx) && jx.ValueKind == JsonValueKind.Array)
                JeuxConnus = jx.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!.Trim())
                    .Where(x => x.Length is > 0 and <= 60).Distinct(StringComparer.OrdinalIgnoreCase).Take(30).ToArray();
            OcrZoneX = Math.Max(0, Nombre(r, "OcrZoneX", OcrZoneX));
            OcrZoneY = Math.Max(0, Nombre(r, "OcrZoneY", OcrZoneY));
            OcrZoneLargeur = Math.Max(0, Nombre(r, "OcrZoneLargeur", OcrZoneLargeur));
            OcrZoneHauteur = Math.Max(0, Nombre(r, "OcrZoneHauteur", OcrZoneHauteur));
        }
        catch (JsonException)
        {
            Journal.Erreur(Path.GetFileName(chemin) + " illisible : valeurs ignorées.");
        }
    }

    private static string Texte(JsonElement r, string nom, string def) =>
        r.ValueKind == JsonValueKind.Object && r.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? def : def;

    private static bool Bool(JsonElement r, string nom, bool def) =>
        r.ValueKind == JsonValueKind.Object && r.TryGetProperty(nom, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
            ? v.GetBoolean() : def;

    private static int Nombre(JsonElement r, string nom, int def) =>
        r.ValueKind == JsonValueKind.Object && r.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n)
            ? n : def;
}

/// <summary>Paramètres modifiables depuis l'interface.</summary>
public record ParametresEntree(
    int? TimeoutWebSecondes = null,
    int? OcrDelaiSecondes = null,
    string? OcrLangue = null,
    bool? SourceTheSportsDbActive = null,
    bool? SourceWikipediaActive = null,
    bool? SourceWikidataActive = null,
    bool? SourceFootballDataActive = null,
    string? CleFootballData = null,
    string? FootballDataCompetition = null,
    int? FootballDataSaison = null,
    int? OcrZoneX = null,
    int? OcrZoneY = null,
    int? OcrZoneLargeur = null,
    int? OcrZoneHauteur = null,
    int? MondeActualisationAutoJours = null,
    bool? JeuSurveillanceActive = null,
    bool? JeuEnregistrementAuto = null,
    string? JeuMethodeCapture = null,
    int? JeuConfianceMin = null,
    string[]? JeuxConnus = null,
    bool? MondeVerificationPeriodique = null,
    bool? MondeClubElo = null);
