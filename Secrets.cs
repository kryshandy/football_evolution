using System.Security.Cryptography;
using System.Text;

/// <summary>Clé API stockée chiffrée pour l'utilisateur Windows courant (DPAPI).</summary>
public static class Secrets
{
    private const string Prefixe = "PROTECTED:";
    private static readonly string Chemin = Emplacements.Chemin("cle-api.txt");

    public static string Cle
    {
        get
        {
            string? env = Environment.GetEnvironmentVariable("APIFOOTBALL_KEY");
            if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
            if (!File.Exists(Chemin)) return "";

            string brut = File.ReadAllText(Chemin).Trim();
            if (brut == "") return "";

            if (brut.StartsWith(Prefixe, StringComparison.Ordinal))
            {
                try
                {
                    byte[] bytes = Convert.FromBase64String(brut[Prefixe.Length..]);
                    return Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser));
                }
                catch (Exception ex) when (ex is CryptographicException or FormatException)
                {
                    Journal.Erreur("Impossible de déchiffrer la clé API : saisissez-la de nouveau.");
                    return "";
                }
            }

            // Ancien fichier en clair : migration automatique.
            Definir(brut);
            return brut;
        }
    }

    public static void Definir(string cle)
    {
        byte[] bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(cle.Trim()), null, DataProtectionScope.CurrentUser);
        Emplacements.EcrireAtomique(Chemin, Prefixe + Convert.ToBase64String(bytes), sauvegarde: false);
    }

    public static bool EstConfiguree => Cle != "";

    /// <summary>Chiffre une valeur sensible (DPAPI, utilisateur courant) pour l'écrire dans un fichier de configuration.</summary>
    public static string Proteger(string valeur)
    {
        if (string.IsNullOrEmpty(valeur)) return "";
        byte[] bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(valeur), null, DataProtectionScope.CurrentUser);
        return Prefixe + Convert.ToBase64String(bytes);
    }

    /// <summary>Déchiffre une valeur écrite par <see cref="Proteger"/> ; accepte une ancienne valeur en clair.</summary>
    public static string Deproteger(string stocke, string defaut = "")
    {
        if (string.IsNullOrWhiteSpace(stocke)) return defaut;
        if (!stocke.StartsWith(Prefixe, StringComparison.Ordinal)) return stocke.Trim();
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stocke[Prefixe.Length..]), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            Journal.Erreur("Valeur chiffrée illisible : saisissez-la de nouveau.");
            return defaut;
        }
    }
}
