/// <summary>Contrat de stockage : permet de remplacer le fichier par un faux dépôt en tests.</summary>
public interface IDepot
{
    string ErreurChargement { get; }
    string Exporter();
    void Remplacer(List<Joueur> joueurs);
    List<Joueur> Tous();
    Joueur? Trouver(int id);
    Joueur? TrouverReel(string? idExterne, string? idApi);
    Joueur Ajouter(Joueur j);
    Joueur? Fusionner(Joueur source, string? origine = null);
    Joueur? Restaurer(Joueur j);
    Joueur? Basculer(int id);
    bool Supprimer(int id);
    Joueur? ImporterSaisons(int id, List<Saison> nouvelles, string idApi);
    Joueur? AjouterSaison(int id, NouvelleSaison s);
    Joueur? SupprimerSaison(int id, int index);
    Joueur? MettreNotes(int id, NotesEntree notes);
    Joueur? AjouterCommentaire(int id, string texte);
    Joueur? AjouterNoteJeu(int id, NoteJeuEntree note);
    Joueur? SupprimerNoteJeu(int id, int index);
    Joueur? DefinirIdApi(int id, string idApi);
    List<Alerte> Alertes();
    /// <summary>Met à jour une fiche suivie depuis les données réelles (club, âge, forme, saisons).</summary>
    Joueur? Synchroniser(int id, SynchroReelle s);
}
