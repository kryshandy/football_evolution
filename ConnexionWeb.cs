using System.Net;
using System.Text;

/// <summary>Client HTTP partagé avec retry, timeout, cache disque et User-Agent pour les connecteurs web.</summary>
public static class ConnexionWeb
{
    internal static readonly HttpClient Http;
    private static readonly Random _hasard = new();

    static ConnexionWeb()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            MaxAutomaticRedirections = 3
        };
        // Réponses lues en mémoire plafonnées à 16 Mo (les gros téléchargements de l'import sont lus en flux).
        Http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(Config.TimeoutWebSecondes), MaxResponseContentBufferSize = 16 * 1024 * 1024 };
        Http.DefaultRequestHeaders.UserAgent.ParseAdd(Config.UserAgent);
        Http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr-FR,fr;q=0.9,en;q=0.8");
    }

    /// <summary>GET avec retry limité et mise en cache disque.</summary>
    public static async Task<string> GetStringAsync(string cleCache, string url, CancellationToken ct = default)
    {
        if (CacheApi.Essayer(cleCache, out string? cache) && !string.IsNullOrEmpty(cache))
            return cache;

        Exception? dernier = null;
        for (int tentative = 0; tentative < Config.NbTentativesWeb; tentative++)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(Config.TimeoutWebSecondes));
                string texte = await Http.GetStringAsync(url, cts.Token);
                CacheApi.Ecrire(cleCache, texte);
                return texte;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                dernier = ex;
                if (tentative < Config.NbTentativesWeb - 1)
                    await Task.Delay(Config.DelaiRetryMillises * (tentative + 1), ct);
            }
        }
        throw dernier ?? new InvalidOperationException("Échec de la requête HTTP vers " + url);
    }

    public static void DisposeHttp()
    {
        try { Http.Dispose(); } catch { }
    }
}