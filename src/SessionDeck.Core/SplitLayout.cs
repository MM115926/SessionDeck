using System.Text.Json.Serialization;

namespace SessionDeck.Core;

public enum DropSide { Left, Right, Top, Bottom, Swap }

public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public bool Contains(double x, double y) => x >= X && x < X + Width && y >= Y && y < Y + Height;
}

/// <summary>A terminal (with ChatId) or a row or column of children.</summary>
public sealed class LayoutNode
{
    public string? ChatId { get; set; }
    public bool Stacked { get; set; }
    public double Weight { get; set; } = 1;
    public List<LayoutNode> Children { get; set; } = [];

    [JsonIgnore]
    public bool IsLeaf => ChatId is not null;

    public static LayoutNode Leaf(string id) => new() { ChatId = id };
    public IEnumerable<string> Ids() => ChatId is { } id ? [id] : Children.SelectMany(c => c.Ids());
}

/// <summary>Divider between two adjacent children.</summary>
public sealed record Divider(LayoutNode Parent, int Index, Box Box, double Span);

/// <summary>Layout the user arranges by dragging terminals.</summary>
public static class SplitLayout
{
    private const double MinShare = 0.08;

    public static LayoutNode Automatic(IReadOnlyList<string> ids, double width, double height)
    {
        var (columns, _) = TileLayout.Fit(ids.Count, width, height);
        var rows = ids.Chunk(columns).Select(row => Join(false, row.Select(LayoutNode.Leaf))).ToList();
        return Join(true, rows);
    }

    /// <summary>Fits a saved layout to the current chats: drops the missing ones and makes room for the new ones.</summary>
    public static LayoutNode Reconcile(LayoutNode root, IReadOnlyList<string> ids, double width, double height)
    {
        var wanted = ids.ToHashSet();
        var seen = new HashSet<string>();
        var kept = Prune(root, id => wanted.Contains(id) && seen.Add(id));
        var added = ids.Where(id => !seen.Contains(id)).ToList();
        if (kept is null) return Automatic(ids, width, height);
        foreach (var id in added)
        {
            var (_, box) = Arrange(kept, new Box(0, 0, width, height), 0).Tiles.MaxBy(t => t.Value.Width * t.Value.Height);
            var largest = Arrange(kept, new Box(0, 0, width, height), 0).Tiles.First(t => t.Value == box).Key;
            kept = Insert(kept, id, largest, box.Width > box.Height * 1.35 ? DropSide.Right : DropSide.Bottom);
        }
        return kept;
    }

    public static LayoutNode Move(LayoutNode root, string id, string target, DropSide side)
    {
        if (id == target) return root;
        if (side == DropSide.Swap)
        {
            Rename(root, node => node == id ? target : node == target ? id : node);
            return root;
        }
        return Prune(root, other => other != id) is { } rest ? Insert(rest, id, target, side) : root;
    }

    public static (Dictionary<string, Box> Tiles, List<Divider> Dividers) Arrange(LayoutNode root, Box area, double gap)
    {
        var tiles = new Dictionary<string, Box>();
        var dividers = new List<Divider>();
        Place(root, area);
        return (tiles, dividers);

        void Place(LayoutNode node, Box box)
        {
            if (node.ChatId is { } id) { tiles[id] = box; return; }
            var span = Math.Max(0, (node.Stacked ? box.Height : box.Width) - gap * (node.Children.Count - 1));
            var total = node.Children.Sum(c => c.Weight);
            var at = node.Stacked ? box.Y : box.X;
            for (var i = 0; i < node.Children.Count; i++)
            {
                var size = total > 0 ? span * node.Children[i].Weight / total : 0;
                Place(node.Children[i], node.Stacked ? box with { Y = at, Height = size } : box with { X = at, Width = size });
                at += size;
                if (i < node.Children.Count - 1)
                    dividers.Add(new Divider(node, i, node.Stacked ? box with { Y = at, Height = gap } : box with { X = at, Width = gap }, span));
                at += gap;
            }
        }
    }

    /// <summary>Moves a divider by that many pixels without making any terminal unusable.</summary>
    public static void Resize(Divider divider, double pixels)
    {
        if (divider.Span <= 0) return;
        var (a, b) = (divider.Parent.Children[divider.Index], divider.Parent.Children[divider.Index + 1]);
        var total = divider.Parent.Children.Sum(c => c.Weight);
        var pair = a.Weight + b.Weight;
        var min = Math.Min(total * MinShare, pair / 2);
        var first = Math.Clamp(a.Weight + pixels / divider.Span * total, min, pair - min);
        (a.Weight, b.Weight) = (first, pair - first);
    }

    /// <summary>Side of a terminal another one is dropped on: the edges split and the center swaps.</summary>
    public static DropSide SideAt(Box box, double x, double y)
    {
        var (h, v) = ((x - box.X) / box.Width, (y - box.Y) / box.Height);
        if (h is > 0.3 and < 0.7 && v is > 0.3 and < 0.7) return DropSide.Swap;
        return Math.Min(h, 1 - h) < Math.Min(v, 1 - v)
            ? h < 0.5 ? DropSide.Left : DropSide.Right
            : v < 0.5 ? DropSide.Top : DropSide.Bottom;
    }

    private static LayoutNode Join(bool stacked, IEnumerable<LayoutNode> children)
    {
        var list = children.ToList();
        return list.Count == 1 ? list[0] : new LayoutNode { Stacked = stacked, Children = list };
    }

    private static LayoutNode? Prune(LayoutNode node, Func<string, bool> keep)
    {
        if (node.ChatId is { } id) return keep(id) ? node : null;
        var children = node.Children.Select(c => Prune(c, keep)).OfType<LayoutNode>().ToList();
        if (children.Count == 0) return null;
        if (children.Count == 1)
        {
            children[0].Weight = node.Weight;
            return children[0];
        }
        node.Children = children;
        return node;
    }

    private static LayoutNode Insert(LayoutNode node, string id, string target, DropSide side)
    {
        var stacked = side is DropSide.Top or DropSide.Bottom;
        var before = side is DropSide.Left or DropSide.Top;
        if (node.ChatId == target)
        {
            var (kept, added) = (LayoutNode.Leaf(target), LayoutNode.Leaf(id));
            return new LayoutNode { Stacked = stacked, Weight = node.Weight, Children = before ? [added, kept] : [kept, added] };
        }
        for (var i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            if (child.ChatId == target && node.Stacked == stacked)
            {
                child.Weight /= 2;
                var added = LayoutNode.Leaf(id);
                added.Weight = child.Weight;
                node.Children.Insert(before ? i : i + 1, added);
                break;
            }
            if (!child.Ids().Contains(target)) continue;
            node.Children[i] = Insert(child, id, target, side);
            break;
        }
        return node;
    }

    private static void Rename(LayoutNode node, Func<string, string> map)
    {
        if (node.ChatId is { } id) node.ChatId = map(id);
        foreach (var child in node.Children) Rename(child, map);
    }
}
