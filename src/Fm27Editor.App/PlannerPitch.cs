using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;
using static Fm27Editor.App.Loc;

namespace Fm27Editor.App;

internal sealed class PlannerPitch : Panel
{
    readonly SquadPlan plan;
    readonly Action<int> select;
    readonly Action<int,PlayerRecord> assign;
    readonly Border[] tiles = new Border[11];
    readonly Control markings = new PitchLines { IsHitTestVisible = false };
    readonly int active;
    int pressed = -1;
    int hovered = -1;
    Point origin;

    internal PlannerPitch(SquadPlan plan, int active, Action<int> select, Action<int,PlayerRecord> assign)
    {
        ClipToBounds = true;
        this.plan = plan;
        this.active = active;
        Children.Add(markings);
        this.select = select;
        this.assign = assign;
        Background = UiKit.Brush("#102D29");
        for (int i = 0; i < tiles.Length; i++)
        {
            int index = i;
            var p = plan.Starters[i];
            var slot = plan.Slots[i];
            string pos = PositionLabels.Short(slot.Position);
            string role = slot.Role.Code;
            var score = p == null ? "—" : plan.Fit(i,p)?.ToString("0.#",FormatCulture) ?? "—";
            var name = p == null ? T("Vacant","Trống") :
                string.IsNullOrWhiteSpace(p.LastName) || p.CommonName?.Length > 0 ? p.DisplayName : p.LastName;
            var caption = SquadPlannerView.Label(name, p == null ? UiKit.TextMuted : UiKit.TextPrimary,true);
            caption.TextAlignment = TextAlignment.Center;
            var tag = SquadPlannerView.Label(pos, active == i ? UiKit.Brush("#C084FC") : UiKit.TextMuted, true);
            var value = SquadPlannerView.Label(score, UiKit.Brush("#4ADE80"),true);
            var line = SquadPlannerView.Line("*,Auto",tag,value);
            var code = SquadPlannerView.Label(role,UiKit.TextMuted);
            code.HorizontalAlignment = HorizontalAlignment.Center;
            code.FontSize = 10;
            var content = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
                Children = { line,caption,code } };
            var tile = new Border
            {
                BorderBrush = active == i ? UiKit.Brush("#A78BFA") : UiKit.Brush("#31544F"),
                Background = active == i ? UiKit.AccentSoft : UiKit.Surface,
                CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(active == i ? 2 : 1),
                Padding = new Thickness(5,2), Child = content, Cursor = new Cursor(StandardCursorType.Hand),
                Focusable = true
            };
            tile.KeyDown += (_,e) => { if (e.Key is Key.Space or Key.Enter) { e.Handled = true; select(index); } };
            tile.SizeChanged += (_,e) =>
            {
                code.IsVisible = e.NewSize.Height >= 57;
                caption.FontSize = e.NewSize.Width < 96 ? 11 : 12;
                tag.FontSize = value.FontSize = e.NewSize.Width < 90 ? 10 : 12;
            };
            ToolTip.SetTip(tile, $"{p?.DisplayName ?? name} · {pos} · {ScoutingLabels.Role(slot.Role.Name)}");
            tiles[i] = tile;
            Children.Add(tile);
        }
    }

    protected override Size ArrangeOverride(Size size)
    {
        markings.Arrange(new Rect(size));
        int lines = plan.Slots[^1].Line + 1;
        double band = Math.Max(0,size.Height - 16) / lines;
        for (int i = 0; i < tiles.Length; i++)
        {
            var s = plan.Slots[i];
            double step = Math.Max(0,size.Width - 16) / Math.Max(4,s.Width);
            double x = size.Width / 2 + step * (s.Column - (s.Width-1)/2.0);
            if (s.Position is PlayerPosition.AttackingMidLeft or PlayerPosition.WingBackLeft) x = 8 + step/2;
            if (s.Position is PlayerPosition.AttackingMidRight or PlayerPosition.WingBackRight) x = size.Width - 8 - step/2;
            double w = Math.Clamp(step-5,0,154), h = Math.Clamp(band-9,0,65);
            tiles[i].Arrange(new Rect(x-w/2, 8 + band*(s.Line+0.5)-h/2, w,h));
        }
        return size;
    }

    sealed class PitchLines : Control
    {
        public override void Render(DrawingContext dc)
        {
            base.Render(dc);
            double w = Bounds.Width, h = Bounds.Height;
            if (w < 30 || h < 30) return;
            var ink = UiKit.Brush("#477269");
            var pen = new Pen(ink,1.2);
            for (int i = 0; i < 10; i += 2)
                dc.DrawRectangle(UiKit.Brush("#14362F"),null,new Rect(0,i*h/10,w,h/10));
            dc.DrawRectangle(null,pen,new Rect(7,7,w-14,h-14));
            dc.DrawLine(pen,new(7,h/2),new(w-7,h/2));
            double r = Math.Min(w,h)*0.108;
            dc.DrawEllipse(null,pen,new(w/2,h/2),r,r);
            dc.DrawEllipse(ink,null,new(w/2,h/2),2,2);
            foreach (bool top in new[] {true,false})
            {
                foreach (var (width,height) in new[] {(w*0.52,h*0.15),(w*0.25,h*0.055)})
                    dc.DrawRectangle(null,pen,new Rect((w-width)/2,top ? 7 : h-7-height,width,height));
                dc.DrawEllipse(ink,null,new(w/2,top ? h*0.11 : h*0.89),2,2);
            }
        }

    }

    internal int At(Point point) => Array.FindIndex(tiles,t => t.Bounds.Contains(point));
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        origin = e.GetPosition(this);
        pressed = At(origin);
        if (pressed < 0) return;
        e.Pointer.Capture(this);
        e.Handled = true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (pressed < 0 || plan.Starters[pressed] is not { } p) return;
        var point = e.GetPosition(this);
        if (((Vector)(point-origin)).Length < 5) return;
        var tile = tiles[pressed];
        tile.Opacity = 0.85;
        tile.ZIndex = 1;
        tile.RenderTransform ??= new TranslateTransform();
        var offset = (TranslateTransform)tile.RenderTransform;
        offset.X = point.X - origin.X;
        offset.Y = point.Y - origin.Y;
        Highlight(point,p);
    }
    internal void Highlight(Point point, PlayerRecord p)
    {
        int next = At(point);
        if (next == hovered) return;
        ClearHover();
        if (next < 0 || next == pressed) return;
        hovered = next;
        tiles[next].BorderBrush = UiKit.Brush(plan.Fit(next,p) != null ? "#4ADE80" : "#F87171");
        tiles[next].BorderThickness = new Thickness(2);
    }
    internal void ClearHover()
    {
        if (hovered >= 0)
        {
            tiles[hovered].BorderBrush = UiKit.Brush(hovered == active ? "#A78BFA" : "#31544F");
            tiles[hovered].BorderThickness = new Thickness(hovered == active ? 2 : 1);
        }
        hovered = -1;
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        ClearHover();
        if (pressed >= 0)
        {
            tiles[pressed].Opacity = 1;
            tiles[pressed].ZIndex = 0;
            tiles[pressed].RenderTransform = null;
        }
        pressed = -1;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (pressed < 0) return;
        int from = pressed, to = At(e.GetPosition(this));
        e.Pointer.Capture(null);
        if (to == from) select(to);
        else if (to >= 0 && plan.Starters[from] is { } player) assign(to,player);
        e.Handled = true;
    }
}
