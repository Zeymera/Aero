using Aero.Fids.Contracts.Responses;
using Aero.Fids.Domain.Boards;

namespace Aero.Fids.Web.Pages.Admin;

/// <summary>A group as a line of a picker: the label is indented by its depth, and the line is disabled when the group cannot be chosen.</summary>
public sealed record DisplayClientGroupChoice(long Id, string Label, int Depth, bool Disabled);

public static class DisplayClientGroupChoices
{
    /// <summary>Every group of the tree in tree order, the root first. The root is depth 1.</summary>
    public static List<DisplayClientGroupChoice> Flatten(DisplayClientGroupNode root, Func<DisplayClientGroupNode, int, bool>? disabled = null)
    {
        var choices = new List<DisplayClientGroupChoice>();
        void Walk(DisplayClientGroupNode node, int depth)
        {
            choices.Add(new DisplayClientGroupChoice(node.Id, new string('\u00A0', (depth - 1) * 3) + node.Name, depth, disabled?.Invoke(node, depth) ?? false));
            foreach (var child in node.Groups)
                Walk(child, depth + 1);
        }

        Walk(root, 1);
        return choices;
    }

    // The levels of the group and everything below it: 1 for a group without subgroups.
    public static int Height(DisplayClientGroupNode node) => 1 + node.Groups.Select(Height).DefaultIfEmpty(0).Max();

    public static IEnumerable<DisplayClientGroupNode> Descendants(DisplayClientGroupNode node) =>
        node.Groups.SelectMany(g => Descendants(g).Prepend(g));

    public static DisplayClientGroupNode? Find(DisplayClientGroupNode root, long id) =>
        root.Id == id ? root : Descendants(root).FirstOrDefault(g => g.Id == id);

    public static bool TooDeep(int parentDepth, int levelsBelow) => parentDepth + levelsBelow > DisplayClientGroup.MaxDepth;
}
