using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace ScoutLink.Ui.Pages;

/// <summary>
/// Carte « Note en jeu vs réalité » de la fiche d'un joueur suivi : saisie des notes dans EA SPORTS FC et
/// Football Manager, comparaison avec l'indice de forme réel (et le percentile de l'Observatoire), verdict lisible
/// et règle de conversion expliquée.
/// </summary>
internal static class CarteNoteJeu
{
    private static CultureInfo Fr => L.Culture;

    internal static string Cle(VerdictJeu v) => v switch
    {
        VerdictJeu.Coherent => "Accent",
        VerdictJeu.SurNote => "Attention",
        VerdictJeu.SousNote => "Info",
        _ => "Texte2"
    };

    public static Border Construire(PageBase page, Joueur j)
    {
        var fenetre = FenetrePrincipale.Instance!;
        var contenu = new List<UIElement?> { U.Section(L.T("Note en jeu vs réalité")) };

        // Percentile de l'Observatoire : lu hors du fil d'interface, affiché dès qu'il arrive.
        var percentile = U.Sous(j.IdExterne.StartsWith(ServiceMonde.PrefixeId, StringComparison.Ordinal) ? L.T("Percentile Observatoire : chargement…") : "");
        if (percentile.Text.Length > 0)
            Tache.Lancer(async () =>
            {
                var fiche = await Task.Run(() => ExportPdfUi.FicheLiee(j));
                if (!ReferenceEquals(fenetre.PageCourante, page)) return;
                percentile.Text = fiche != null && fiche.Joueur.Minutes > 0
                    ? L.F("Percentile Observatoire : meilleur que {0} % des joueurs ayant joué récemment.", fiche.Joueur.Percentile)
                    : L.T("Percentile Observatoire : indisponible (aucune minute récente).");
            });

        var comparaisons = NoteJeuVsReel.Comparaisons(j);
        if (comparaisons.Count == 0)
        {
            contenu.Add(U.Sous(L.T("Aucune note de jeu saisie. Ajoutez la note du joueur dans EA SPORTS FC ou Football Manager pour la confronter à sa forme réelle.")));
        }
        foreach (var c in comparaisons)
        {
            string edition = c.Note.Edition.Length > 0 ? " " + c.Note.Edition : "";
            contenu.Add(U.Separateur(4));
            contenu.Add(U.Grille("*,Auto", 12,
                U.Pile(2, U.T($"{c.JeuLibelle}{edition}", Theme.TailleMd, FontWeights.SemiBold),
                    U.Sous(L.F("{0} · saisie du {1}", Libelle(c.Note), c.Note.Date) + (c.Note.Potentiel > 0 ? L.F(" · potentiel {0}", c.Note.Potentiel) : ""))),
                U.Pastille(NoteJeuVsReel.LibelleVerdict(c.Verdict), Cle(c.Verdict),
                    c.Verdict == VerdictJeu.Coherent ? Ic.Valider : c.Verdict == VerdictJeu.Indetermine ? Ic.Info : Ic.Alerte)));
            contenu.Add(new Jauge(L.T("Note du jeu (équivalent)"), c.EquivalentIndice));
            contenu.Add(c.FormeReelle >= 0 ? new Jauge(L.T("Forme réelle"), c.FormeReelle, "Serie2") : U.Sous(L.T("Forme réelle inconnue : suivez ce joueur depuis l'Observatoire.")));
            contenu.Add(U.T(c.Libelle, Theme.TailleSm, null, "Texte2"));
        }
        if (percentile.Text.Length > 0) contenu.Add(percentile);

        contenu.Add(U.T(L.F("Comment c'est calculé : {0} {1}", NoteJeuVsReel.Regle("EAFC"), NoteJeuVsReel.Regle("FM")) +
            L.F(" Verdict : « sous-noté » ou « sur-noté » si l'équivalent s'écarte de plus de {0} points de l'indice de forme réel, « cohérent » sinon. ", NoteJeuVsReel.SeuilEcart - 1) +
            L.T("Les deux échelles ne mesurent pas la même chose (le jeu juge le talent, l'indice la forme récente) : c'est un signal à vérifier, pas un jugement."),
            Theme.TailleXs, null, "Texte2"));

        // Historique des saisies
        if (j.NotesJeu.Count > 0)
        {
            var historique = new StackPanel();
            for (int i = j.NotesJeu.Count - 1; i >= 0; i--)
            {
                var n = j.NotesJeu[i];
                int index = i;
                historique.Children.Add(U.Grille("*,Auto", 8,
                    U.Sous($"{n.Date} · {NoteJeuVsReel.NomJeu(n.Jeu)} {n.Edition} : {Libelle(n)}" + (n.Potentiel > 0 ? L.F(" (potentiel {0})", n.Potentiel) : "")),
                    U.BoutonIcone(Ic.Supprimer, L.T("Supprimer cette note"), () => { fenetre.Depot.SupprimerNoteJeu(j.Id, index); fenetre.Recharger(); }, "Danger")));
            }
            contenu.Add(U.Separateur(4));
            contenu.Add(historique);
        }

        // Saisie
        var echelle = U.Liste(new U.Choix[]
        {
            new("ea", L.T("EA SPORTS FC : note générale 1-99")),
            new("fm", L.T("Football Manager : capacité 1-200")),
            new("fmetoiles", L.T("Football Manager : étoiles 0,5-5"))
        }, "ea", null, 270);
        var edit = U.Champ("FC 26", "", 90);
        var note = U.Champ(L.T("Note"), "", 80);
        var potentiel = U.Champ(L.T("Potentiel"), "", 80);
        var date = U.Champ(L.T("aaaa-mm-jj"), DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 110);
        contenu.Add(U.Separateur(4));
        contenu.Add(U.Flux(10, U.Etiquette(L.T("Jeu et échelle"), echelle), U.Etiquette(L.T("Édition"), edit), U.Etiquette(L.T("Note actuelle"), note),
            U.Etiquette(L.T("Potentiel (facultatif)"), potentiel), U.Etiquette(L.T("Date"), date),
            U.Bouton(L.T("Ajouter la note"), () =>
            {
                string choix = echelle.Valeur();
                string jeu = choix == "ea" ? "EAFC" : "FM";
                if (!Lire(note.Text, choix, out int n)) { Notif.Erreur(MessageEchelle(choix)); return; }
                int p = 0;
                if (potentiel.Text.Trim().Length > 0 && !Lire(potentiel.Text, choix, out p)) { Notif.Erreur(L.F("Potentiel : {0}", MessageEchelle(choix))); return; }
                var entree = new NoteJeuEntree(jeu, edit.Text.Trim(), n, p, date.Text.Trim());
                if (!Serveur.Valider(entree, out string m)) { Notif.Erreur(m); return; }
                if (fenetre.Depot.AjouterNoteJeu(j.Id, entree) == null) { Notif.Erreur(L.T("Note non enregistrée (fiche introuvable ou 200 notes atteintes).")); return; }
                Notif.Info(L.T("Note de jeu enregistrée."));
                fenetre.Recharger();
            }, "BoutonPrimaire", Ic.Ajouter).Marge(0, 20, 0, 0)));

        return U.Carte(U.Pile(8, contenu.ToArray()));
    }

    private static string Libelle(NoteJeu n) =>
        n.Jeu == "FM" ? L.F("capacité {0}/200 (≈ {1} étoiles)", n.Note, Math.Round(n.Note / 40.0, 1).ToString("0.#", Fr)) : L.F("note générale {0}/99", n.Note);

    private static string MessageEchelle(string choix) => choix switch
    {
        "ea" => L.T("Dans EA SPORTS FC, la note va de 1 à 99."),
        "fm" => L.T("Dans Football Manager, la capacité va de 1 à 200."),
        _ => L.T("Le nombre d'étoiles va de 0,5 à 5.")
    };

    /// <summary>Lit la saisie selon l'échelle choisie (étoiles converties en capacité 1-200).</summary>
    internal static bool Lire(string? texte, string choix, out int valeur)
    {
        valeur = 0;
        string t = (texte ?? "").Trim().Replace(',', '.');
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || double.IsNaN(v)) return false;
        switch (choix)
        {
            case "fmetoiles":
                if (v < 0.5 || v > 5) return false;
                valeur = NoteJeuVsReel.EtoilesVersCapacite(v);
                return true;
            case "fm":
                if (v < 1 || v > 200) return false;
                break;
            default:
                if (v < 1 || v > 99) return false;
                break;
        }
        valeur = (int)Math.Round(v, MidpointRounding.AwayFromZero);
        return true;
    }
}
