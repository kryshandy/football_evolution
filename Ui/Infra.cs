using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ScoutLink.Ui;

/// <summary>Une page de l'application : construite en C#, chargée à l'affichage.</summary>
public abstract class PageBase : Border
{
    public abstract string Titre { get; }
    public virtual string SousTitre => "";
    /// <summary>Clé de navigation (pour surligner l'entrée du menu).</summary>
    public abstract string Cle { get; }

    /// <summary>Construit le contenu (peut être asynchrone : données SQLite, réseau…).</summary>
    public abstract Task ChargerAsync();

    protected static FenetrePrincipale Shell => FenetrePrincipale.Instance!;

    protected void Contenu(UIElement e, bool defilant = true)
    {
        var interieur = new Border { Padding = new Thickness(28, 20, 28, 32), Child = e, MaxWidth = 1680 };
        Child = defilant ? U.Defilant(interieur) : interieur;
    }

    protected void Chargement(string? message = null) =>
        Contenu(U.Pile(12, new ProgressBar { IsIndeterminate = true, Width = 220 }.Centre(), U.Sous(message ?? L.T("Chargement…")).Centre()).Marge(0, 120, 0, 0));
}

/// <summary>Notifications non bloquantes (coin bas-droit), annoncées aux lecteurs d'écran.</summary>
public static class Notif
{
    internal static Panel? Zone { get; set; }

    public static void Info(string message, string? action = null, Action? surAction = null) => Afficher(message, "Accent", Ic.Valider, action, surAction);
    public static void Erreur(string message) => Afficher(message, "Danger", Ic.Alerte, null, null, 9);
    public static void Attention(string message) => Afficher(message, "Attention", Ic.Info, null, null, 7);

    public static void Afficher(string message, string cle, string icone, string? action, Action? surAction, int secondes = 5)
    {
        var d = Application.Current?.Dispatcher;
        if (d == null) return;
        if (!d.CheckAccess()) { d.BeginInvoke(() => Afficher(message, cle, icone, action, surAction, secondes)); return; }
        if (Zone == null) return;

        var carte = new Border
        {
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1, 1, 1, 1), Padding = new Thickness(14, 10, 8, 10),
            Margin = new Thickness(0, 8, 0, 0), MaxWidth = 460, Opacity = 0,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.35 }
        };
        carte.SetResourceReference(Border.BackgroundProperty, "Surface2");
        carte.SetResourceReference(Border.BorderBrushProperty, cle);
        var texte = U.T(message, Theme.TailleMd);
        texte.MaxWidth = 340;
        void Fermer()
        {
            var anim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(Anim.Duree(160)));
            anim.Completed += (_, _) => Zone?.Children.Remove(carte);
            carte.BeginAnimation(UIElement.OpacityProperty, anim);
        }
        // Tous les enfants sont créés avant la grille : un UIElementCollection n'accepte pas
        // qu'on remplace un emplacement occupé (Children[i] = …), il faut le construire d'emblée.
        UIElement bouton = action != null && surAction != null
            ? U.Bouton(action, () => { Fermer(); surAction(); }, "BoutonFantome").Marge(8, 0, 0, 0)
            : new Border();
        var ligne = U.Grille("Auto,*,Auto,Auto", 0, U.Icone(icone, 16, cle).Marge(0, 0, 10, 0), texte, bouton,
            U.BoutonIcone(Ic.Fermer, L.T("Fermer la notification"), Fermer));
        carte.Child = ligne;
        AutomationProperties.SetLiveSetting(carte, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(carte, message);
        Zone.Children.Add(carte);
        while (Zone.Children.Count > 4) Zone.Children.RemoveAt(0);
        carte.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(Anim.Duree(180))));
        var minuteur = new DispatcherTimer { Interval = TimeSpan.FromSeconds(message.Length > 90 ? secondes + 4 : secondes) };
        minuteur.Tick += (_, _) => { minuteur.Stop(); if (!carte.IsMouseOver) Fermer(); else minuteur.Start(); };
        minuteur.Start();
    }
}

/// <summary>Lance une tâche depuis un gestionnaire d'événement : toute erreur est journalisée et affichée.</summary>
public static class Tache
{
    public static async void Lancer(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Journal.Erreur("Action en arrière-plan", ex);
            Notif.Erreur(ex.Message);
        }
    }
}

/// <summary>Animations sobres, désactivées si Windows demande de réduire les animations.</summary>
public static class Anim
{
    public static bool Reduites => !SystemParameters.ClientAreaAnimation;
    public static double Duree(double ms) => Reduites ? 1 : ms;

    public static void Apparition(FrameworkElement e)
    {
        if (Reduites) return;
        e.Opacity = 0;
        var t = new TranslateTransform(0, 8);
        e.RenderTransform = t;
        var d = TimeSpan.FromMilliseconds(180);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, d) { EasingFunction = ease });
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, d) { EasingFunction = ease });
    }
}

/// <summary>Dialogues modaux intégrés à la fenêtre (Échap ferme, focus piégé, voile).</summary>
public static class Dialogue
{
    internal static Grid? Couche { get; set; }

    public static Task<bool> Confirmer(string titre, string message, string? ok = null, bool danger = false)
    {
        ok ??= L.T("Confirmer");
        var tcs = new TaskCompletionSource<bool>();
        Ouvrir(titre, U.T(message, Theme.TailleMd, null, "Texte2"), new[]
        {
            (ok, danger ? "BoutonDanger" : "BoutonPrimaire", (Func<bool>)(() => { tcs.TrySetResult(true); return true; })),
            (L.T("Annuler"), "", () => { tcs.TrySetResult(false); return true; })
        }, () => tcs.TrySetResult(false));
        return tcs.Task;
    }

    public static Task<string?> Saisir(string titre, string libelle, string valeur = "", string? ok = null)
    {
        ok ??= L.T("Enregistrer");
        var tcs = new TaskCompletionSource<string?>();
        var champ = U.Champ(libelle, valeur);
        Ouvrir(titre, U.Etiquette(libelle, champ), new[]
        {
            (ok, "BoutonPrimaire", (Func<bool>)(() => { tcs.TrySetResult(champ.Text.Trim()); return true; })),
            (L.T("Annuler"), "", () => { tcs.TrySetResult(null); return true; })
        }, () => tcs.TrySetResult(null), champ);
        return tcs.Task;
    }

    /// <summary>Ouvre un dialogue. Chaque bouton retourne true pour fermer.</summary>
    public static Action Ouvrir(string titre, UIElement corps, (string Texte, string Style, Func<bool> Action)[] boutons, Action? surAnnulation = null, IInputElement? focus = null, double largeur = 520)
    {
        if (Couche == null) return () => { };
        var precedent = Keyboard.FocusedElement;
        var voile = new Grid();
        voile.SetResourceReference(Panel.BackgroundProperty, "Voile");
        var pied = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        bool ferme = false;
        void Fermer()
        {
            if (ferme) return;
            ferme = true;
            Couche!.Children.Remove(voile);
            if (Couche.Children.Count == 0) Couche.Visibility = Visibility.Collapsed;
            (precedent as UIElement)?.Focus();
        }
        foreach (var (texte, style, action) in boutons)
        {
            var b = U.Bouton(texte, null, style).Marge(10, 0, 0, 0);
            b.Click += (_, _) => { if (action()) Fermer(); };
            if (style == "BoutonPrimaire") b.IsDefault = true;
            pied.Children.Add(b);
        }
        var carte = U.Carte(U.Pile(0, U.Titre(titre, Theme.TailleXl).Marge(0, 0, 0, 14), corps, pied), 26);
        carte.Width = largeur;
        carte.MaxHeight = 760;
        carte.VerticalAlignment = VerticalAlignment.Center;
        carte.HorizontalAlignment = HorizontalAlignment.Center;
        carte.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Opacity = 0.45 };
        voile.Children.Add(carte);
        voile.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == voile) { surAnnulation?.Invoke(); Fermer(); } };
        voile.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; surAnnulation?.Invoke(); Fermer(); } };
        KeyboardNavigation.SetTabNavigation(voile, KeyboardNavigationMode.Cycle);
        AutomationProperties.SetName(carte, titre);
        Couche.Children.Add(voile);
        Couche.Visibility = Visibility.Visible;
        Anim.Apparition(carte);
        voile.Dispatcher.BeginInvoke(() =>
        {
            if (focus != null) Keyboard.Focus(focus);
            else carte.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }, DispatcherPriority.Input);
        return Fermer;
    }
}
