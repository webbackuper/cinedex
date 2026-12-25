using Avalonia.Controls;
using Avalonia.Interactivity;
using Cinedex.App.ViewModels;

namespace Cinedex.App.Views;

public sealed partial class IntegrityCheckWindow : Window
{
    public IntegrityCheckWindow()
    {
        InitializeComponent();

        // Fermer pendant un contrôle l'arrête : rien ne continue en arrière-plan.
        Closing += (_, _) =>
        {
            if (DataContext is IntegrityCheckViewModel { IsRunning: true } vm)
            {
                vm.CancelCommand.Execute(null);
            }
        };
    }

    /// <summary>Double-clic sur un fichier : la fenêtre se ferme et le titre s'affiche dans le catalogue.</summary>
    private void OnOpen(object? sender, RoutedEventArgs e)
    {
        if (DataContext is IntegrityCheckViewModel { Selected: { } row } vm)
        {
            vm.Choose(row.TitleId);
            Close(true);
        }
    }

    private void OnShowInCatalog(object? sender, RoutedEventArgs e)
    {
        (DataContext as IntegrityCheckViewModel)?.ShowInCatalog();
        Close(true);
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close(false);
}
