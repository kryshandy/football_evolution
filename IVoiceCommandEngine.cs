using System.Speech.Recognition;

/// <summary>Contrat d'un moteur de commande vocale. Permet un fallback (ex. Vosk) sans modifier l'UI.</summary>
public interface IVoiceCommandEngine : IDisposable
{
    bool Disponible { get; }
    bool Ecoute { get; }
    string Culture { get; }
    string DernierTexte { get; }
    string DerniereCommande { get; }
    string Erreur { get; }
    object Etat();
    void Demarrer();
    void Arreter();
}