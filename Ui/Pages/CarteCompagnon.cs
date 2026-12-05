using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using QRCoder;

namespace ScoutLink.Ui.Pages;

/// <summary>
/// Carte « Compagnon mobile » du Mode jeu : démarrage/arrêt explicite du serveur local, QR code, URL, minuteur d'arrêt
/// automatique, compteur de photos et explications (dont l'invite du pare-feu Windows).
/// </summary>
public sealed class CarteCompagnon : Border
{
    private readonly DispatcherTimer _minuteur = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly TextBlock _restant = U.T("", Theme.TailleMd, FontWeights.SemiBold);
    private readonly TextBlock _photos = U.T("", Theme.TailleMd, FontWeights.SemiBold);
    private IReadOnlyList<InterfaceReseau> _interfaces = Array.Empty<InterfaceReseau>();
    private InterfaceReseau? _choix;

    public CarteCompagnon()
    {
        CornerRadius = new CornerRadius(14);
        Loaded += (_, _) => { CompagnonMobile.Changement += SurChangement; _minuteur.Tick += SurTic; _minuteur.Start(); };
        Unloaded += (_, _) => { CompagnonMobile.Changement -= SurChangement; _minuteur.Tick -= SurTic; _minuteur.Stop(); };
        Reconstruire();
    }

    private void SurChangement() => Dispatcher.BeginInvoke(() =>
    {
        bool marche = CompagnonMobile.EnMarche;
        if (marche != _affichageEnMarche) Reconstruire(); else MajCompteurs();
    });

    private void SurTic(object? s, EventArgs e)
    {
        if (CompagnonMobile.EnMarche != _affichageEnMarche) { Reconstruire(); return; }
        MajCompteurs();
    }

    private bool _affichageEnMarche;

    private void MajCompteurs()
    {
        var s = CompagnonMobile.Serveur;
        if (s is not { EnMarche: true }) return;
        var t = s.TempsRestant;
        _restant.Text = L.F("Arrêt automatique dans {0:00}:{1:00}", (int)t.TotalMinutes, t.Seconds);
        _photos.Text = s.PhotosRecues == 0 ? L.T("Aucune photo reçue") : s.PhotosRecues == 1 ? L.T("1 photo reçue") : L.F("{0} photos reçues", s.PhotosRecues);
    }

    private void Reconstruire()
    {
        var serveur = CompagnonMobile.Serveur;
        _affichageEnMarche = serveur is { EnMarche: true };
        var contenu = U.Pile(14,
            U.Ligne(10, U.Icone(Ic.Camera, 20, "Accent"), U.Section(L.T("Compagnon mobile (console, mobile)"))),
            U.Sous(L.T("Photographiez l'écran de stats avec votre téléphone : la photo est envoyée à ScoutLink sur votre réseau local (Wi-Fi), lue par l'OCR du PC, puis ajoutée comme une image importée.")),
            U.T(L.T("À utiliser uniquement sur un réseau privé de confiance (domicile)."), Theme.TailleSm, FontWeights.SemiBold, "Attention"),
            _affichageEnMarche ? Actif(serveur!) : Inactif(),
            Explications());
        var carte = U.Carte(contenu, 20);
        Child = carte;
    }

    private UIElement Inactif()
    {
        _interfaces = CompagnonMobile.Interfaces();
        if (_choix == null || !_interfaces.Any(i => i.Adresse.Equals(_choix.Adresse))) _choix = _interfaces.Count > 0 ? _interfaces[0] : null;
        if (_interfaces.Count == 0)
            return U.T(L.T("Aucun réseau local privé détecté. Connectez le PC au même Wi-Fi ou au même réseau que le téléphone, puis revenez ici."), Theme.TailleSm, null, "Attention");

        var liste = U.Liste(_interfaces.Select(i => new U.Choix(i.Adresse.ToString(), i.ToString())), _choix!.Adresse.ToString(),
            v => _choix = _interfaces.First(i => i.Adresse.ToString() == v), 330);
        return U.Pile(10,
            _interfaces.Count > 1 ? U.Etiquette(L.T("Réseau à utiliser"), liste) : U.Sous(L.F("Réseau : {0}", _choix)),
            U.Ligne(10,
                U.Bouton(L.T("Démarrer le compagnon"), Demarrer, "BoutonPrimaire", Ic.Lien),
                U.Pastille(L.T("Désactivé"), "Texte2")),
            U.Sous(L.T("Le serveur n'est jamais lancé automatiquement : il écoute uniquement sur l'adresse choisie, avec un lien secret renouvelé à chaque démarrage.")));
    }

    private Grid Actif(ServeurCompagnon s)
    {
        string url = s.Url;
        MajCompteurs();
        var champ = U.Champ(L.T("Adresse du compagnon"), url, 360);
        champ.IsReadOnly = true;
        var qr = new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(10), Padding = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Left,
            Child = new Image { Source = CodeQr(url), Width = 240, Height = 240, Stretch = Stretch.Uniform, SnapsToDevicePixels = true }
        };
        System.Windows.Automation.AutomationProperties.SetName(qr, L.T("QR code à scanner avec le téléphone"));
        var droite = U.Pile(10,
            U.Pastille(L.T("Actif"), "Accent", Ic.Valider).Gauche(),
            U.Sous(L.T("Scannez le QR code avec l'appareil photo du téléphone (connecté au même Wi-Fi), ou saisissez l'adresse :")),
            champ,
            U.Ligne(10,
                U.Bouton(L.T("Copier l'adresse"), () =>
                {
                    // Le presse-papiers peut être verrouillé un instant par une autre application.
                    try { Clipboard.SetText(url); Notif.Info(L.T("Adresse copiée.")); }
                    catch (System.Runtime.InteropServices.COMException ex) { Journal.Erreur("Presse-papiers occupé", ex); Notif.Erreur(L.T("Presse-papiers occupé : réessayez.")); }
                }, "", Ic.Lien),
                U.Bouton(L.T("Arrêter"), () => { CompagnonMobile.Arreter(); Reconstruire(); }, "BoutonFantome", Ic.Fermer)),
            _restant, _photos);
        return U.Grille("Auto,*", 20, qr, droite.Col(1));
    }

    private static StackPanel Explications() => U.Pile(8,
        U.Grille("*,*,*", 14,
            Etape("1", L.T("Démarrez"), L.T("Cliquez sur « Démarrer le compagnon » et laissez la fenêtre ouverte.")),
            Etape("2", L.T("Scannez"), L.T("Ouvrez l'appareil photo du téléphone sur le QR code, puis touchez le lien.")),
            Etape("3", L.T("Photographiez"), L.T("Prenez l'écran de stats en photo et envoyez : les stats s'affichent ici et sur le téléphone."))),
        U.T(L.T("Pare-feu Windows : à la première utilisation, Windows peut demander d'autoriser ScoutLink. Cochez « Réseaux privés » uniquement (décochez « Réseaux publics »), puis « Autoriser l'accès ». ScoutLink ne modifie jamais le pare-feu lui-même. Seuls les appareils du même sous-réseau sont acceptés. Le compagnon s'arrête seul après 15 minutes sans activité, au plus tard 60 minutes après le démarrage, et à la fermeture de l'application ; seules les photos JPEG et PNG (15 Mo maximum) sont acceptées."),
            Theme.TailleSm, null, "Texte2"));

    private static Grid Etape(string n, string titre, string texte) => U.Grille("Auto,*", 10,
        U.Nombre(n, Theme.Taille2Xl, "Accent"), U.Pile(2, U.T(titre, Theme.TailleMd, FontWeights.SemiBold), U.T(texte, Theme.TailleSm, null, "Texte2")));

    private void Demarrer()
    {
        if (_choix == null) return;
        try
        {
            CompagnonMobile.Demarrer(_choix);
            Reconstruire();
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ArgumentException)
        {
            Journal.Erreur("Démarrage du compagnon mobile", ex);
            Notif.Erreur(L.F("Impossible de démarrer le compagnon : {0}", ex.Message));
        }
    }

    /// <summary>QR code net : noir sur fond blanc quel que soit le thème, rendu vectoriel (modules nets à toute taille).</summary>
    public static ImageSource CodeQr(string texte)
    {
        using var gen = new QRCodeGenerator();
        using var donnees = gen.CreateQrCode(texte, QRCodeGenerator.ECCLevel.M);
        var matrice = donnees.ModuleMatrix; // contient déjà la zone de silence
        int n = matrice.Count;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    if (matrice[y][x])
                    {
                        ctx.BeginFigure(new Point(x, y), true, true);
                        ctx.LineTo(new Point(x + 1, y), false, false);
                        ctx.LineTo(new Point(x + 1, y + 1), false, false);
                        ctx.LineTo(new Point(x, y + 1), false, false);
                    }
        geo.Freeze();
        var groupe = new DrawingGroup();
        groupe.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, n, n))));
        groupe.Children.Add(new GeometryDrawing(Brushes.Black, null, geo));
        RenderOptions.SetEdgeMode(groupe, EdgeMode.Aliased);
        groupe.Freeze();
        var img = new DrawingImage(groupe);
        img.Freeze();
        return img;
    }
}
