using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Cinedex.Core.Titles;

namespace Cinedex.App.ViewModels;

/// <summary>
/// Titres de la liste principale. <see cref="ReplaceAll"/> remplace tout le contenu en une seule notification :
/// avec 10 000 titres, ajouter les lignes une à une déclencherait 10 000 mises à jour de l'affichage.
/// </summary>
/// <remarks>
/// La recherche d'un titre (<see cref="IndexOf"/>, <see cref="Contains"/>) passe par un index des identifiants,
/// refait à la première recherche après un changement. La liste d'affichage cherche ainsi chaque titre
/// sélectionné quand la sélection est remise après une relecture : en parcourant la liste, tout le catalogue
/// sélectionné coûtait n² comparaisons, et figeait la fenêtre 11 s à 50 000 titres.
/// </remarks>
public sealed class TitleCollection : ObservableCollection<TitleSummary>, IList<TitleSummary>, IList
{
    /// <summary>Premier rang de chaque identifiant ; null quand la liste a changé depuis.</summary>
    private Dictionary<long, int>? _index;

    public void ReplaceAll(IEnumerable<TitleSummary> titles)
    {
        ArgumentNullException.ThrowIfNull(titles);
        CheckReentrancy();
        _index = null;
        Items.Clear();
        foreach (var title in titles)
        {
            Items.Add(title);
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>
    /// Rang du premier titre égal à <paramref name="item"/>, -1 s'il n'y en a pas : le même résultat qu'un
    /// parcours de la liste, sans le parcours. Deux titres égaux ont le même identifiant ; si le premier titre
    /// de cet identifiant n'est pas égal (une version plus ancienne de la ligne), la liste est parcourue.
    /// </summary>
    public new int IndexOf(TitleSummary item)
    {
        if (item is null)
        {
            return -1;
        }

        _index ??= BuildIndex();
        if (!_index.TryGetValue(item.Id, out var index))
        {
            return -1;
        }

        var found = Items[index];
        return ReferenceEquals(found, item) || found.Equals(item) ? index : Items.IndexOf(item);
    }

    public new bool Contains(TitleSummary item) => IndexOf(item) >= 0;

    /// <summary>Retire le premier titre égal à <paramref name="item"/>, trouvé par l'index.</summary>
    public new bool Remove(TitleSummary item)
    {
        var index = IndexOf(item);
        if (index < 0)
        {
            return false;
        }

        RemoveAt(index);
        return true;
    }

    void IList.Remove(object? value)
    {
        if (value is TitleSummary title)
        {
            Remove(title);
        }
    }

    int IList.IndexOf(object? value) => value is TitleSummary title ? IndexOf(title) : -1;

    bool IList.Contains(object? value) => value is TitleSummary title && Contains(title);

    protected override void ClearItems()
    {
        _index = null;
        base.ClearItems();
    }

    protected override void InsertItem(int index, TitleSummary item)
    {
        _index = null;
        base.InsertItem(index, item);
    }

    protected override void RemoveItem(int index)
    {
        _index = null;
        base.RemoveItem(index);
    }

    protected override void SetItem(int index, TitleSummary item)
    {
        _index = null;
        base.SetItem(index, item);
    }

    protected override void MoveItem(int oldIndex, int newIndex)
    {
        _index = null;
        base.MoveItem(oldIndex, newIndex);
    }

    private Dictionary<long, int> BuildIndex()
    {
        var index = new Dictionary<long, int>(Items.Count);
        for (var i = 0; i < Items.Count; i++)
        {
            index.TryAdd(Items[i].Id, i);
        }

        return index;
    }
}
