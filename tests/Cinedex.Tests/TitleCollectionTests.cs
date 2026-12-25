using System.Collections;
using Cinedex.App.ViewModels;
using Cinedex.Core.Titles;

namespace Cinedex.Tests;

/// <summary>
/// La recherche d'un titre dans la liste passe par un index des identifiants : mêmes réponses qu'un parcours
/// de la liste, y compris après chaque sorte de changement et pour une ancienne version d'une ligne.
/// </summary>
public sealed class TitleCollectionTests
{
    private static TitleSummary Title(long id, string name = "Film", bool favorite = false) =>
        new(id, TitleKind.Movie, name, 2000, 100, null, true, favorite, false);

    private static TitleCollection Of(params TitleSummary[] titles)
    {
        var list = new TitleCollection();
        list.ReplaceAll(titles);
        return list;
    }

    [Fact]
    public void A_title_is_found_at_its_rank_by_instance_or_by_an_equal_copy()
    {
        var list = Of(Title(1), Title(2), Title(3));
        Assert.Equal(1, list.IndexOf(list[1]));
        Assert.Equal(2, list.IndexOf(Title(3)));
        Assert.Contains(Title(1), list);
        Assert.Equal(-1, list.IndexOf(Title(4)));
        Assert.Equal(-1, list.IndexOf(null!));
    }

    [Fact]
    public void An_older_version_of_a_line_is_not_found()
    {
        var list = Of(Title(1), Title(2, favorite: true));
        Assert.Equal(-1, list.IndexOf(Title(2, favorite: false)));
        Assert.DoesNotContain(Title(2, favorite: false), list);
    }

    [Fact]
    public void The_non_generic_list_used_by_the_display_gives_the_same_answers()
    {
        IList list = Of(Title(1), Title(2));
        Assert.Equal(1, list.IndexOf(Title(2)));
        Assert.True(list.Contains(Title(1)));
        Assert.Equal(-1, list.IndexOf("Film"));
        Assert.False(list.Contains(null));
    }

    [Fact]
    public void Every_kind_of_change_moves_the_ranks()
    {
        var list = Of(Title(1), Title(2), Title(3));
        Assert.Equal(2, list.IndexOf(Title(3)));

        list.Insert(0, Title(9));
        Assert.Equal(3, list.IndexOf(Title(3)));

        list.RemoveAt(1);
        Assert.Equal(-1, list.IndexOf(Title(1)));
        Assert.Equal(2, list.IndexOf(Title(3)));

        list[2] = Title(3, "Renommé");
        Assert.Equal(-1, list.IndexOf(Title(3)));
        Assert.Equal(2, list.IndexOf(Title(3, "Renommé")));

        list.Move(2, 0);
        Assert.Equal(0, list.IndexOf(Title(3, "Renommé")));

        list.ReplaceAll([Title(5)]);
        Assert.Equal(-1, list.IndexOf(Title(2)));
        Assert.Equal(0, list.IndexOf(Title(5)));

        list.Clear();
        Assert.Equal(-1, list.IndexOf(Title(5)));
    }

    [Fact]
    public void The_same_title_twice_is_found_at_its_first_rank()
    {
        var list = Of(Title(1), Title(2), Title(1));
        Assert.Equal(0, list.IndexOf(Title(1)));

        // La première ligne de l'identifiant n'est plus égale : le parcours trouve la suivante.
        list[0] = Title(1, "Autre");
        Assert.Equal(2, list.IndexOf(Title(1)));
    }
}
