using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using static Fm27Editor.App.Loc;

namespace Fm27Editor.App;

internal sealed class DevelopmentChart(DevelopmentPoint[] points,PlayerAttribute? field = null) : Control
{
    public static IBrush Ca => UiKit.Brush("#A78BFA");
    public static IBrush Pa => UiKit.Brush("#2DD4BF");
    public static IBrush Rca => UiKit.Brush("#60A5FA");
    int hover = -1;

    double X(int i)
    {
        int days = points[^1].Day.DayNumber - points[0].Day.DayNumber;
        double part = days == 0 ? (double)i/(points.Length-1) :
            (double)(points[i].Day.DayNumber-points[0].Day.DayNumber)/days;
        return 40 + part*(Bounds.Width-61);
    }

    protected override void OnPointerMoved(Avalonia.Input.PointerEventArgs e)
    {
        double x = e.GetPosition(this).X;
        int index = 0;
        for (int i = 1; i < points.Length; i++)
            if (Math.Abs(X(i)-x) < Math.Abs(X(index)-x)) index = i;
        if (index == hover) return;
        hover = index;
        var p = points[index];
        string score = field is { } attr ? $"{ScoutingLabels.Attribute(attr)}  {p.Value(attr)?.ToString() ?? "—"}" :
            $"CA {p.Ca}    PA {p.Pa}    RCA {p.Rca}";
        ToolTip.SetTip(this,$"{DateSetting.Format(p.Day)} · {p.Club}\n{score}" +
            (p.Editor ? T("\nEditor activity","\nCó chỉnh sửa") : ""));
        InvalidateVisual();
    }
    protected override void OnPointerExited(Avalonia.Input.PointerEventArgs e)
    {
        hover = -1;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        if (Bounds.Width < 100 || Bounds.Height < 60) return;
        dc.DrawRectangle(UiKit.Surface,null,new Rect(Bounds.Size));
        int min = Math.Max(0,points.Min(p=>Math.Min(p.Ca,Math.Min(p.Rca,p.Pa)))/5*5-5);
        int max = Math.Min(200,(points.Max(p=>Math.Max(p.Ca,Math.Max(p.Rca,p.Pa)))/5+1)*5);
        int step = Math.Max(5,5*(int)Math.Ceiling((max-min)/20.0));
        min = Math.Max(0,max-step*4);
        if (field != null) { min = 0; max = 20; step = 5; }
        double Y(int n) => 14 + (max-n)*(Bounds.Height-43)/Math.Max(1,max-min);
        FormattedText Caption(string s) => new(s,FormatCulture,FlowDirection.LeftToRight,Typeface.Default,11,UiKit.TextMuted);
        var rule = new Pen(UiKit.BorderSubtle);
        for (int n = max; n >= min; n -= step)
        {
            var label = Caption(n.ToString());
            dc.DrawText(label,new(31-label.Width,Y(n)-label.Height/2));
            dc.DrawLine(rule,new(40,Y(n)),new(Bounds.Width-16,Y(n)));
        }
        double last = -100;
        for (int i = 0; i < points.Length; i++)
        {
            var text = Caption(DateSetting.Format(points[i].Day));
            double x = Math.Clamp(X(i)-text.Width/2,4,Math.Max(4,Bounds.Width-text.Width-6));
            if (i != points.Length-1 && (x < last+16 || x+text.Width > Bounds.Width-100)) continue;
            dc.DrawText(text,new(x,Bounds.Height-21));
            last = x+text.Width;
        }
        void Plot(Func<DevelopmentPoint,int?> read,IBrush brush,bool dashed=false)
        {
            var pen = new Pen(brush,dashed ? 1.5 : 2,dashed ? DashStyle.Dash : null);
            Point? prev = null;
            for (int i=0;i<points.Length;i++)
            {
                if (read(points[i]) is not int value) { prev = null; continue; }
                var pt = new Point(X(i),Y(value));
                if (prev is { } start) dc.DrawLine(pen,start,pt);
                if (i == hover || points.Length < 24 || i==0 || i==points.Length-1)
                    dc.DrawEllipse(brush,null,pt,i == hover ? 4 : 2.5,i == hover ? 4 : 2.5);
                prev = pt;
            }
        }
        if (hover >= 0) dc.DrawLine(new Pen(UiKit.TextMuted),new(X(hover),10),new(X(hover),Bounds.Height-26));
        if (field is { } attr) Plot(p=>p.Value(attr),Ca);
        else
        {
            Plot(p=>p.Pa,Pa);
            Plot(p=>p.Ca,Ca);
            Plot(p=>p.Rca,Rca,true);
        }
        for (int i=0;i<points.Length;i++)
            if (points[i].Editor && (field is { } a ? points[i].Value(a) : points[i].Ca) is int value)
                dc.DrawEllipse(null,new Pen(UiKit.Brush("#FBBF24"),2),new(X(i),Y(value)),5,5);
    }
}
