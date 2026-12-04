/// <summary>
/// Scoring heuristique de démonstration. La version complète utiliserait la vision par ordinateur
/// (suivi de silhouette, vitesse, trajectoires de passe). Les notes restent modifiables dans la fiche.
/// </summary>
public static class AnalyseurVideo
{
    private static long Hash(string s)
    {
        long h = 7;
        foreach (char c in s) h = (h * 31 + c) % 100003;
        return h;
    }

    public static bool Simule => true;

    public static (int vitesse, int technique, int passes, int placement) Analyser(string nom, string pays, string fichier, long taille)
    {
        long graine = Hash(nom + pays + fichier + taille);
        int Stat(int k) => 55 + (int)((graine * (k + 3)) % 38);
        return (Stat(1), Stat(2), Stat(3), Stat(4));
    }
}
