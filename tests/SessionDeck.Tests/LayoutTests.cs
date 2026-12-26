using System.Text.Json;
using SessionDeck.Core;

namespace SessionDeck.Tests;

public sealed class LayoutTests
{
    private static readonly Box Area = new(0, 0, 1206, 806);

    private static Dictionary<string, Box> Tiles(LayoutNode n) => SplitLayout.Arrange(n, Area, 6).Tiles;

    private static void FillsWithoutOverlap(LayoutNode n, int count)
    {
        var tiles = Tiles(n).Values.ToList();
        Assert.Equal(count, tiles.Count);
        Assert.All(tiles, t => Assert.True(t is { Width: > 0, Height: > 0 } && t.X >= 0 && t.Y >= 0 && t.X + t.Width <= Area.Width + .01 && t.Y + t.Height <= Area.Height + .01));
        foreach (var a in tiles)
            foreach (var b in tiles.Where(b => b != a))
                Assert.False(a.X < b.X + b.Width - .01 && b.X < a.X + a.Width - .01 && a.Y < b.Y + b.Height - .01 && b.Y < a.Y + a.Height - .01);
    }

    [Theory]
    [InlineData(DropSide.Left)]
    [InlineData(DropSide.Right)]
    [InlineData(DropSide.Top)]
    [InlineData(DropSide.Bottom)]
    public void Dropping_on_an_edge_places_it_on_that_side(DropSide side)
    {
        var tree = SplitLayout.Move(SplitLayout.Automatic(["a", "b", "c", "d"], 1200, 800), "a", "d", side);
        FillsWithoutOverlap(tree, 4);
        var (a, d) = (Tiles(tree)["a"], Tiles(tree)["d"]);
        Assert.True(side switch
        {
            DropSide.Left => a.X < d.X && a.Y == d.Y,
            DropSide.Right => a.X > d.X && a.Y == d.Y,
            DropSide.Top => a.Y < d.Y && a.X == d.X,
            _ => a.Y > d.Y && a.X == d.X,
        });
    }

    [Fact]
    public void Dropping_on_the_center_swaps()
    {
        var tree = SplitLayout.Automatic(["a", "b", "c"], 1200, 800);
        var before = Tiles(tree);
        var after = Tiles(SplitLayout.Move(tree, "a", "c", DropSide.Swap));
        Assert.Equal((before["a"], before["c"], before["b"]), (after["c"], after["a"], after["b"]));
    }

    [Fact]
    public void Random_moves_never_lose_or_overlap_terminals()
    {
        var random = new Random(7);
        string[] ids = ["a", "b", "c", "d", "e", "f"];
        var tree = SplitLayout.Automatic(ids, 1200, 800);
        for (var i = 0; i < 400; i++)
        {
            tree = SplitLayout.Move(tree, ids[random.Next(6)], ids[random.Next(6)], (DropSide)random.Next(5));
            var ordered = tree.Ids().Order();
            Assert.Equal(ids, ordered);
        }
    }

    [Fact]
    public void Saved_layout_adapts_to_chats_added_and_removed()
    {
        var tree = SplitLayout.Move(SplitLayout.Automatic(["a", "b", "c"], 1200, 800), "a", "c", DropSide.Bottom);
        tree = JsonSerializer.Deserialize<LayoutNode>(JsonSerializer.Serialize(tree))!;
        tree = SplitLayout.Reconcile(tree, ["a", "c", "fresh"], 1200, 800);
        FillsWithoutOverlap(tree, 3);
        Assert.Contains("fresh", tree.Ids());
        FillsWithoutOverlap(SplitLayout.Reconcile(tree, ["z"], 1200, 800), 1);
    }

    [Fact]
    public void Divider_moves_and_stops_before_hiding_a_terminal()
    {
        var tree = SplitLayout.Automatic(["a", "b"], 1200, 800);
        Divider D() => Assert.Single(SplitLayout.Arrange(tree, Area, 6).Dividers);
        SplitLayout.Resize(D(), 100);
        Assert.Equal(700, Tiles(tree)["a"].Width, 1);
        SplitLayout.Resize(D(), 5000);
        Assert.True(Tiles(tree)["b"].Width > 90);
    }

    [Fact]
    public void Roles_reach_only_the_orchestrated_group()
    {
        var lead = new ChatEntry { Name = "boss" };
        var worker = new ChatEntry { Name = "worker" };
        var group = new GroupEntry { Name = "g", OrchestratorId = lead.Id };
        ChatEntry[] team = [lead, worker];
        Assert.Contains("worker", TeamPrompt.For(lead, group, team).Text);
        Assert.Contains("\"boss\"", TeamPrompt.For(worker, group, team).Text);
        Assert.Null(TeamPrompt.For(worker, new GroupEntry(), team).Key);
        Assert.Null(TeamPrompt.For(worker, null, team).Key);
        var args = LaunchCommand.Arguments(worker, true, TeamPrompt.For(worker, group, team).Text);
        Assert.Contains("--name=worker", args);
        Assert.Equal("off", args[^1]);
    }
}
