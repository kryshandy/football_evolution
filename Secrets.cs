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
                catch (CryptographicException)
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
        Emplacements.EcrireAtomique(Chemin, Prefixe + Convert.ToBase64String(bytes));
    }

    public static bool EstConfiguree => Cle != "";
}
