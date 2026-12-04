using System.Collections.Specialized;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

/// <summary>Fenêtre Windows : WebView2, messages JS ↔ C#, raccourcis et position mémorisée.</summary>
public sealed class Fenetre : Form
{
    private static readonly string CheminPosition = Emplacements.Chemin("fenetre.json");
    private readonly WebView2 _web;
    private readonly Label _chargement;
    private readonly string _racineWeb;
    private readonly NotifyIcon _barre;
    private bool _quitter;
    private readonly uint _messageAfficher = Program.RegisterWindowMessage(Program.MessageAfficher);
    private readonly CommandeVocale _voix;

    public Fenetre()
    {
        _racineWeb = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        Text = "ScoutLink";
        BackColor = Color.FromArgb(6, 19, 13);
        KeyPreview = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application; }
        catch { Icon = SystemIcons.Application; }
        ChargerPosition();

        _barre = new NotifyIcon
        {
            Icon = Icon ?? SystemIcons.Application,
            Text = "ScoutLink",
            Visible = true,
            ContextMenuStrip = new ContextMenuStrip()
        };
        _barre.ContextMenuStrip!.Items.Add("Afficher ScoutLink", null, (_, _) => Afficher());
        _barre.ContextMenuStrip.Items.Add("À propos", null, (_, _) => Js("apropos()"));
        _barre.ContextMenuStrip.Items.Add("-");
        _barre.ContextMenuStrip.Items.Add("Quitter", null, (_, _) => Quitter());
        _barre.DoubleClick += (_, _) => Afficher();

        _voix = new CommandeVocale(EmettreJs);
        Serveur.Voix = _voix;

        _chargement = new Label
        {
            Text = "Chargement de ScoutLink…",
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(143, 179, 161),
            BackColor = Color.FromArgb(6, 19, 13),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 14)
        };
        Controls.Add(_chargement);

        _web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(6, 19, 13) };
        Controls.Add(_web);
        _chargement.BringToFront();

        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.Q) Quitter();
            else if (e.Control && e.KeyCode == Keys.N) Js("aller('ajout')");
            else if (e.Control && e.KeyCode == Keys.T) Js("aller('talents')");
            else if (e.Control && e.KeyCode == Keys.R) Js("aller('reels')");
            else if (e.KeyCode == Keys.F5) Js("location.reload()");
        };

        FormClosing += (s, e) =>
        {
            SauverPosition();
            if (!_quitter && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                _barre.ShowBalloonTip(2000, "ScoutLink", "L'application reste dans la zone de notification.", ToolTipIcon.Info);
            }
        };
        FormClosed += (_, _) => { _voix.Dispose(); _barre.Visible = false; _barre.Dispose(); };
        Load += async (_, _) => await Ouvrir();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == _messageAfficher)
        {
            Afficher();
            return;
        }
        base.WndProc(ref m);
    }

    private void Afficher()
    {
        Show();
        WindowState = FormWindowState.Normal;
        BringToFront();
        Activate();
    }

    private void Quitter()
    {
        _quitter = true;
        Close();
    }

    private void Js(string script)
    {
        if (_web?.CoreWebView2 == null) return;
        try { _ = _web.ExecuteScriptAsync(script); } catch { }
    }

    private void EmettreJs(string canal, object? donnees)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(() => EmettreJs(canal, donnees)); } catch { } return; }
        if (_web?.CoreWebView2 == null) return;
        try
        {
            _web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { canal, donnees }));
        }
        catch (Exception ex) { Journal.Erreur("Emission WebView2 impossible.", ex); }
    }

    private void ChargerPosition()
    {
        StartPosition = FormStartPosition.CenterScreen;
        if (!File.Exists(CheminPosition)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(CheminPosition));
            var r = doc.RootElement;
            Left = Nombre(r, "left", Left);
            Top = Nombre(r, "top", Top);
            Width = Math.Max(900, Nombre(r, "width", 1280));
            Height = Math.Max(600, Nombre(r, "height", 820));
            StartPosition = FormStartPosition.Manual;
            WindowState = Nombre(r, "state", 0) == 2 ? FormWindowState.Maximized : FormWindowState.Normal;
        }
        catch (Exception ex) { Journal.Erreur("Position de la fenêtre illisible.", ex); }
    }

    private void SauverPosition()
    {
        try
        {
            if (WindowState == FormWindowState.Minimized) return;
            File.WriteAllText(CheminPosition, JsonSerializer.Serialize(new
            {
                left = Left, top = Top, width = Width, height = Height,
                state = WindowState == FormWindowState.Maximized ? 2 : 0
            }));
        }
        catch (Exception ex) { Journal.Erreur("Position de la fenêtre non sauvegardée.", ex); }
    }

    private static int Nombre(JsonElement r, string nom, int def) =>
        r.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : def;

    private async Task Ouvrir()
    {
        try
        {
            string dossier = Path.Combine(Emplacements.Dossier, "WebView2");
            var environnement = await CoreWebView2Environment.CreateAsync(userDataFolder: dossier);
            await _web.EnsureCoreWebView2Async(environnement);
            Journal.Info("WebView2 initialisé.");

            var reglages = _web.CoreWebView2.Settings;
            reglages.AreDefaultContextMenusEnabled = false;
            reglages.IsStatusBarEnabled = false;
            reglages.AreDevToolsEnabled = false;

            // Les liens externes s'ouvrent dans le navigateur du système.
            _web.CoreWebView2.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                try { Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true }); } catch { }
            };

            _web.CoreWebView2.SetVirtualHostNameToFolderMapping(
                Config.HoteVirtuel, _racineWeb, CoreWebView2HostResourceAccessKind.Allow);
            _web.CoreWebView2.WebMessageReceived += MessageRecu;
            _web.CoreWebView2.NavigationCompleted += (_, args) =>
            {
                Journal.Info($"Navigation : succès={args.IsSuccess}, erreur={args.WebErrorStatus}, source={_web.CoreWebView2.Source}");
                _chargement.Visible = false;
                string titre = _web.CoreWebView2.DocumentTitle;
                Text = string.IsNullOrWhiteSpace(titre) || titre == "ScoutLink" ? "ScoutLink" : "ScoutLink — " + titre;
            };

            _web.CoreWebView2.Navigate($"https://{Config.HoteVirtuel}/index.html");

            if (!string.IsNullOrWhiteSpace(Serveur.ErreurChargement))
                MessageBox.Show(Serveur.ErreurChargement, "ScoutLink — données", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            Journal.Erreur("WebView2 indisponible.", ex);
            const string urlWebView2 = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
            var choix = MessageBox.Show(
                "WebView2 n'a pas pu démarrer (" + ex.Message + ").\n\n" +
                "ScoutLink utilise Microsoft Edge WebView2 pour afficher son interface. " +
                "Installez le Runtime WebView2, puis relancez l'application.\n\n" +
                "Voulez-vous ouvrir la page de téléchargement maintenant ?",
                "ScoutLink — WebView2 requis",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (choix == DialogResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo(urlWebView2) { UseShellExecute = true }); } catch { }
            }
            _quitter = true;
            Close();
        }
    }

    private async void MessageRecu(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var r = doc.RootElement;
            int id = r.GetProperty("id").GetInt32();
            string url = r.GetProperty("url").GetString() ?? "/";
            string methode = r.GetProperty("method").GetString() ?? "GET";
            string corps = r.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? "" : "";

            string chemin = url.Split('?')[0];
            if (chemin == "/log")
            {
                Journal.Info("JS : " + corps);
                return;
            }
            Journal.Info($"JS → {methode} {chemin}");
            var requete = new NameValueCollection();
            int position = url.IndexOf('?');
            if (position >= 0)
            {
                foreach (string paire in url[(position + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] morceaux = paire.Split('=', 2);
                    requete.Add(Uri.UnescapeDataString(morceaux[0]), Uri.UnescapeDataString(morceaux.Length > 1 ? morceaux[1] : ""));
                }
            }

            var (code, contenu, _) = await Serveur.Router(methode, chemin, requete, corps);
            _web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                id,
                ok = code >= 200 && code < 300,
                status = code,
                corps = contenu
            }));
        }
        catch (Exception ex)
        {
            Journal.Erreur("Communication WebView2 impossible.", ex);
        }
    }
}
