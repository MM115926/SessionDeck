using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SessionDeck.Core;

namespace SessionDeck.App.Controls;

/// <summary>
/// Holds every terminal at once and only places the visible ones. Hidden ones change neither size nor parent,
/// because each change would force Claude to redraw the whole conversation.
/// </summary>
public sealed class TileStage : Panel
{
    private const double Gap = 6;
    private readonly Dictionary<UIElement, Rect> _slots = [];
    // The preview lives in a separate window: nothing drawn by WPF can sit on top of a terminal.
    private readonly Popup _preview = new()
    {
        AllowsTransparency = true, IsHitTestVisible = false, Placement = PlacementMode.Absolute,
        Child = new Border { Background = new SolidColorBrush(Color.FromArgb(0x59, 0x6E, 0x9B, 0xFF)), BorderBrush = Palette.Parse("#6E9BFF"), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(6) },
    };
    private IReadOnlyList<TerminalTile> _visible = [];
    private List<Divider> _dividers = [];
    private LayoutNode? _layout;
    private bool _custom;
    private Divider? _resizing;
    private TerminalTile? _dragged;
    private Point _last;

    public TileStage() => Background = Brushes.Transparent;

    /// <summary>The user changed the layout.</summary>
    public event Action<LayoutNode>? Organized;
    /// <summary>A terminal was dropped outside the window, at that screen position.</summary>
    public event Action<TerminalTile, Point>? DraggedOut;

    public void Show(IReadOnlyList<TerminalTile> tiles, LayoutNode? layout)
    {
        _visible = tiles;
        _layout = layout;
        _custom = layout is not null;
        foreach (UIElement child in InternalChildren)
            child.Visibility = tiles.Contains(child) ? Visibility.Visible : Visibility.Hidden;
        InvalidateMeasure();
        InvalidateArrange();
    }

    public void Discard(TerminalTile tile)
    {
        Children.Remove(tile);
        _slots.Remove(tile);
        _visible = _visible.Where(t => t != tile).ToList();
        InvalidateMeasure();
    }

    public void BeginDrag(TerminalTile tile)
    {
        if (!Mouse.Capture(this)) return;
        _dragged = tile;
        Cursor = Cursors.SizeAll;
    }

    protected override Size MeasureOverride(Size available)
    {
        var size = new Size(double.IsFinite(available.Width) ? available.Width : 0, double.IsFinite(available.Height) ? available.Height : 0);
        Assign(size);
        foreach (UIElement child in InternalChildren) child.Measure(_slots[child].Size);
        return size;
    }

    protected override Size ArrangeOverride(Size final)
    {
        Assign(final);
        foreach (UIElement child in InternalChildren) child.Arrange(_slots[child]);
        return final;
    }

    private void Assign(Size size)
    {
        _dividers = [];
        if (_visible.Count > 0 && size is { Width: > 0, Height: > 0 })
        {
            var ids = _visible.Select(t => t.Chat.Entry.Id).ToList();
            _layout = _custom ? SplitLayout.Reconcile(_layout!, ids, size.Width, size.Height) : SplitLayout.Automatic(ids, size.Width, size.Height);
            var (boxes, dividers) = SplitLayout.Arrange(_layout, new Box(0, 0, size.Width, size.Height), Gap);
            _dividers = dividers;
            foreach (var tile in _visible) _slots[tile] = ToRect(boxes[tile.Chat.Entry.Id]);
        }
        foreach (UIElement child in InternalChildren) _slots.TryAdd(child, new Rect(size));
    }

    private static Rect ToRect(Box b) => new(b.X, b.Y, Math.Max(0, b.Width), Math.Max(0, b.Height));

    // ---- Mouse: dividers and dragging ----

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var at = e.GetPosition(this);
        if (_dragged is not null) { Preview(at); return; }
        if (_resizing is { } divider)
        {
            SplitLayout.Resize(divider, divider.Parent.Stacked ? at.Y - _last.Y : at.X - _last.X);
            _last = at;
            _custom = true;
            InvalidateMeasure();
            InvalidateArrange();
            return;
        }
        Cursor = DividerAt(at) is { } hover ? hover.Parent.Stacked ? Cursors.SizeNS : Cursors.SizeWE : null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _last = e.GetPosition(this);
        if (DividerAt(_last) is not { } divider || !Mouse.Capture(this)) return;
        _resizing = divider;
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var (tile, resized, at) = (_dragged, _resizing is not null, e.GetPosition(this));
        ReleaseMouseCapture();
        if (resized && _layout is not null) Organized?.Invoke(_layout);
        if (tile is null) return;
        if (IsOutside(at)) DraggedOut?.Invoke(tile, PointToScreen(at));
        else if (TargetAt(at) is { } target && target != tile && _layout is not null)
            Organized?.Invoke(SplitLayout.Move(_layout, tile.Chat.Entry.Id, target.Chat.Entry.Id, SplitLayout.SideAt(ToBox(_slots[target]), at.X, at.Y)));
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragged = null;
        _resizing = null;
        _preview.IsOpen = false;
        Cursor = null;
    }

    private void Preview(Point at)
    {
        Rect area;
        if (IsOutside(at)) area = new Rect(at.X - 120, at.Y - 18, 420, 260);
        else if (TargetAt(at) is { } target && target != _dragged)
        {
            var slot = _slots[target];
            area = SplitLayout.SideAt(ToBox(slot), at.X, at.Y) switch
            {
                DropSide.Left => slot with { Width = slot.Width / 2 },
                DropSide.Right => new Rect(slot.X + slot.Width / 2, slot.Y, slot.Width / 2, slot.Height),
                DropSide.Top => slot with { Height = slot.Height / 2 },
                DropSide.Bottom => new Rect(slot.X, slot.Y + slot.Height / 2, slot.Width, slot.Height / 2),
                _ => slot,
            };
        }
        else { _preview.IsOpen = false; return; }

        var dpi = VisualTreeHelper.GetDpi(this);
        var origin = PointToScreen(area.TopLeft);
        (_preview.Width, _preview.Height) = (area.Width, area.Height);
        (_preview.HorizontalOffset, _preview.VerticalOffset) = (origin.X / dpi.DpiScaleX, origin.Y / dpi.DpiScaleY);
        _preview.IsOpen = true;
    }

    private bool IsOutside(Point at)
    {
        var window = Window.GetWindow(this)!;
        var p = TranslatePoint(at, window);
        return p.X < 0 || p.Y < 0 || p.X > window.ActualWidth || p.Y > window.ActualHeight;
    }

    private static Box ToBox(Rect r) => new(r.X, r.Y, r.Width, r.Height);
    private TerminalTile? TargetAt(Point at) => _visible.FirstOrDefault(t => _slots[t].Contains(at));
    private Divider? DividerAt(Point at) => _dividers.Find(d => d.Box.Contains(at.X, at.Y));
}
