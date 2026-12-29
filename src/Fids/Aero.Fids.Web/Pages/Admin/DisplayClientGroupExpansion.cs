using Aero.Fids.Contracts.Responses;

namespace Aero.Fids.Web.Pages.Admin;

/// <summary>
/// Which groups of the display client tree the user has open. It lives across reloads of the tree, so a refresh,
/// a client move or a group added, renamed or moved keeps every node as the user left it.
/// </summary>
public sealed class DisplayClientGroupExpansion
{
    private readonly HashSet<long> _expanded = [];
    // While a search is active every group is open, except the ones the user closed during that search.
    private readonly HashSet<long> _closedWhileSearching = [];
    private bool _initialized;

    public bool IsExpanded(long groupId, bool searching) =>
        searching ? !_closedWhileSearching.Contains(groupId) : _expanded.Contains(groupId);

    /// <summary>The user opened or closed one group.</summary>
    public void Set(long groupId, bool expanded, bool searching)
    {
        if (searching)
        {
            if (expanded)
                _closedWhileSearching.Remove(groupId);
            else
                _closedWhileSearching.Add(groupId);
            return;
        }

        if (expanded)
            _expanded.Add(groupId);
        else
            _expanded.Remove(groupId);
    }

    /// <summary>A group the user must see, for example one that was just created in an open parent.</summary>
    public void Open(long groupId) => _expanded.Add(groupId);

    public void ExpandAll(DisplayClientGroupNode root)
    {
        foreach (var group in DisplayClientGroupChoices.Descendants(root).Prepend(root))
            _expanded.Add(group.Id);
        _closedWhileSearching.Clear();
    }

    public void CollapseAll(DisplayClientGroupNode root)
    {
        _expanded.Clear();
        _expanded.Add(root.Id);
        _closedWhileSearching.Clear();
    }

    /// <summary>The search text changed: the groups closed during the previous search open again.</summary>
    public void SearchChanged() => _closedWhileSearching.Clear();

    /// <summary>
    /// A freshly loaded tree. Groups that no longer exist are forgotten, the others keep their state.
    /// The first tree opens the root only; after that the root is not forced open if the user closed it.
    /// </summary>
    public void Reconcile(DisplayClientGroupNode root)
    {
        var ids = DisplayClientGroupChoices.Descendants(root).Select(g => g.Id).Append(root.Id).ToHashSet();
        _expanded.IntersectWith(ids);
        _closedWhileSearching.IntersectWith(ids);
        if (!_initialized)
        {
            _expanded.Add(root.Id);
            _initialized = true;
        }
    }
}
