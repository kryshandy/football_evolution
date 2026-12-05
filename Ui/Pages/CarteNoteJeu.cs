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
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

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
        var contenu = new List<UIElement?> { U.Section("Note en jeu vs réalité") };

        // Percentile de l'Observatoire : lu hors du fil d'interface, affiché dès qu'il arrive.
        var percentile = U.Sous(j.IdExterne.StartsWith(ServiceMonde.PrefixeId, StringComparison.Ordinal) ? "Percentile Observatoire : chargement…" : "");
        if (percentile.Text.Length > 0)
            Tache.Lancer(async () =>
            {
                var fiche = await Task.Run(() => ExportPdfUi.FicheLiee(j));
                if (!ReferenceEquals(fenetre.PageCourante, page)) return;
                percentile.Text = fiche != null && fiche.Joueur.Minutes > 0
                    ? $"Percentile Observatoire : meilleur que {fiche.Joueur.Percentile} % des joueurs ayant joué récemment."
                    : "Percentile Observatoire : indisponible (aucune minute récente).";
            });

        var comparaisons = NoteJeuVsReel.Comparaisons(j);
        if (comparaisons.Count == 0)
        {
            contenu.Add(U.Sous("Aucune note de jeu saisie. Ajoutez la note du joueur dans EA SPORTS FC ou Football Manager pour la confronter à sa forme réelle."));
        }
        foreach (var c in comparaisons)
        {
            string edition = c.Note.Edition.Length > 0 ? " " + c.Note.Edition : "";
            contenu.Add(U.Separateur(4));
            contenu.Add(U.Grille("*,Auto", 12,
                U.Pile(2, U.T($"{c.JeuLibelle}{edition}", Theme.TailleMd, FontWeights.SemiBold),
                    U.Sous($"{Libelle(c.Note)} · saisie du {c.Note.Date}" + (c.Note.Potentiel > 0 ? $" · potentiel {c.Note.Potentiel}" : ""))),
                U.Pastille(NoteJeuVsReel.LibelleVerdict(c.Verdict), Cle(c.Verdict),
                    c.Verdict == VerdictJeu.Coherent ? Ic.Valider : c.Verdict == VerdictJeu.Indetermine ? Ic.Info : Ic.Alerte)));
            contenu.Add(new Jauge("Note du jeu (équivalent)", c.EquivalentIndice));
            contenu.Add(c.FormeReelle >= 0 ? new Jauge("Forme réelle", c.FormeReelle, "Serie2") : U.Sous("Forme réelle inconnue : suivez ce joueur depuis l'Observatoire."));
            contenu.Add(U.T(c.Libelle, Theme.TailleSm, null, "Texte2"));
        }
        if (percentile.Text.Length > 0) contenu.Add(percentile);

        contenu.Add(U.T("Comment c'est calculé : " + NoteJeuVsReel.Regle("EAFC") + " " + NoteJeuVsReel.Regle("FM") +
            $" Verdict : « sous-noté » ou « sur-noté » si l'équivalent s'écarte de plus de {NoteJeuVsReel.SeuilEcart - 1} points de l'indice de forme réel, « cohérent » sinon. " +
            "Les deux échelles ne mesurent pas la même chose (le jeu juge le talent, l'indice la forme récente) : c'est un signal à vérifier, pas un jugement.",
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
                    U.Sous($"{n.Date} · {NoteJeuVsReel.NomJeu(n.Jeu)} {n.Edition} : {Libelle(n)}" + (n.Potentiel > 0 ? $" (potentiel {n.Potentiel})" : "")),
                    U.BoutonIcone(Ic.Supprimer, "Supprimer cette note", () => { fenetre.Depot.SupprimerNoteJeu(j.Id, index); fenetre.Recharger(); }, "Danger")));
            }
            contenu.Add(U.Separateur(4));
            contenu.Add(historique);
        }

        // Saisie
        var echelle = U.Liste(new U.Choix[]
        {
            new("ea", "EA SPORTS FC : note générale 1-99"),
            new("fm", "Football Manager : capacité 1-200"),
            new("fmetoiles", "Football Manager : étoiles 0,5-5")
        }, "ea", null, 270);
        var edit = U.Champ("FC 26", "", 90);
        var note = U.Champ("Note", "", 80);
        var potentiel = U.Champ("Potentiel", "", 80);
        var date = U.Champ("aaaa-mm-jj", DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 110);
        contenu.Add(U.Separateur(4));
        contenu.Add(U.Flux(10, U.Etiquette("Jeu et échelle", echelle), U.Etiquette("Édition", edit), U.Etiquette("Note actuelle", note),
            U.Etiquette("Potentiel (facultatif)", potentiel), U.Etiquette("Date", date),
            U.Bouton("Ajouter la note", () =>
            {
                string choix = echelle.Valeur();
                string jeu = choix == "ea" ? "EAFC" : "FM";
                if (!Lire(note.Text, choix, out int n)) { Notif.Erreur(MessageEchelle(choix)); return; }
                int p = 0;
                if (potentiel.Text.Trim().Length > 0 && !Lire(potentiel.Text, choix, out p)) { Notif.Erreur("Potentiel : " + MessageEchelle(choix)); return; }
                var entree = new NoteJeuEntree(jeu, edit.Text.Trim(), n, p, date.Text.Trim());
                if (!Serveur.Valider(entree, out string m)) { Notif.Erreur(m); return; }
                if (fenetre.Depot.AjouterNoteJeu(j.Id, entree) == null) { Notif.Erreur("Note non enregistrée (fiche introuvable ou 200 notes atteintes)."); return; }
                Notif.Info("Note de jeu enregistrée.");
                fenetre.Recharger();
            }, "BoutonPrimaire", Ic.Ajouter).Marge(0, 20, 0, 0)));

        return U.Carte(U.Pile(8, contenu.ToArray()));
    }

    private static string Libelle(NoteJeu n) =>
        n.Jeu == "FM" ? $"capacité {n.Note}/200 (≈ {Math.Round(n.Note / 40.0, 1).ToString("0.#", Fr)} étoiles)" : $"note générale {n.Note}/99";

    private static string MessageEchelle(string choix) => choix switch
    {
        "ea" => "Dans EA SPORTS FC, la note va de 1 à 99.",
        "fm" => "Dans Football Manager, la capacité va de 1 à 200.",
        _ => "Le nombre d'étoiles va de 0,5 à 5."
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
