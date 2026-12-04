using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>Cache disque des réponses API et suivi du quota journalier.</summary>
public static class CacheApi
{
    private static readonly string Dossier = Emplacements.SousDossier("cache");
    private static readonly string QuotaChemin = Emplacements.Chemin("quota.json");
    private static readonly object Verrou = new();

    public static bool Essayer(string cle, out string json)
    {
        json = "";
        string chemin = Path.Combine(Dossier, Hash(cle) + ".json");
        if (!File.Exists(chemin)) return false;
        try
        {
            if (DateTime.Now - File.GetLastWriteTime(chemin) > TimeSpan.FromHours(Config.DureeCacheHeures)) return false;
            json = File.ReadAllText(chemin);
            return true;
        }
        catch (IOException) { return false; }
    }

    public static void Ecrire(string cle, string json)
    {
        try
        {
            lock (Verrou)
            {
                string chemin = Path.Combine(Dossier, Hash(cle) + ".json");
                Emplacements.EcrireAtomique(chemin, json);
            }
        }
        catch (Exception ex) { Journal.Erreur("Écriture du cache impossible.", ex); }
    }

    public static int Restantes()
    {
        lock (Verrou)
        {
            if (!File.Exists(QuotaChemin)) return Config.QuotaJournalier;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(QuotaChemin));
                string date = doc.RootElement.TryGetProperty("date", out var d) ? d.GetString() ?? "" : "";
                int count = doc.RootElement.TryGetProperty("count", out var c) && c.TryGetInt32(out int n) ? n : 0;
                return date == DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    ? Math.Max(0, Config.QuotaJournalier - count)
                    : Config.QuotaJournalier;
            }
            catch { return Config.QuotaJournalier; }
        }
    }

    public static void NoterRequete()
    {
        lock (Verrou)
        {
            int count = Config.QuotaJournalier - Restantes();
            string date = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            File.WriteAllText(QuotaChemin, JsonSerializer.Serialize(new { date, count = count + 1 }));
        }
    }

    private static string Hash(string texte)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(texte));
        return Convert.ToHexString(bytes)[..24].ToLowerInvariant();
    }
}
