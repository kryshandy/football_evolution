using System.Diagnostics;

namespace ScoutLink.Tests;

/// <summary>Historique de l'indice de forme, règles d'alerte, persistance et vérification périodique.</summary>
public class AlertesTests
{
    private static string Dossier() =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "sl-alertes-" + Guid.NewGuid().ToString("N"))).FullName;

    private static EtatJoueurMonde E(long id, int indice, long valeur = 10_000_000, long club = 10, string poste = "Attack",
        string pays = "France", string comp = "GB1") =>
        new(id, "Joueur " + id, poste, pays, indice, indice, valeur, club, "Club " + club, comp, "premier-league");

    private static InstantaneForme I(string date, params EtatJoueurMonde[] joueurs) =>
        new() { Date = date, Joueurs = joueurs.ToDictionary(j => j.Id) };

    private static readonly HashSet<long> Aucun = new();

    // ------------------------------------------------------------------ historique

    [Fact]
    public void InstantaneEstIdempotentPourUneMemeDate()
    {
        var h = new HistoriqueForme(Path.Combine(Dossier(), "historique.db"));
        var r1 = h.Enregistrer("2026-05-31", new[] { E(1, 60), E(2, 40) });
        Assert.True(r1.Nouveau);
        Assert.Equal(2, r1.Joueurs);

        var r2 = h.Enregistrer("2026-05-31", new[] { E(1, 70), E(2, 40) });
        Assert.False(r2.Nouveau); // même date : remplacée, pas dupliquée
        Assert.Single(h.Dates());
        Assert.Equal(70, Assert.Single(h.Courbe(1)).Indice);

        var r3 = h.Enregistrer("2026-05-31", new[] { E(1, 99) }, remplacer: false);
        Assert.False(r3.Nouveau);
        Assert.Equal(70, Assert.Single(h.Courbe(1)).Indice); // laissé tel quel
        Assert.Equal(2, h.Charger("2026-05-31")!.Joueurs.Count);

        Assert.Throws<ArgumentException>(() => h.Enregistrer("31/05/2026", new[] { E(1, 1) }));
    }

    [Fact]
    public void PurgeGardeLesInstantanesLesPlusRecents()
    {
        var h = new HistoriqueForme(Path.Combine(Dossier(), "historique.db"));
        var debut = new DateOnly(2026, 1, 4);
        int purges = 0;
        for (int i = 0; i < 6; i++)
            purges += h.Enregistrer(debut.AddDays(7 * i).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                new[] { E(1, 50 + i) }, garder: 4).Purges;
        Assert.Equal(2, purges);
        var dates = h.Dates();
        Assert.Equal(4, dates.Count);
        Assert.Equal("2026-01-18", dates[0]);
        var courbe = h.Courbe(1);
        Assert.Equal(new[] { 52, 53, 54, 55 }, courbe.Select(p => p.Indice));
        Assert.Equal("Club 10", courbe[^1].Club);
        Assert.Empty(h.Courbe(999));

        var (prec, cour) = h.DeuxDerniers();
        Assert.Equal("2026-02-01", prec!.Date);
        Assert.Equal(55, cour!.Joueurs[1].Indice);
    }

    [Fact]
    public void InstantaneDepuisLaBaseMondiale()
    {
        var b = ObservatoireTests.ConstruireFixture();
        var h = new HistoriqueForme(Path.Combine(Dossier(), "historique.db"));
        var r = h.Enregistrer(b);
        Assert.True(r.Nouveau);
        Assert.Equal("2026-05-31", r.Date);
        Assert.Equal(2, r.Joueurs); // le retraité est exclu, comme dans le classement
        var p = Assert.Single(h.Courbe(1));
        Assert.Equal("Arsenal FC", p.Club);
        Assert.Equal(80_000_000, p.ValeurEur);
        Assert.InRange(p.Indice, 1, 100);
        Assert.False(h.Enregistrer(b, remplacer: false).Nouveau);
        Assert.False(new HistoriqueForme(Path.Combine(Dossier(), "absent.db")).Existe);
        Assert.Empty(new HistoriqueForme(Path.Combine(Dossier(), "absent.db")).Courbe(1));
    }

    [Fact]
    public void CinquanteMilleLignesEnQuelquesSecondes()
    {
        var h = new HistoriqueForme(Path.Combine(Dossier(), "historique.db"));
        var joueurs = Enumerable.Range(1, 50_000).Select(i => E(i, i % 101, i * 1000L, i % 700 + 1, comp: "C" + (i % 40))).ToList();
        var chrono = Stopwatch.StartNew();
        var r = h.Enregistrer("2026-05-31", joueurs);
        chrono.Stop();
        Assert.Equal(50_000, r.Joueurs);
        Assert.True(chrono.Elapsed < TimeSpan.FromSeconds(10), $"Instantané trop lent : {chrono.Elapsed}");
        Assert.Equal(50_000, h.Charger("2026-05-31")!.Joueurs.Count);
    }

    // ------------------------------------------------------------------ règles

    [Fact]
    public void RegleSeuilDeForme()
    {
        var p = I("2026-05-24", E(1, 75), E(2, 82), E(3, 85));
        var c = I("2026-05-31", E(1, 82), E(2, 85), E(3, 70));
        var hausse = new RegleAlerte { Type = TypeRegleAlerte.SeuilForme, Seuil = 80, Cible = CibleAlerte.Filtre };
        var a = Assert.Single(EvaluateurAlertes.Evaluer(new[] { hausse }, p, c, Aucun));
        Assert.Equal(1, a.JoueurId);
        Assert.Contains("dépasse 80", a.Message, StringComparison.Ordinal);
        Assert.Equal("Accent", a.Niveau);
        Assert.Equal(hausse.Id + "|1|2026-05-31", a.Id);

        var baisse = new RegleAlerte { Type = TypeRegleAlerte.SeuilForme, Seuil = 80, Sens = SensAlerte.Baisse, Cible = CibleAlerte.Filtre };
        Assert.Equal(3, Assert.Single(EvaluateurAlertes.Evaluer(new[] { baisse }, p, c, Aucun)).JoueurId);
        var deux = new RegleAlerte { Type = TypeRegleAlerte.SeuilForme, Seuil = 80, Sens = SensAlerte.LesDeux, Cible = CibleAlerte.Filtre };
        Assert.Equal(2, EvaluateurAlertes.Evaluer(new[] { deux }, p, c, Aucun).Count);
    }

    [Fact]
    public void RegleVariationDeForme()
    {
        var p = I("a", E(1, 50), E(2, 50), E(3, 50));
        var c = I("b", E(1, 62), E(2, 35), E(3, 55));
        var r = new RegleAlerte { Type = TypeRegleAlerte.VariationForme, Seuil = 10, Sens = SensAlerte.LesDeux, Cible = CibleAlerte.Filtre };
        var l = EvaluateurAlertes.Evaluer(new[] { r }, p, c, Aucun);
        Assert.Equal(new long[] { 2, 1 }, l.Select(a => a.JoueurId)); // triées par ampleur
        Assert.Contains("−15 points", l[0].Message, StringComparison.Ordinal);
        Assert.Equal("Attention", l[0].Niveau);
        r.Sens = SensAlerte.Hausse;
        Assert.Equal(1, Assert.Single(EvaluateurAlertes.Evaluer(new[] { r }, p, c, Aucun)).JoueurId);
    }

    [Fact]
    public void RegleVariationDeValeur()
    {
        var p = I("a", E(1, 50, 10_000_000), E(2, 50, 10_000_000), E(3, 50, 0));
        var c = I("b", E(1, 50, 13_000_000), E(2, 50, 7_000_000), E(3, 50, 5_000_000));
        var r = new RegleAlerte { Type = TypeRegleAlerte.VariationValeur, Seuil = 20, Sens = SensAlerte.Hausse, Cible = CibleAlerte.Filtre };
        var a = Assert.Single(EvaluateurAlertes.Evaluer(new[] { r }, p, c, Aucun));
        Assert.Equal(1, a.JoueurId);
        Assert.Contains("+30 %", a.Message, StringComparison.Ordinal);
        r.Sens = SensAlerte.Baisse;
        Assert.Equal(2, Assert.Single(EvaluateurAlertes.Evaluer(new[] { r }, p, c, Aucun)).JoueurId); // valeur inconnue (0) ignorée
    }

    [Fact]
    public void RegleTransfertDetecteLeChangementDeClub()
    {
        var p = I("a", E(1, 50, club: 10), E(2, 50, club: 10), E(3, 50, club: 0));
        var c = I("b", E(1, 50, club: 20), E(2, 50, club: 10), E(3, 50, club: 30));
        var r = new RegleAlerte { Type = TypeRegleAlerte.Transfert, Cible = CibleAlerte.Filtre };
        var a = Assert.Single(EvaluateurAlertes.Evaluer(new[] { r }, p, c, Aucun));
        Assert.Equal(1, a.JoueurId);
        Assert.Contains("Club 10 → Club 20", a.Message, StringComparison.Ordinal);
        Assert.Equal(TypeRegleAlerte.Transfert, a.Type);
    }

    [Fact]
    public void RegleEntreeDansUnTopParPosteEtPays()
    {
        // Top 2 des attaquants français.
        var p = I("a", E(1, 90), E(2, 85), E(3, 80), E(4, 99, poste: "Midfield"), E(5, 95, pays: "Spain"));
        var c = I("b", E(1, 90), E(2, 70), E(3, 88), E(4, 99, poste: "Midfield"), E(5, 95, pays: "Spain"), E(6, 60));
        var r = new RegleAlerte { Type = TypeRegleAlerte.EntreeTop, Seuil = 2, Cible = CibleAlerte.Filtre, Poste = "Attack", Pays = "France" };
        var a = Assert.Single(EvaluateurAlertes.Evaluer(new[] { r }, p, c, Aucun));
        Assert.Equal(3, a.JoueurId);
        Assert.Contains("top 2 (Attaquant, France)", a.Message, StringComparison.Ordinal);
        Assert.Contains("rang 2", a.Message, StringComparison.Ordinal);

        // Cible « suivis » : le périmètre reste celui des filtres, seuls les suivis sont signalés.
        r.Cible = CibleAlerte.Suivis;
        Assert.Empty(EvaluateurAlertes.Evaluer(new[] { r }, p, c, new HashSet<long> { 1 }));
        Assert.Single(EvaluateurAlertes.Evaluer(new[] { r }, p, c, new HashSet<long> { 3 }));
    }

    [Fact]
    public void CiblesReglesInactivesEtPlafond()
    {
        var p = I("a", E(1, 50), E(2, 50, poste: "Defender"), E(3, 50));
        var c = I("b", E(1, 70), E(2, 70, poste: "Defender"), E(3, 70));
        var joueur = new RegleAlerte { Type = TypeRegleAlerte.VariationForme, Seuil = 10, Cible = CibleAlerte.Joueur, JoueurId = 2 };
        Assert.Equal(2, Assert.Single(EvaluateurAlertes.Evaluer(new[] { joueur }, p, c, Aucun)).JoueurId);
        var suivis = new RegleAlerte { Type = TypeRegleAlerte.VariationForme, Seuil = 10, Cible = CibleAlerte.Suivis };
        Assert.Equal(new long[] { 3 }, EvaluateurAlertes.Evaluer(new[] { suivis }, p, c, new HashSet<long> { 3, 42 }).Select(a => a.JoueurId));
        var filtre = new RegleAlerte { Type = TypeRegleAlerte.VariationForme, Seuil = 10, Cible = CibleAlerte.Filtre, Poste = "Defender" };
        Assert.Equal(2, Assert.Single(EvaluateurAlertes.Evaluer(new[] { filtre }, p, c, Aucun)).JoueurId);
        filtre.Active = false;
        Assert.Empty(EvaluateurAlertes.Evaluer(new[] { filtre }, p, c, Aucun));

        // Nouveau joueur (absent du précédent instantané) : pas de variation calculable.
        Assert.Empty(EvaluateurAlertes.Evaluer(new[] { joueur }, I("a"), c, Aucun));

        var beaucoup = Enumerable.Range(1, 200).Select(i => E(i, 10)).ToArray();
        var apres = Enumerable.Range(1, 200).Select(i => E(i, 90)).ToArray();
        var tous = new RegleAlerte { Type = TypeRegleAlerte.VariationForme, Seuil = 10, Cible = CibleAlerte.Filtre };
        Assert.Equal(EvaluateurAlertes.MaxParRegle, EvaluateurAlertes.Evaluer(new[] { tous }, I("a", beaucoup), I("b", apres), Aucun).Count);
    }

    [Fact]
    public void NormalisationDesRegles()
    {
        var r = new RegleAlerte { Type = TypeRegleAlerte.SeuilForme, Seuil = 500, Cible = CibleAlerte.Joueur, JoueurId = 0, Id = "" }.Normaliser();
        Assert.Equal(100, r.Seuil);
        Assert.Equal(CibleAlerte.Suivis, r.Cible);
        Assert.NotEmpty(r.Id);
        Assert.Equal("Forme qui dépasse 100 · mes joueurs suivis", r.Description());
    }

    // ------------------------------------------------------------------ persistance

    [Fact]
    public void ReglesEtAlertesLuesSontPersistees()
    {
        string d = Dossier();
        ServiceAlertes.ConfigurerStockage(d);

        var defaut = ServiceAlertes.Regles();
        Assert.Equal(5, defaut.Count);
        Assert.Equal(4, defaut.Count(r => r.Active && r.Cible == CibleAlerte.Suivis));
        Assert.True(File.Exists(Path.Combine(d, "alertes-regles.json")));
        Assert.Contains("\"VariationForme\"", File.ReadAllText(Path.Combine(d, "alertes-regles.json")), StringComparison.Ordinal);

        var ajoutee = ServiceAlertes.AjouterRegle(new RegleAlerte { Type = TypeRegleAlerte.Transfert, Cible = CibleAlerte.Joueur, JoueurId = 7, NomJoueur = "Sept" });
        ServiceAlertes.ActiverRegle(ajoutee.Id, false);
        Assert.False(ServiceAlertes.Regles().Single(r => r.Id == ajoutee.Id).Active);
        Assert.True(ServiceAlertes.AUneRegleJoueur(7));
        Assert.Equal(2, ServiceAlertes.AjouterReglesJoueur(8, "Huit", new[] { TypeRegleAlerte.SeuilForme, TypeRegleAlerte.Transfert }));
        Assert.Equal(0, ServiceAlertes.AjouterReglesJoueur(8, "Huit", new[] { TypeRegleAlerte.Transfert }));
        Assert.True(ServiceAlertes.SupprimerRegle(ajoutee.Id));
        Assert.Equal(7, ServiceAlertes.Regles().Count);

        var a1 = new AlerteMonde { Id = "r|1|d", Nom = "Un", Message = "m1" };
        var a2 = new AlerteMonde { Id = "r|2|d", Nom = "Deux", Message = "m2" };
        Assert.Equal(2, ServiceAlertes.AjouterAlertes(new[] { a1, a2 }).Count);
        Assert.Empty(ServiceAlertes.AjouterAlertes(new[] { new AlerteMonde { Id = "r|1|d" } })); // dédoublonnée
        Assert.Equal(2, ServiceAlertes.NonLues());

        ServiceAlertes.MarquerLue("r|1|d");
        ServiceAlertes.ConfigurerStockage(d); // relecture depuis le disque
        var relues = ServiceAlertes.Alertes();
        Assert.True(relues.Single(a => a.Id == "r|1|d").Lue);
        Assert.False(relues.Single(a => a.Id == "r|2|d").Lue);
        Assert.Equal(1, ServiceAlertes.NonLues());

        Assert.Equal(1, ServiceAlertes.SupprimerLues());
        Assert.Equal(1, ServiceAlertes.ToutMarquerLu());
        Assert.Equal(0, ServiceAlertes.NonLues());

        // Fichier corrompu avec copie de secours valide : restauration depuis le .bak.
        File.WriteAllText(Path.Combine(d, "alertes.json"), "{pas du json");
        Assert.Single(ServiceAlertes.Alertes());
        // Fichier et copie corrompus : repart de zéro (le fichier corrompu est mis de côté).
        File.WriteAllText(Path.Combine(d, "alertes.json"), "{pas du json");
        File.WriteAllText(Path.Combine(d, "alertes.json.bak"), "{pas du json");
        Assert.Empty(ServiceAlertes.Alertes());
    }

    [Fact]
    public void ImportDeclencheLesAlertesDesJoueursSuivis()
    {
        string d = Dossier();
        ServiceAlertes.ConfigurerStockage(d);
        var b = ObservatoireTests.ConstruireFixture();
        var depot = new Depot(Path.Combine(d, "joueurs.json"));
        depot.Ajouter(new Joueur { Nom = "Buteur Régulier", Reel = true, Suivi = true, IdExterne = "tm:1" });

        // Instantané de la semaine précédente : autre club, forme bien plus basse, valeur moitié moindre.
        ServiceAlertes.Historique.Enregistrer("2026-05-24", new[]
        {
            new EtatJoueurMonde(1, "Buteur Régulier", "Attack", "France", 20, 10, 40_000_000, 20, "Chelsea FC", "GB1", "premier-league")
        });
        var notifs = new List<string>();
        ServiceAlertes.Notifier = (t, m) => notifs.Add(t);
        try
        {
            var r = ServiceAlertes.TraiterImport(b, depot);
            Assert.True(r.Instantane!.Nouveau);
            var alertes = ServiceAlertes.Alertes();
            Assert.Contains(alertes, a => a.Type == TypeRegleAlerte.Transfert && a.Message.Contains("Chelsea FC → Arsenal FC", StringComparison.Ordinal));
            Assert.Contains(alertes, a => a.Type == TypeRegleAlerte.VariationForme && a.JoueurId == 1);
            Assert.Contains(alertes, a => a.Type == TypeRegleAlerte.VariationValeur && a.Message.Contains("+100 %", StringComparison.Ordinal));
            Assert.Equal(r.NouvellesAlertes, alertes.Count);
            Assert.Single(notifs);

            // Même date de référence : ni nouvel instantané ni alerte en double.
            var r2 = ServiceAlertes.TraiterImport(b, depot);
            Assert.False(r2.Instantane!.Nouveau);
            Assert.Equal(0, r2.NouvellesAlertes);
            Assert.Equal(alertes.Count, ServiceAlertes.Alertes().Count);
            Assert.Equal(2, ServiceAlertes.Historique.Dates().Count);
        }
        finally { ServiceAlertes.Notifier = null; }
    }

    // ------------------------------------------------------------------ vérification périodique

    [Fact]
    public void PlanificateurRespecteLeReglageEtNeSeChevauchePas()
    {
        bool active = false;
        int appels = 0;
        PlanificateurMonde? p = null;
        bool imbrique = true;
        p = new PlanificateurMonde(() => active, () => { appels++; imbrique = p!.Echeance(); }, TimeSpan.FromHours(6), demarrer: false);
        Assert.Null(p.ProchaineVerification);
        Assert.False(p.Echeance());
        Assert.Equal(0, appels);

        active = true;
        Assert.True(p.Echeance());
        Assert.Equal(1, appels);
        Assert.False(imbrique); // une vérification en cours n'est jamais relancée
        Assert.InRange(p.ProchaineVerification!.Value, DateTime.Now.AddHours(5.9), DateTime.Now.AddHours(6.1));
        Assert.NotNull(p.DerniereVerification);

        using var erreur = new PlanificateurMonde(() => true, () => throw new HttpRequestException("hors ligne"), demarrer: false);
        Assert.False(erreur.Echeance()); // silencieux : journalisé, pas d'exception
        p.Dispose();
    }

    [Fact]
    public void ReglageDeVerificationPeriodiqueEstEnregistre()
    {
        bool avant = Config.MondeVerificationPeriodique;
        try
        {
            Config.Enregistrer(new ParametresEntree(MondeVerificationPeriodique: !avant));
            Config.Charger();
            Assert.Equal(!avant, Config.MondeVerificationPeriodique);
        }
        finally { Config.Enregistrer(new ParametresEntree(MondeVerificationPeriodique: avant)); }
    }

    /// <summary>Validation sur une copie de la vraie base (variable SCOUTLINK_BASE_REELLE), ignorée sinon.</summary>
    [Fact]
    public void InstantaneSurUneCopieDeLaVraieBase()
    {
        string? source = Environment.GetEnvironmentVariable("SCOUTLINK_BASE_REELLE");
        if (string.IsNullOrEmpty(source) || !File.Exists(source)) return;
        string d = Dossier();
        string copie = Path.Combine(d, "monde.db");
        File.Copy(source, copie);
        var h = new HistoriqueForme(Path.Combine(d, "historique.db"));
        var chrono = Stopwatch.StartNew();
        var r = h.Enregistrer(new BaseMonde(copie));
        chrono.Stop();
        Assert.True(r.Nouveau);
        Assert.True(r.Joueurs > 1000);
        Assert.True(chrono.Elapsed < TimeSpan.FromSeconds(15), chrono.Elapsed.ToString());
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "sl-perf-reelle.txt"),
            $"{r.Joueurs} joueurs en {chrono.ElapsedMilliseconds} ms ; fichier {new FileInfo(h.Chemin).Length} octets");
    }
}
