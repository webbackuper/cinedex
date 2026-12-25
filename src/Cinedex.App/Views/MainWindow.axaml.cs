using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Cinedex.App.Services;
using Cinedex.App.ViewModels;
using Cinedex.Core.Metadata;
using Cinedex.Core.Localization;

namespace Cinedex.App.Views;

public sealed partial class MainWindow : Window, IDialogs, IApiLimitPrompt
{
    private string? _dataRoot;
    private WindowState _beforeFullScreen = WindowState.Maximized;
    private readonly IdleMonitor _idle = new();
    private readonly Avalonia.Threading.DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly Avalonia.Threading.DispatcherTimer _backupTimer = new() { Interval = TimeSpan.FromMinutes(15) };

    /// <summary>
    /// Coffret : les raccourcis de ce qu'il n'offre pas (import, TMDb, suppression, réglages…) sont retirés, comme
    /// leurs boutons sont masqués. Vu, favori, note, lecture, recherche et affichage restent.
    /// </summary>
    private void RemoveGiftShortcuts(MainWindowViewModel vm)
    {
        var gated = new HashSet<System.Windows.Input.ICommand>
        {
            vm.AddFromTmdbCommand, vm.LinkToTmdbCommand, vm.UpdateAllFromTmdbCommand, vm.ImportFolderCommand,
            vm.DeleteCommand, vm.MergeSelectionCommand, vm.RefreshTechnicalCommand, vm.OpenSettingsCommand,
            vm.ManageCatalogsCommand, vm.BulkEditCommand, vm.ClearDetailCommand, vm.RenameFilesCommand,
            vm.ExportGiftCommand,
        };
        foreach (var binding in KeyBindings.Where(k => k.Command is not null && gated.Contains(k.Command)).ToList())
        {
            KeyBindings.Remove(binding);
        }
    }

    public MainWindow()
    {
        InitializeComponent();
        KeyBindings.Add(new KeyBinding
        {
            Gesture = new KeyGesture(Key.F11),
            Command = new CommunityToolkit.Mvvm.Input.RelayCommand(ToggleFullScreen),
        });
        KeyBindings.Add(new KeyBinding
        {
            Gesture = new KeyGesture(Key.F, KeyModifiers.Control),
            Command = new CommunityToolkit.Mvvm.Input.RelayCommand(() => SearchBox.Focus()),
        });
        KeyBindings.Add(new KeyBinding
        {
            Gesture = new KeyGesture(Key.A, KeyModifiers.Alt),
            Command = new CommunityToolkit.Mvvm.Input.RelayCommand(() =>
            {
                AddButton.Flyout?.ShowAt(AddButton);
                NewTitleBox.Focus();
            }),
        });

        AddHandler(KeyDownEvent, OnUndoKey, RoutingStrategies.Bubble);

        // Économiseur d'écran : toute action au clavier ou à la souris dans la fenêtre remet l'inactivité à zéro,
        // y compris quand un contrôle a déjà traité l'événement.
        AddHandler(KeyDownEvent, (_, _) => _idle.Touch(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, (_, _) => _idle.Touch(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => _idle.Touch(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerWheelChangedEvent, (_, _) => _idle.Touch(), RoutingStrategies.Tunnel, handledEventsToo: true);
        Activated += (_, _) => _idle.Touch();
        _idleTimer.Tick += (_, _) => StartScreenSaverIfIdle();
        Opened += (_, _) => _idleTimer.Start();
        Closed += (_, _) => _idleTimer.Stop();

        // Sauvegarde planifiée : vérifiée à l'ouverture, puis toutes les 15 minutes.
        _backupTimer.Tick += async (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm)
            {
                await vm.RunScheduledBackupAsync(atStartup: false);
            }
        };
        Opened += async (_, _) =>
        {
            _backupTimer.Start();
            if (DataContext is MainWindowViewModel vm)
            {
                await vm.RunScheduledBackupAsync(atStartup: true);
            }
        };
        Closed += (_, _) => _backupTimer.Stop();

        // Largeur de la fiche : appliquée depuis le catalogue, et bornée pour laisser au moins 380 px à la liste.
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm)
            {
                if (vm.IsGift)
                {
                    RemoveGiftShortcuts(vm);
                }

                ApplyDetailWidth(vm.DetailWidth);
                // Un autre catalogue : ce que la largeur avait replié pour le précédent ne le concerne pas.
                _detailCollapsedByWidth = false;
                _bannerRailByWidth = false;
                ApplyBanner(vm.SideBar.IsRail);
                AdaptToWidth(double.PositiveInfinity, Bounds.Width);
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName is nameof(MainWindowViewModel.DetailWidth) or nameof(MainWindowViewModel.DetailCollapsed))
                    {
                        ApplyDetailWidth(vm.DetailWidth);
                    }
                    else if (e.PropertyName == nameof(MainWindowViewModel.PeopleBrowser) && vm.IsPeopleView)
                    {
                        Avalonia.Threading.Dispatcher.UIThread.Post(() => PeopleQueryBox.Focus());
                    }
                };
                vm.SideBar.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(SideBarViewModel.IsRail))
                    {
                        ApplyBanner(vm.SideBar.IsRail);
                    }
                };
            }
        };
        SizeChanged += (_, e) =>
        {
            // À l'ouverture la taille précédente est nulle : une fenêtre qui naît étroite a bien franchi le seuil.
            AdaptToWidth(e.PreviousSize.Width <= 0 ? double.PositiveInfinity : e.PreviousSize.Width, e.NewSize.Width);
            LimitDetailWidth();
        };
        PosterGrid.SizeChanged += (_, e) => FitPosters(e.NewSize.Width);
    }

    // Affiche de base : carte de 172 × 300 px, image de 156 × 234 px (rapport 2:3), 8 px entre les cartes.
    private const double PosterMinWidth = 172;
    private const double PosterMinHeight = 300;
    private const double PosterImageMinHeight = 234;
    private const double PosterSpacing = 8;

    private Avalonia.Layout.UniformGridLayout PosterLayout => (Avalonia.Layout.UniformGridLayout)PosterGrid.Layout!;

    /// <summary>
    /// Autant de colonnes que la largeur en permet avec des cartes d'au moins 172 px, puis les cartes s'élargissent
    /// pour remplir la rangée ; l'image garde son rapport 2:3, donc la carte grandit aussi en hauteur.
    /// </summary>
    private void FitPosters(double width)
    {
        if (width <= 0)
        {
            return;
        }

        var columns = Math.Max(1, (int)((width + PosterSpacing) / (PosterMinWidth + PosterSpacing)));
        // Un demi-pixel de marge : la grille doit retrouver exactement le même nombre de colonnes.
        var cardWidth = Math.Floor((width - (PosterSpacing * (columns - 1))) / columns) - 0.5;
        cardWidth = Math.Max(PosterMinWidth, cardWidth);
        var extra = (cardWidth - PosterMinWidth) * 1.5;
        if (Math.Abs(cardWidth - PosterLayout.MinItemWidth) < 0.1)
        {
            return;
        }

        PosterGrid.Resources["PosterCardWidth"] = cardWidth;
        PosterGrid.Resources["PosterImageHeight"] = PosterImageMinHeight + extra;
        PosterLayout.MinItemWidth = cardWidth;
        PosterLayout.MinItemHeight = PosterMinHeight + extra;
    }

    /// <summary>Colonne de la fiche dans la grille principale (la dernière).</summary>
    private ColumnDefinition DetailColumn => MainGrid.ColumnDefinitions[^1];

    private void ApplyDetailWidth(double width)
    {
        var collapsed = (DataContext as MainWindowViewModel)?.DetailCollapsed == true;
        // Repliée, la colonne descend à la bande : la poignée doit donc pouvoir aller jusque-là.
        DetailColumn.MinWidth = MainWindowViewModel.CollapsedDetailWidth;
        DetailColumn.Width = new GridLength(collapsed ? MainWindowViewModel.CollapsedDetailWidth : width);
        LimitDetailWidth();
    }

    /// <summary>Largeur du bandeau gauche : déplié, ou réduit à ses icônes.</summary>
    private const double BannerWidth = 232;

    private const double BannerRailWidth = 64;

    /// <summary>Sous cette largeur de fenêtre, la fiche de droite se replie d'elle-même.</summary>
    private const double NarrowForDetail = 1150;

    /// <summary>Sous cette largeur, le bandeau passe en colonne d'icônes.</summary>
    private const double NarrowForBanner = 1000;

    private bool _detailCollapsedByWidth;

    private bool _bannerRailByWidth;

    private void ApplyBanner(bool rail)
    {
        MainGrid.ColumnDefinitions[0].Width = new GridLength(rail ? BannerRailWidth : BannerWidth);
        Banner.Classes.Set("rail", rail);
        LimitDetailWidth();
    }

    /// <summary>
    /// Adapte la fenêtre quand sa largeur franchit un seuil, et seulement à ce moment : entre deux
    /// franchissements, ce que l'utilisateur ouvre ou replie à la main (F8, F9) reste comme il l'a mis. Ce
    /// que la largeur a replié se rouvre quand la place revient ; ce que l'utilisateur avait replié lui-même
    /// reste replié.
    /// </summary>
    private void AdaptToWidth(double previous, double current)
    {
        if (DataContext is not MainWindowViewModel vm || current <= 0)
        {
            return;
        }

        if (previous >= NarrowForDetail && current < NarrowForDetail && !vm.DetailCollapsed)
        {
            _detailCollapsedByWidth = true;
            vm.CollapseDetailForWidth(true);
        }
        else if (previous < NarrowForDetail && current >= NarrowForDetail && _detailCollapsedByWidth)
        {
            _detailCollapsedByWidth = false;
            if (vm.DetailCollapsed)
            {
                vm.CollapseDetailForWidth(false);
            }
        }

        if (previous >= NarrowForBanner && current < NarrowForBanner && !vm.SideBar.IsRail)
        {
            _bannerRailByWidth = true;
            vm.SideBar.IsRail = true;
        }
        else if (previous < NarrowForBanner && current >= NarrowForBanner && _bannerRailByWidth)
        {
            _bannerRailByWidth = false;
            vm.SideBar.IsRail = false;
        }
    }

    /// <summary>La fiche ne peut pas manger la liste : barre latérale, 380 px de liste et poignée restent visibles.</summary>
    private void LimitDetailWidth()
    {
        var banner = (DataContext as MainWindowViewModel)?.SideBar.IsRail == true ? BannerRailWidth : BannerWidth;
        var room = Bounds.Width - banner - 380 - 8;
        DetailColumn.MaxWidth = room > 0 ? Math.Clamp(room, MainWindowViewModel.MinDetailWidth, MainWindowViewModel.MaxDetailWidth) : MainWindowViewModel.MaxDetailWidth;
    }

    /// <summary>
    /// Fin du glissement : tirée vers la droite au-delà du seuil, la fiche se replie contre le bord ; sinon elle
    /// garde sa nouvelle largeur, jamais en dessous de sa taille lisible.
    /// </summary>
    private void OnDetailSplitterDragCompleted(object? sender, Avalonia.Input.VectorEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        var width = Math.Round(DetailColumn.ActualWidth);
        if (width < MainWindowViewModel.CollapseThreshold)
        {
            vm.DetailCollapsed = true;
            ApplyDetailWidth(vm.DetailWidth);
            return;
        }

        vm.DetailCollapsed = false;
        vm.DetailWidth = Math.Max(width, MainWindowViewModel.MinDetailWidth);
        ApplyDetailWidth(vm.DetailWidth);
    }

    /// <summary>Double-clic sur la poignée : la fiche repliée se rouvre, sinon elle revient à sa largeur par défaut.</summary>
    private void OnDetailSplitterDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        if (vm.DetailCollapsed)
        {
            vm.DetailCollapsed = false;
            return;
        }

        vm.DetailWidth = MainWindowViewModel.DefaultDetailWidth;
        ApplyDetailWidth(vm.DetailWidth);
    }

    /// <summary>Lance le diaporama des affiches si la fenêtre est active et inactive depuis la durée réglée.</summary>
    private void StartScreenSaverIfIdle()
    {
        if (DataContext is not MainWindowViewModel vm || !_idle.ShouldStart(vm.ScreenSaver, IsActive))
        {
            return;
        }

        if (vm.CreateScreenSaver() is not { } slideshow)
        {
            _idle.Touch(); // Aucune affiche : on réessaiera après une nouvelle période d'inactivité.
            return;
        }

        _idle.IsShowing = true;
        var saver = new ScreenSaverWindow { DataContext = slideshow };
        saver.Closed += (_, _) =>
        {
            _idle.IsShowing = false;
            _idle.Touch();
            Activate();
        };
        saver.Show(this);
    }

    /// <summary>
    /// Taille au lancement selon les réglages : agrandie à l'écran (par défaut), plein écran, ou comme à la dernière
    /// fermeture si cette position est encore sur un écran branché. À appeler avant l'affichage de la fenêtre.
    /// </summary>
    public void ApplyStartupPlacement(string dataRoot)
    {
        _dataRoot = dataRoot;
        var placement = WindowPlacement.Load(dataRoot);
        switch (placement.Mode)
        {
            case StartupWindowMode.FullScreen:
                WindowState = WindowState.FullScreen;
                break;
            case StartupWindowMode.LastSize when placement is { Width: > 0, Height: > 0, X: { } x, Y: { } y }:
                WindowStartupLocation = WindowStartupLocation.Manual;
                Width = Math.Max(MinWidth, placement.Width.Value);
                Height = Math.Max(MinHeight, placement.Height.Value);
                Position = new PixelPoint(x, y);
                Opened += (_, _) =>
                {
                    // Écran débranché depuis : on revient au centre de l'écran principal.
                    if (Screens.All.All(s => !s.WorkingArea.Contains(new PixelPoint(x + 40, y + 20))) && Screens.Primary is { } screen)
                    {
                        Position = new PixelPoint(
                            screen.WorkingArea.X + Math.Max(0, (screen.WorkingArea.Width - (int)(Width * screen.Scaling)) / 2),
                            screen.WorkingArea.Y + Math.Max(0, (screen.WorkingArea.Height - (int)(Height * screen.Scaling)) / 2));
                    }
                };
                WindowState = placement.WasMaximized ? WindowState.Maximized : WindowState.Normal;
                break;
            default:
                WindowState = WindowState.Maximized;
                break;
        }

        Closing += (_, _) => RememberPlacement();
    }

    private void RememberPlacement()
    {
        if (_dataRoot is null)
        {
            return;
        }

        var previous = WindowPlacement.Load(_dataRoot);
        var normal = WindowState == WindowState.Normal;
        (previous with
        {
            WasMaximized = WindowState != WindowState.Normal,
            X = normal ? Position.X : previous.X,
            Y = normal ? Position.Y : previous.Y,
            Width = normal ? Width : previous.Width,
            Height = normal ? Height : previous.Height,
        }).Save(_dataRoot);
    }

    /// <summary>F11 : plein écran, puis retour à l'état précédent.</summary>
    private void ToggleFullScreen()
    {
        if (WindowState == WindowState.FullScreen)
        {
            WindowState = _beforeFullScreen;
        }
        else
        {
            _beforeFullScreen = WindowState;
            WindowState = WindowState.FullScreen;
        }
    }

    public async Task<bool> EditTitleAsync(TitleEditorViewModel editor)
    {
        var window = new TitleEditorWindow { DataContext = editor };
        return await window.ShowDialog<bool>(this);
    }

    public Task<bool> ConfirmAsync(string title, string message) => MessageWindow.ShowAsync(this, title, message, confirm: true);

    public Task InformAsync(string title, string message) => MessageWindow.ShowAsync(this, title, message, confirm: false);

    public Task<int> ChooseAsync(string title, string message, params string[] answers) =>
        MessageWindow.ChooseAsync(this, title, message, answers);

    public Task<MetadataSearchResult?> SearchMetadataAsync(MetadataSearchViewModel search)
    {
        AddButton.Flyout?.Hide();
        return new MetadataSearchWindow { DataContext = search }.ShowDialog<MetadataSearchResult?>(this);
    }

    public Task<bool> EditSettingsAsync(SettingsViewModel settings) =>
        new SettingsWindow { DataContext = settings }.ShowDialog<bool>(this);

    public Task<bool> RuleSearchAsync(RuleSearchViewModel search) =>
        new RuleSearchWindow { DataContext = search }.ShowDialog<bool>(this);

    public Task<bool> BulkEditAsync(BulkEditViewModel edit) =>
        new BulkEditWindow { DataContext = edit }.ShowDialog<bool>(this);

    public Task<bool> ImportFolderAsync(ImportFolderViewModel import) =>
        new ImportFolderWindow { DataContext = import }.ShowDialog<bool>(this);

    public Task ManageCatalogsAsync(CatalogsViewModel catalogs) =>
        new CatalogsWindow { DataContext = catalogs }.ShowDialog(this);

    /// <summary>Limite d'API atteinte pendant un import : continuer sans elle ou interrompre.</summary>
    public Task<bool> ContinueWithoutAsync(ExternalApi api, string reason, string consequence)
    {
        var name = api switch
        {
            ExternalApi.Tmdb => "TMDb",
            ExternalApi.Omdb => "OMDb",
            _ => "le fichier des notes IMDb",
        };
        return Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => MessageWindow.ShowAsync(
            this,
            Tr.F("Limite atteinte : {0}", name),
            Tr.F("{0}\n\nSi vous continuez sans {1} : {2}", reason, name, consequence),
            confirm: true,
            okLabel: Tr.F("Continuer sans {0}", name),
            cancelLabel: "Interrompre"));
    }

    public Task<bool> ShowSeriesAsync(SeriesViewModel series) =>
        new SeriesWindow { DataContext = series }.ShowDialog<bool>(this);

    public Task<bool> ShowPersonAsync(PersonViewModel person) =>
        new PersonWindow { DataContext = person }.ShowDialog<bool>(this);

    private HelpWindow? _help;

    public void ShowHelp(HelpViewModel help)
    {
        if (_help is { IsVisible: true })
        {
            _help.Activate();
            return;
        }

        _help = new HelpWindow { DataContext = help };
        _help.Closed += (_, _) => _help = null;
        _help.Show(this);
    }

    public Task<bool> ShowMatchReviewAsync(MatchReviewViewModel review) =>
        new MatchReviewWindow { DataContext = review }.ShowDialog<bool>(this);

    public Task ShowJellyfinSyncAsync(JellyfinSyncViewModel sync) =>
        new JellyfinSyncWindow { DataContext = sync }.ShowDialog(this);

    public Task<bool> ShowLetterboxdImportAsync(LetterboxdImportViewModel import) =>
        new LetterboxdImportWindow { DataContext = import }.ShowDialog<bool>(this);

    public Task<bool> ShowIntegrityCheckAsync(IntegrityCheckViewModel check) =>
        new IntegrityCheckWindow { DataContext = check }.ShowDialog<bool>(this);

    public Task<bool> ShowReplacementReportAsync(ReplacementReportViewModel report) =>
        new ReplacementReportWindow { DataContext = report }.ShowDialog<bool>(this);

    public Task<bool> ShowSeriesTrackingAsync(SeriesTrackingViewModel tracking) =>
        new SeriesTrackingWindow { DataContext = tracking }.ShowDialog<bool>(this);

    public Task<bool> ShowCollectionsAsync(CollectionsViewModel collections) =>
        new CollectionsWindow { DataContext = collections }.ShowDialog<bool>(this);

    public Task ShowWebShowcaseAsync(WebShowcaseViewModel showcase) =>
        new WebShowcaseWindow { DataContext = showcase }.ShowDialog(this);

    /// <summary>
    /// Clic sur un filtre de la bibliothèque : la liste des titres revient, même si le filtre était déjà choisi,
    /// qu'on vienne de la galerie des personnes ou d'un disque.
    /// </summary>
    private void OnLibraryTapped(object? sender, TappedEventArgs e) => (DataContext as MainWindowViewModel)?.LeaveSideViews();

    /// <summary>Double-clic sur une personne de la galerie : sa fiche complète, comme avant.</summary>
    private void OnPersonDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && sender is Control { DataContext: Cinedex.Core.People.PersonSummary person })
        {
            vm.OpenBrowsedPersonCommand.Execute(person);
        }
    }

    private void OnOpenPersonTmdb(object? sender, RoutedEventArgs e) => WebLinks.Open((DataContext as MainWindowViewModel)?.PersonPage?.TmdbUrl);

    private void OnOpenPersonImdb(object? sender, RoutedEventArgs e) => WebLinks.Open((DataContext as MainWindowViewModel)?.PersonPage?.ImdbUrl);

    /// <summary>Clic sur une affiche : sélection (Ctrl pour ajouter ou retirer, Maj pour une plage).</summary>
    /// <summary>
    /// Clic droit dans la liste ou les affiches : le film visé entre dans la sélection s'il n'y était pas,
    /// pour que le menu agisse sur ce que l'utilisateur désigne. Un clic droit sur une sélection existante
    /// la laisse telle quelle, afin de garder le lot.
    /// </summary>
    private void OnTitlesContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || e.Source is not Visual source)
        {
            return;
        }

        var title = source.GetSelfAndVisualAncestors()
            .OfType<Control>()
            .Select(c => c.DataContext)
            .OfType<Cinedex.Core.Titles.TitleSummary>()
            .FirstOrDefault();
        if (title is not null && !vm.IsSelected(title.Id))
        {
            vm.SelectInGrid(vm.Titles.IndexOf(title), toggle: false, extend: false);
        }

        // Le menu « Voir aussi » liste le réalisateur et les acteurs : ils doivent être chargés à son ouverture.
        vm.Record.EnsureLoaded();
    }

    /// <summary>Presse-papiers de la fenêtre : absent sur certaines plates-formes, d'où le résultat renvoyé.</summary>
    public async Task<bool> CopyTextAsync(string text)
    {
        if (Clipboard is not { } clipboard)
        {
            return false;
        }

        await clipboard.SetTextAsync(text);
        return true;
    }

    private void OnPosterPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || sender is not Control { DataContext: Cinedex.Core.Titles.TitleSummary title } ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var toggle = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        vm.SelectInGrid(vm.Titles.IndexOf(title), toggle, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        PosterScroll.Focus();
    }

    /// <summary>
    /// Clavier dans la grille d'affiches : flèches (Maj pour étendre), Début, Fin, pages, Entrée pour ouvrir la fiche,
    /// Suppr pour supprimer, Ctrl+A pour tout sélectionner.
    /// </summary>
    /// <summary>
    /// Ctrl+Z annule la dernière opération en masse, sauf dans un champ de saisie : là, c'est l'annulation de la
    /// frappe, même quand il n'y a plus rien à y défaire. Un raccourci de fenêtre (KeyBinding) recevait la touche
    /// dès que la zone de recherche n'avait rien à annuler, et ouvrait la confirmation au milieu d'une saisie.
    /// </summary>
    private void OnUndoKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Z || e.KeyModifiers != KeyModifiers.Control || FocusManager?.GetFocusedElement() is TextBox)
        {
            return;
        }

        if (DataContext is MainWindowViewModel vm && vm.UndoLastCommand.CanExecute(null))
        {
            e.Handled = true;
            vm.UndoLastCommand.Execute(null);
        }
    }

    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        var columns = Math.Max(1, (int)((PosterGrid.Bounds.Width + PosterSpacing) / (PosterLayout.MinItemWidth + PosterSpacing)));
        var rows = Math.Max(1, (int)(PosterScroll.Viewport.Height / (PosterLayout.MinItemHeight + PosterSpacing)));
        var extend = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        int? delta = e.Key switch
        {
            Key.Left => -1,
            Key.Right => 1,
            Key.Up => -columns,
            Key.Down => columns,
            Key.PageUp => -columns * rows,
            Key.PageDown => columns * rows,
            Key.Home => int.MinValue / 2,
            Key.End => int.MaxValue / 2,
            _ => null,
        };
        if (delta is { } move)
        {
            var index = vm.MoveInGrid(move, extend);
            if (index >= 0 && PosterGrid.GetOrCreateElement(index) is { } element)
            {
                element.BringIntoView();
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Enter && vm.EditCommand.CanExecute(null))
        {
            vm.EditCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && vm.DeleteCommand.CanExecute(null))
        {
            vm.DeleteCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            vm.SelectInGrid(0, toggle: false, extend: false);
            vm.SelectInGrid(vm.Titles.Count - 1, toggle: false, extend: true);
            e.Handled = true;
        }
    }

    private void OnListDoubleTapped(object? sender, RoutedEventArgs e)
    {
        // Deux clics rapprochés sur un bouton d'action de la ligne (vu, favori) ne sont pas un double-clic sur le film.
        if (e.Source is Visual source && source.GetSelfAndVisualAncestors().OfType<Button>().Any())
        {
            return;
        }

        if (DataContext is MainWindowViewModel vm && vm.EditCommand.CanExecute(null))
        {
            vm.EditCommand.Execute(null);
        }
    }
}
