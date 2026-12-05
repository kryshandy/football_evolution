using System.Windows.Forms;
using System.Runtime.InteropServices;

/// <summary>
/// Raccourci clavier global (RegisterHotKey) : fonctionne même quand le jeu a le focus.
/// Pas de hook clavier bas niveau, pas d'injection : Windows nous envoie simplement WM_HOTKEY.
/// </summary>
public sealed class RaccourciGlobal : NativeWindow, IDisposable
{
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_NOREPEAT = 0x4000;
    private const int Id = 0x5C01;

    public event Action? Presse;
    public bool Actif { get; }
    public string Libelle { get; }

    public RaccourciGlobal(Keys touche = Keys.S, bool ctrl = true, bool shift = true, bool alt = false)
    {
        CreateHandle(new CreateParams());
        uint mod = MOD_NOREPEAT | (ctrl ? MOD_CONTROL : 0) | (shift ? MOD_SHIFT : 0) | (alt ? MOD_ALT : 0);
        Actif = RegisterHotKey(Handle, Id, mod, (uint)touche);
        Libelle = (ctrl ? "Ctrl+" : "") + (shift ? "Maj+" : "") + (alt ? "Alt+" : "") + touche;
        if (!Actif) Journal.Erreur("Raccourci global " + Libelle + " déjà utilisé par une autre application.");
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && (int)m.WParam == Id) Presse?.Invoke();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (Actif) UnregisterHotKey(Handle, Id);
        DestroyHandle();
    }
}
