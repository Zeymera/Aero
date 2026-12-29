using Aero.Fids.Contracts.Responses;
using Aero.Fids.Web.Pages.Admin;

namespace Aero.Fids.Tests;

public class DisplayClientGroupExpansionTests
{
    private static DisplayClientGroupNode Node(long id, params DisplayClientGroupNode[] children) =>
        new(id, $"G{id}", id == 1 ? null : 1, id == 1, 0, children, []);

    private static DisplayClientGroupNode Tree(params DisplayClientGroupNode[] children) => Node(1, children);

    [Fact]
    public void First_load_opens_only_the_root()
    {
        var state = new DisplayClientGroupExpansion();
        state.Reconcile(Tree(Node(2), Node(3)));

        Assert.True(state.IsExpanded(1, false));
        Assert.False(state.IsExpanded(2, false));
        Assert.False(state.IsExpanded(3, false));
    }

    [Fact]
    public void Each_group_opens_and_closes_on_its_own()
    {
        var state = new DisplayClientGroupExpansion();
        state.Reconcile(Tree(Node(2), Node(3)));

        state.Set(2, true, false);
        Assert.True(state.IsExpanded(2, false));
        Assert.False(state.IsExpanded(3, false));

        state.Set(2, false, false);
        Assert.False(state.IsExpanded(2, false));
    }

    [Fact]
    public void A_reload_keeps_the_state_and_does_not_reopen_a_closed_root()
    {
        var state = new DisplayClientGroupExpansion();
        state.Reconcile(Tree(Node(2), Node(3)));
        state.Set(2, true, false);
        state.Set(1, false, false);

        state.Reconcile(Tree(Node(2), Node(3), Node(4)));

        Assert.True(state.IsExpanded(2, false));
        Assert.False(state.IsExpanded(1, false));
        Assert.False(state.IsExpanded(4, false));
    }

    [Fact]
    public void A_removed_group_is_forgotten_and_does_not_come_back_open()
    {
        var state = new DisplayClientGroupExpansion();
        state.Reconcile(Tree(Node(2), Node(3)));
        state.Set(3, true, false);

        state.Reconcile(Tree(Node(2)));
        state.Reconcile(Tree(Node(2), Node(3)));

        Assert.False(state.IsExpanded(3, false));
    }

    [Fact]
    public void Open_shows_a_new_subgroup_in_its_parent()
    {
        var state = new DisplayClientGroupExpansion();
        state.Reconcile(Tree(Node(2)));
        state.Open(2);
        state.Reconcile(Tree(Node(2, Node(5))));

        Assert.True(state.IsExpanded(2, false));
    }

    [Fact]
    public void Search_opens_everything_but_a_group_closed_during_it_stays_closed_until_the_text_changes()
    {
        var state = new DisplayClientGroupExpansion();
        state.Reconcile(Tree(Node(2)));

        Assert.True(state.IsExpanded(2, true));
        state.Set(2, false, true);
        Assert.False(state.IsExpanded(2, true));
        Assert.False(state.IsExpanded(2, false)); // the normal state is untouched

        state.SearchChanged();
        Assert.True(state.IsExpanded(2, true));
    }

    [Fact]
    public void Expand_all_and_collapse_all_keep_the_root_open_on_collapse()
    {
        var state = new DisplayClientGroupExpansion();
        var tree = Tree(Node(2, Node(4)), Node(3));
        state.Reconcile(tree);

        state.ExpandAll(tree);
        Assert.True(state.IsExpanded(4, false));

        state.CollapseAll(tree);
        Assert.True(state.IsExpanded(1, false));
        Assert.False(state.IsExpanded(2, false));
        Assert.False(state.IsExpanded(4, false));
    }
}
