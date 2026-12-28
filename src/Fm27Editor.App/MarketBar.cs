using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>The marker and fill share a fixed ability scale across the visible ranking.</summary>
internal sealed class MarketBar(MarketRow row, double min, double max) : Control
{
    public override void Render(DrawingContext dc)
    {
        double width = Bounds.Width;
        if (width < 1) return;
        double X(double value) => Math.Clamp((value-min)/(max-min),0,1)*width;
        double left = X(min<0?0:min), end = X(row.Score);
        double mid = Bounds.Height/2;
        void Strip(double a,double b,IBrush color)
        {
            if (a!=b) dc.DrawRectangle(color,null,new Rect(Math.Min(a,b),mid-4,Math.Abs(a-b),8),2,2);
        }
        Strip(0,width,UiKit.BorderControl);
        Strip(left,end,UiKit.Brush(row.Edge < 0 ? "#F59E0B" : "#A78BFA"));
        if (row.Edge is double edge)
        {
            double mean = X(row.Score-edge);
            if (edge>0 && end>=left) Strip(Math.Max(left,mean),end,UiKit.Brush("#2DD4BF"));
            dc.DrawLine(new Pen(UiKit.TextPrimary,2),new(mean,mid-8),new(mean,mid+8));
        }
        if (min<0) dc.DrawLine(new Pen(UiKit.TextMuted),new(left,mid-6),new(left,mid+6));
    }
}
