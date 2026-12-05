using System.Dynamic;
using System.Text;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using ScoutLink.Rapports;

namespace ScoutLink.Tests;

/// <summary>Rapports PDF, analyse des sessions de jeu, note en jeu vs réalité et rétrocompatibilité des fiches.</summary>
public class RapportsTests : IDisposable
{
    private readonly string _dossier = Path.Combine(Path.GetTempPath(), "rapports-" + Guid.NewGuid().ToString("N"));

    public RapportsTests() => Directory.CreateDirectory(_dossier);

    public void Dispose()
    {
        try { Directory.Delete(_dossier, true); } catch (IOException) { /* fichier temporaire : sans conséquence */ }
        GC.SuppressFinalize(this);
    }

    private string Chemin(string nom) => Path.Combine(_dossier, nom);

    // ------------------------------------------------------------------ données de test

    private static Joueur JoueurTest(int commentaires = 2) => new()
    {
        Id = 7, Nom = "Étienne Çelik-Müller", Pays = "Côte d'Ivoire", Age = 19, Poste = "Milieu", Club = "Académie Évry",
        Vitesse = 74, Technique = 88, Passes = 91, Placement = 69, Forme = 72, ValeurEur = 12_500_000, Reel = true,
        Carriere =
        {
            new Saison { Periode = "2023-24", Club = "Évry U17", Matchs = 20, Buts = 3, PassesDecisives = 6, Note = 70 },
            new Saison { Periode = "2024-25", Club = "Évry U19", Matchs = 26, Buts = 6, PassesDecisives = 9, Note = 76 },
            new Saison { Periode = "2025-26", Club = "Évry B", Matchs = 30, Buts = 8, PassesDecisives = 12, Note = 82 }
        },
        Commentaires = Enumerable.Range(1, commentaires)
            .Select(i => new Commentaire { Date = "2026-05-" + (10 + i % 15), Texte = "Très bon pied gauche, excellente vision du jeu et sens du placement défensif n°" + i + ". À revoir en match à l'extérieur (≥ 3 observations)." }).ToList(),
        NotesJeu = { new NoteJeu { Jeu = "EAFC", Edition = "FC 26", Date = "2026-01-10", Note = 78 }, new NoteJeu { Jeu = "FM", Edition = "FM 26", Date = "2026-02-01", Note = 130, Potentiel = 165 } }
    };

    private static FicheMonde FicheTest()
    {
        var ligne = new LigneMonde(42, "Étienne Çelik-Müller", "Côte d'Ivoire", 19, "Midfield", "Central Midfield", "Académie Évry", "Ligue 2",
            12_500_000, "", 72, 81, 80, 66, 61, 90, 24, 1900, 5, 8, 22.5);
        dynamic val = new ExpandoObject(); val.date = "2025-06-01"; val.valeur = 6_000_000L;
        dynamic val2 = new ExpandoObject(); val2.date = "2026-06-01"; val2.valeur = 12_500_000L;
        dynamic app = new ExpandoObject(); app.date = "2026-05-20"; app.competition = "FR2"; app.minutes = 90; app.buts = 1; app.passes = 0; app.jaunes = 1; app.rouges = 0;
        return new FicheMonde(ligne, "2007-03-02", "Gauche", 181, "https://example.org", "2028-06-30", 12_500_000, "France",
            "Explication", new List<SaisonMonde> { new("2024-25", 25, 1800, 4, 7, 3, 0), new("2025-26", 30, 2300, 8, 12, 5, 0) },
            new List<object> { val, val2 }, new List<object> { app }, "2026-06-01", 0, 0);
    }

    private static string Lire(string chemin) => Encoding.Latin1.GetString(File.ReadAllBytes(chemin));

    private static int Pages(string chemin)
    {
        using var doc = PdfReader.Open(chemin, PdfDocumentOpenMode.Import);
        return doc.PageCount;
    }

    private static void VerifierPdf(string chemin)
    {
        var octets = File.ReadAllBytes(chemin);
        Assert.True(octets.Length > 3000, "PDF trop petit : " + octets.Length);
        string texte = Encoding.Latin1.GetString(octets);
        Assert.StartsWith("%PDF-", texte, StringComparison.Ordinal);
        Assert.Contains("%%EOF", texte[^64..], StringComparison.Ordinal);
        using var doc = PdfReader.Open(chemin, PdfDocumentOpenMode.Import);
        Assert.True(doc.PageCount >= 1);
        // Police TrueType incorporée (WinAnsi ou Unicode selon les glyphes) : indispensable aux accents français.
        var objets = doc.Internals.GetAllObjects().OfType<PdfDictionary>().ToList();
        Assert.Contains(objets, o => o.Elements.ContainsKey("/FontFile2"));
        Assert.Contains(objets, o => o.Elements.GetName("/Encoding") is "/WinAnsiEncoding" or "/Identity-H");
        Assert.InRange(doc.Pages[0].Width.Point, 594, 596);   // A4
        Assert.InRange(doc.Pages[0].Height.Point, 841, 843);
    }

    // ------------------------------------------------------------------ PDF

    [Fact]
    public void RapportJoueurSuiviEstUnPdfValideAvecAccents()
    {
        string p = Chemin("joueur.pdf");
        RapportPdf.GenererJoueur(ConstructeurRapports.DepuisJoueur(JoueurTest()), p, new DateTime(2026, 6, 2, 14, 30, 0));
        VerifierPdf(p);
        Assert.Equal("Données : transfermarkt-datasets, licence CC0", ConstructeurRapports.Source);
    }

    [Fact]
    public void RapportJoueurObservatoireContientMatchsEtComposantes()
    {
        var fiche = FicheTest();
        var d = ConstructeurRapports.DepuisFicheMonde(fiche);
        Assert.Equal(4, d.Composantes.Count);
        Assert.Single(d.DerniersMatchs);
        Assert.Equal("Jaune", d.DerniersMatchs[0][5]);
        Assert.Equal(2, d.CourbeValeur.Count);
        Assert.Equal(81, d.Percentile);
        string p = Chemin("monde.pdf");
        RapportPdf.GenererJoueur(d, p);
        VerifierPdf(p);
    }

    [Fact]
    public void RapportJoueurSuiviAvecFicheMondeFusionneLesDeuxSources()
    {
        var d = ConstructeurRapports.DepuisJoueur(JoueurTest(), FicheTest());
        Assert.NotEmpty(d.DerniersMatchs);
        Assert.Equal(3, d.Saisons.Count);          // saisons de la fiche suivie conservées
        Assert.Equal(2, d.NotesJeu.Count(n => !n.StartsWith("Règles", StringComparison.Ordinal)));
        string p = Chemin("fusion.pdf");
        RapportPdf.GenererJoueur(d, p);
        VerifierPdf(p);
    }

    [Fact]
    public void RapportLongPasseSurPlusieursPages()
    {
        string p = Chemin("long.pdf");
        RapportPdf.GenererJoueur(ConstructeurRapports.DepuisJoueur(JoueurTest(30)), p);
        VerifierPdf(p);
        Assert.True(Pages(p) >= 2, "30 commentaires doivent déborder sur une 2e page");
    }

    [Fact]
    public void RapportJoueurSansAucuneDonneeNePlantePas()
    {
        string p = Chemin("vide.pdf");
        RapportPdf.GenererJoueur(ConstructeurRapports.DepuisJoueur(new Joueur { Nom = "Anonyme" }), p);
        VerifierPdf(p);
    }

    [Fact]
    public void ComparaisonMultiJoueursAUnePageParJoueurPlusLaSynthese()
    {
        var a = JoueurTest(); var b = JoueurTest(); b.Nom = "Noah Verhoeven"; b.Vitesse = 60; var c = JoueurTest(); c.Nom = "Amara Traoré";
        string p = Chemin("comparaison.pdf");
        RapportPdf.GenererComparaison(new[] { a, b, c }.Select(j => ConstructeurRapports.DepuisJoueur(j)).ToList(), p);
        VerifierPdf(p);
        Assert.True(Pages(p) >= 4);
        Assert.Throws<ArgumentException>(() => RapportPdf.GenererComparaison(new[] { ConstructeurRapports.DepuisJoueur(a) }, Chemin("x.pdf")));
    }

    [Fact]
    public void LesEspacesInsecablesNeProduisentPasDeGlyphesManquants()
    {
        Assert.Equal("1 234 567 €", RapportPdf.NettoyerTexte("1 234 567 €"));
    }

    // ------------------------------------------------------------------ analyse des sessions

    private static EvaluationSession Session(int jour, string jeu, int constr = 60, int press = 60, int poss = 60, int trans = 60, int fin = 60, int crea = 60, int disc = 60) => new()
    {
        Id = jour, NomJoueur = "Mes matchs", Jeu = jeu, Date = new DateTime(2026, 1, 1).AddDays(jour),
        Indicateurs = new StyleJeu { Construction = constr, Pression = press, Possession = poss, Transition = trans, Finition = fin, Creativite = crea, Discipline = disc }
    };

    [Fact]
    public void AnalyseDetecteUnePointFaibleRecurrentEtDonneUnConseil()
    {
        // Construction < 50 sur 5 des 7 dernières sessions.
        int[] c = { 40, 40, 60, 40, 40, 60, 40 };
        var s = c.Select((v, i) => Session(i, "EA FC 26", constr: v, fin: 80)).ToList();
        var r = AnalyseSessions.Analyser(s, "EA FC 26", 7);
        Assert.True(r.Suffisant);
        var f = Assert.Single(r.Faiblesses, x => x.Axe == "Construction");
        Assert.Contains("sur 5 des 7", f.Titre, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(f.Conseil));
        Assert.Contains(r.Forces, x => x.Axe == "Finition" && x.Titre.Contains("7 des 7", StringComparison.Ordinal));
    }

    [Fact]
    public void AnalyseNeDeclenchePasSousLeSeuilDeRecurrence()
    {
        int[] c = { 40, 40, 60, 60, 40, 60, 60 };   // 3 sur 7 seulement
        var r = AnalyseSessions.Analyser(c.Select((v, i) => Session(i, "FC", constr: v)), "FC", 7);
        Assert.DoesNotContain(r.Faiblesses, x => x.Axe == "Construction");
    }

    [Fact]
    public void AnalyseComparePeriodeRecenteEtPrecedente()
    {
        var s = new List<EvaluationSession>();
        for (int i = 0; i < 5; i++) s.Add(Session(i, "FC", press: 40));          // période précédente
        for (int i = 5; i < 10; i++) s.Add(Session(i, "FC", press: 62));         // période récente
        var r = AnalyseSessions.Analyser(s, "FC", 5);
        var pression = r.Axes.First(a => a.Axe == "Pression");
        Assert.Equal(62, pression.Recent, 6);
        Assert.Equal(40, pression.Precedent!.Value, 6);
        Assert.Equal("hausse", pression.Tendance);
        Assert.Contains(r.Forces, x => x.Axe == "Pression" && x.Titre.Contains("progression", StringComparison.Ordinal));
        Assert.Equal(5, r.NbPrecedentes);

        s = s.Select(x => { x.Indicateurs.Pression = 100 - x.Indicateurs.Pression; return x; }).ToList(); // 60 puis 38 : recul
        var recul = AnalyseSessions.Analyser(s, "FC", 5);
        Assert.Contains(recul.Faiblesses, x => x.Axe == "Pression" && x.Titre.Contains("recul", StringComparison.Ordinal));
    }

    [Fact]
    public void AnalyseDetecteLaDominationSansEfficacite()
    {
        var r = AnalyseSessions.Analyser(Enumerable.Range(0, 6).Select(i => Session(i, "FC", poss: 75, fin: 35)), "FC", 6);
        Assert.Contains(r.Faiblesses, x => x.Titre == "Domination sans efficacité");
    }

    [Fact]
    public void AnalyseSeFiltreParJeuEtExigeAuMoinsTroisSessions()
    {
        var s = new List<EvaluationSession> { Session(1, "FC 26"), Session(2, "FC 26"), Session(3, "eFootball"), Session(4, "FC 26 "), Session(5, "eFootball") };
        Assert.Equal(new[] { "FC 26", "eFootball" }, AnalyseSessions.Jeux(s));
        Assert.Equal(3, AnalyseSessions.Analyser(s, "fc 26").NbRecentes);
        var peu = AnalyseSessions.Analyser(s, "eFootball");
        Assert.False(peu.Suffisant);
        Assert.Empty(peu.Faiblesses);
        Assert.Contains("au moins 3", peu.Resume, StringComparison.Ordinal);
        Assert.Equal(0, AnalyseSessions.Analyser(Array.Empty<EvaluationSession>()).NbRecentes);
    }

    [Fact]
    public void RapportAnalyseEstUnPdfValide()
    {
        var s = Enumerable.Range(0, 14).Select(i => Session(i, "FC 26", constr: 35 + i % 3, press: 40 + i * 3, poss: 72, fin: 30 + i)).ToList();
        var r = AnalyseSessions.Analyser(s, "FC 26", 7);
        Assert.NotEmpty(r.Faiblesses);
        string p = Chemin("analyse.pdf");
        RapportPdf.GenererAnalyse(r, p);
        VerifierPdf(p);
        string vide = Chemin("analyse-vide.pdf");
        RapportPdf.GenererAnalyse(AnalyseSessions.Analyser(Array.Empty<EvaluationSession>()), vide);
        Assert.True(Pages(vide) >= 1);
    }

    // ------------------------------------------------------------------ note en jeu vs réalité

    [Theory]
    [InlineData("EAFC", 50, 0)]
    [InlineData("EAFC", 70, 50)]
    [InlineData("EAFC", 90, 100)]
    [InlineData("EAFC", 99, 100)]
    [InlineData("EAFC", 30, 0)]
    [InlineData("FM", 60, 0)]
    [InlineData("FM", 115, 50)]
    [InlineData("FM", 170, 100)]
    [InlineData("FM", 200, 100)]
    public void ConversionNoteJeuVersIndice(string jeu, int note, int attendu) =>
        Assert.Equal(attendu, NoteJeuVsReel.VersIndice(jeu, note));

    [Fact]
    public void ConversionInverseEtEtoilesFM()
    {
        Assert.Equal(70, NoteJeuVsReel.VersNoteJeu("EAFC", 50));
        Assert.Equal(115, NoteJeuVsReel.VersNoteJeu("FM", 50));
        Assert.Equal(200, NoteJeuVsReel.EtoilesVersCapacite(5));
        Assert.Equal(100, NoteJeuVsReel.EtoilesVersCapacite(2.5));
        Assert.Equal(20, NoteJeuVsReel.EtoilesVersCapacite(0));   // plancher : une demi-étoile
        Assert.Contains("50", NoteJeuVsReel.Regle("EAFC"), StringComparison.Ordinal);
    }

    [Fact]
    public void VerdictAuSeuil()
    {
        int eq = 50, forme = 62;
        Assert.Equal(VerdictJeu.SousNote, NoteJeuVsReel.Verdict(eq, forme));          // -12 : sous-noté
        Assert.Equal(VerdictJeu.Coherent, NoteJeuVsReel.Verdict(eq, forme - 1));      // -11 : cohérent
        Assert.Equal(VerdictJeu.SurNote, NoteJeuVsReel.Verdict(eq + 24, forme));      // +12 : sur-noté
        Assert.Equal(VerdictJeu.Coherent, NoteJeuVsReel.Verdict(60, 60));
        Assert.Equal(VerdictJeu.Indetermine, NoteJeuVsReel.Verdict(60, -1));
    }

    [Fact]
    public void ComparaisonProduitUnVerdictLisible()
    {
        var sous = NoteJeuVsReel.Comparer(new NoteJeu { Jeu = "EAFC", Note = 62 }, 80);   // 62 -> 30 ; réel 80
        Assert.Equal(VerdictJeu.SousNote, sous.Verdict);
        Assert.Equal(-50, sous.Ecart);
        Assert.StartsWith("Sous-noté dans le jeu", sous.Libelle, StringComparison.Ordinal);
        var sur = NoteJeuVsReel.Comparer(new NoteJeu { Jeu = "EAFC", Note = 88 }, 40);
        Assert.Equal(VerdictJeu.SurNote, sur.Verdict);
        var coh = NoteJeuVsReel.Comparer(new NoteJeu { Jeu = "FM", Note = 115 }, 52);
        Assert.Equal(VerdictJeu.Coherent, coh.Verdict);
        var inc = NoteJeuVsReel.Comparer(new NoteJeu { Jeu = "FM", Note = 115 }, -1);
        Assert.Equal(VerdictJeu.Indetermine, inc.Verdict);
    }

    [Fact]
    public void DerniereNoteParJeuEtComparaisonPrincipale()
    {
        var j = new Joueur
        {
            Forme = 60,
            NotesJeu =
            {
                new NoteJeu { Jeu = "EAFC", Date = "2025-09-01", Note = 60 },
                new NoteJeu { Jeu = "EAFC", Date = "2026-01-01", Note = 80 },
                new NoteJeu { Jeu = "FM", Date = "2026-02-01", Note = 118 }
            }
        };
        var dernieres = NoteJeuVsReel.DernieresNotes(j);
        Assert.Equal(2, dernieres.Count);
        Assert.Equal(80, dernieres.First(n => n.Jeu == "EAFC").Note);
        var p = NoteJeuVsReel.Principale(j)!;
        Assert.Equal("EAFC", p.Note.Jeu);       // EA 80 -> 75 (écart +15) contre FM 118 -> 53 (écart -7)
        Assert.Null(NoteJeuVsReel.Principale(new Joueur()));
    }

    [Fact]
    public void NoteJeuEntreeEstValidee()
    {
        Assert.True(Serveur.Valider(new NoteJeuEntree("EAFC", "FC 26", 85), out _));
        Assert.False(Serveur.Valider(new NoteJeuEntree("EAFC", "FC 26", 120), out string m));
        Assert.Contains("99", m, StringComparison.Ordinal);
        Assert.True(Serveur.Valider(new NoteJeuEntree("FM", "FM 26", 150, 180, "2026-03-01"), out _));
        Assert.False(Serveur.Valider(new NoteJeuEntree("FM", "FM 26", 201), out _));
        Assert.False(Serveur.Valider(new NoteJeuEntree("XX", "", 50), out _));
        Assert.False(Serveur.Valider(new NoteJeuEntree("FM", "", 50, 0, "demain"), out _));
    }

    // ------------------------------------------------------------------ rétrocompatibilité et persistance

    [Fact]
    public void AncienFichierSansNotesJeuSeChargeSansErreur()
    {
        string f = Chemin("ancien.json");
        File.WriteAllText(f, "{\"schemaVersion\":2,\"prochainId\":3,\"joueurs\":[{\"id\":1,\"nom\":\"Ancien\",\"pays\":\"France\",\"age\":20,\"poste\":\"Milieu\"," +
                             "\"club\":\"X\",\"vitesse\":50,\"technique\":50,\"passes\":50,\"placement\":50,\"carriere\":[],\"commentaires\":[]}," +
                             "{\"id\":2,\"nom\":\"Nul\",\"notesJeu\":null}]}");
        var depot = new Depot(f);
        Assert.Equal("", depot.ErreurChargement);
        Assert.All(depot.Tous(), j => Assert.NotNull(j.NotesJeu));
        Assert.Empty(depot.Trouver(1)!.NotesJeu);
        // Le format liste (très ancien) reste lisible.
        string g = Chemin("liste.json");
        File.WriteAllText(g, "[{\"id\":1,\"nom\":\"Liste\"}]");
        Assert.Empty(new Depot(g).Trouver(1)!.NotesJeu);
        // Et la sauvegarde exportée d'un ancien joueur se relit via le chemin de restauration.
        var lu = ScoutLink.Ui.Pages.PageJoueurs.LireSauvegarde("[{\"id\":1,\"nom\":\"Sauvegarde\"}]", out _);
        Assert.NotNull(lu);
        Assert.NotNull(lu![0].NotesJeu);
    }

    [Fact]
    public void NotesJeuSontPersisteesBorneesEtSupprimables()
    {
        string f = Chemin("notes.json");
        var depot = new Depot(f);
        var j = depot.Ajouter(new Joueur { Nom = "Test Notes", Pays = "France" });
        Assert.NotNull(depot.AjouterNoteJeu(j.Id, new NoteJeuEntree("EAFC", "FC 26", 84, 90, "2026-02-03")));
        Assert.NotNull(depot.AjouterNoteJeu(j.Id, new NoteJeuEntree("FM", "FM 26", 140)));
        Assert.Null(depot.AjouterNoteJeu(999, new NoteJeuEntree("FM", "", 100)));

        var relu = new Depot(f).Trouver(j.Id)!;
        Assert.Equal(2, relu.NotesJeu.Count);
        Assert.Equal(("EAFC", "FC 26", "2026-02-03", 84, 90), (relu.NotesJeu[0].Jeu, relu.NotesJeu[0].Edition, relu.NotesJeu[0].Date, relu.NotesJeu[0].Note, relu.NotesJeu[0].Potentiel));
        Assert.Equal(DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), relu.NotesJeu[1].Date);

        // Fichier trafiqué : valeurs hors bornes ramenées à l'échelle du jeu.
        File.WriteAllText(f, File.ReadAllText(f).Replace("\"note\": 84", "\"note\": 5000"));
        Assert.Equal(99, new Depot(f).Trouver(j.Id)!.NotesJeu[0].Note);

        Assert.NotNull(depot.SupprimerNoteJeu(j.Id, 0));
        Assert.Single(depot.Trouver(j.Id)!.NotesJeu);
        Assert.Null(depot.SupprimerNoteJeu(j.Id, 5));
    }

    [Fact]
    public void ClonageEtRestaurationConserventLesNotesJeu()
    {
        var depot = new Depot(Chemin("clone.json"));
        var j = depot.Ajouter(new Joueur { Nom = "Clone" });
        depot.AjouterNoteJeu(j.Id, new NoteJeuEntree("FM", "FM 26", 120, 150));
        var sauvegarde = JsonSerializerRoundTrip(depot.Exporter());
        depot.Remplacer(sauvegarde);
        Assert.Single(depot.Trouver(j.Id)!.NotesJeu);
    }

    private static List<Joueur> JsonSerializerRoundTrip(string json) =>
        System.Text.Json.JsonSerializer.Deserialize<DepotFichier>(json, Serveur.Json)!.Joueurs;
}
