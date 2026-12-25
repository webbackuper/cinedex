using Cinedex.Core.Localization;

namespace Cinedex.App.ViewModels;

/// <summary>
/// Ce qu'une opération longue lancée depuis la fenêtre principale partage avec elle : la barre d'occupation,
/// la ligne d'état et le bouton « Interrompre ». Sert aux parties extraites de MainWindowViewModel (ARC-01).
/// </summary>
internal interface IOperationHost
{
    bool IsBusy { get; set; }

    string Status { get; set; }

    /// <summary>Ouvre une opération interruptible ; à refermer par <see cref="EndCancellable"/>.</summary>
    CancellationTokenSource BeginCancellable();

    void EndCancellable();

    /// <summary>Progression affichée dans la barre : chaque signalement compte une étape sur <paramref name="total"/>.</summary>
    IProgress<string> TrackedProgress(int total);
}

/// <summary>
/// Coordinateur commun des opérations longues de la fenêtre principale (ARC-01, étape 4) : barre d'occupation
/// pendant le travail, bouton « Interrompre » branché sur le jeton, libération garantie à la fin, y compris sur
/// une erreur. Une interruption demandée finit sur « Interrompu. ».
/// </summary>
internal static class LongOperation
{
    public static async Task RunAsync(IOperationHost host, string? status, Func<CancellationToken, Task> work)
    {
        host.IsBusy = true;
        if (status is not null)
        {
            host.Status = status;
        }

        using var cancel = host.BeginCancellable();
        try
        {
            await work(cancel.Token);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            host.Status = Tr.T("Interrompu.");
        }
        finally
        {
            host.EndCancellable();
            host.IsBusy = false;
        }
    }
}
