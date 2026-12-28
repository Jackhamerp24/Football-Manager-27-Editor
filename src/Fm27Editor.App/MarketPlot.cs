using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using static Fm27Editor.App.Loc;

namespace Fm27Editor.App;

internal sealed class MarketPlot : Control
{
    public event Action<MarketRow[]>? Filter;
    public event Action<MarketRow>? Pick;
    MarketRow[] rows = [];
    Point[] points = [];
    MarketRow? selected;
    int hover = -1;
    Point? start;
    Rect? area;
    double low, high, scale;
    long max;
    Rect Plot => new(41,16,Math.Max(1,Bounds.Width-66),Math.Max(1,Bounds.Height-53));
    Point Project(Point unit) => new(Plot.Left + unit.X*Plot.Width,Plot.Bottom-unit.Y*Plot.Height);
    Point Unit(Point p) => new(Math.Clamp((p.X-Plot.Left)/Plot.Width,0,1),Math.Clamp((Plot.Bottom-p.Y)/Plot.Height,0,1));

    public void Load(MarketRow[] data)
    {
        rows = data;
        start = null;
        area = null;
        selected = null;
        hover = -1;
        ToolTip.SetTip(this,null);
        if (rows.Length > 0)
        {
            max = rows.Max(x => x.Cost);
            // A soft log scale keeps zero visible and separates low wages from outliers.
            scale = Math.Max(1,rows.Select(x => x.Cost).Order().ElementAt(rows.Length/2)/10.0);
            low = Math.Floor(rows.Min(r => r.Score)/5)*5;
            high = Math.Max(low+5, Math.Ceiling(rows.Max(r => r.Score)/5)*5);
            double log = Math.Log(1+Math.Max(1,max)/scale);
            points = rows.Select(r => new Point(Math.Log(1+r.Cost/scale)/log,(r.Score-low)/(high-low))).ToArray();
        }
        else points = [];
        InvalidateVisual();
    }

    public void Select(MarketRow? row) { selected = row; InvalidateVisual(); }
    public void Reset()
    {
        start = null;
        area = null;
        Filter?.Invoke(rows);
        InvalidateVisual();
    }

    int Nearest(Point p)
    {
        int best = -1;
        double radius = 100;
        for (int i = 0; i < points.Length; i++)
        {
            var d = Project(points[i])-p;
            double r = d.X*d.X+d.Y*d.Y;
            if (r < radius) { radius = r; best = i; }
        }
        return best;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || rows.Length == 0) return;
        start = Unit(e.GetPosition(this));
        e.Pointer.Capture(this);
        hover = -1;
        ToolTip.SetTip(this,null);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        if (start is {} origin)
        {
            area = new Rect(origin,Unit(p)).Normalize();
            InvalidateVisual();
            return;
        }
        int index = Nearest(p);
        if (index == hover) return;
        hover = index;
        ToolTip.SetTip(this,index < 0 ? null :
            $"{rows[index].Player.DisplayName} · {CurrencySetting.Format(rows[index].Cost)} · {rows[index].Score:0.#}");
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (start != null) Reset();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (start is not {} origin) return;
        start = null;
        e.Pointer.Capture(null);
        var p = e.GetPosition(this);
        var end = Unit(p);
        if (Math.Abs(origin.X-end.X)*Plot.Width < 4 && Math.Abs(origin.Y-end.Y)*Plot.Height < 4)
        {
            int index = Nearest(p);
            if (area != null) Reset();
            if (index >= 0) Pick?.Invoke(rows[index]);
            return;
        }
        var rect = new Rect(origin,end).Normalize();
        area = rect;
        Filter?.Invoke(rows.Where((_,i) => rect.Contains(points[i])).ToArray());
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(UiKit.Surface,null,new Rect(Bounds.Size));
        if (rows.Length == 0 || Bounds.Width < 110) return;
        FormattedText Text(string s) => new(s,FormatCulture,FlowDirection.LeftToRight,Typeface.Default,11,UiKit.TextMuted);
        var rule = new Pen(UiKit.BorderControl);
        int ticks = Bounds.Width > 500 ? 4 : 3;
        double last = -10;
        for (int i=0; i<=ticks; i++)
        {
            double part = (double)i/ticks;
            var p = Project(new(part,part));
            var y = Text((low+(high-low)*part).ToString("0.#",FormatCulture));
            dc.DrawText(y,new(34-y.Width,p.Y-y.Height/2));
            dc.DrawLine(rule,new(Plot.Left,p.Y),new(Plot.Right,p.Y));
            if (max == 0 && i>0) continue;
            var x = Text(CurrencySetting.Format((long)Math.Round(scale*(Math.Pow(1+max/scale,part)-1))));
            double left = Math.Clamp(p.X-x.Width/2,2,Math.Max(2,Bounds.Width-x.Width-4));
            if (left < last+5) continue;
            dc.DrawText(x,new(left,Plot.Bottom+9));
            last = left+x.Width;
        }
        var above = UiKit.Brush("#2DD4BF");
        var normal = UiKit.Brush("#8794B2");
        Point? focus = null;
        for (int i=rows.Length-1; i>=0; i--)
        {
            var p = Project(points[i]);
            if (ReferenceEquals(rows[i],selected)) focus = p;
            bool dim = area is {} a && !a.Contains(points[i]);
            double radius = dim ? 1.6 : rows.Length>1800 ? 2.2 : 3.3;
            dc.DrawEllipse(dim ? UiKit.BorderControl : rows[i].Edge > 0 ? above : normal,null,p,radius,radius);
        }
        if (area is {} box) dc.DrawRectangle(null,new Pen(UiKit.Accent,2),new Rect(Project(box.TopLeft),Project(box.BottomRight)).Normalize());
        if (focus is {} at) dc.DrawEllipse(UiKit.Accent,new Pen(UiKit.TextPrimary,1.5),at,5,5);
    }
}
