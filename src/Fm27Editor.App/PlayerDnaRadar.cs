using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using static Fm27Editor.App.Loc;
using Dna = Fm27Editor.Core.Players.PlayerDna;

namespace Fm27Editor.App;

internal sealed partial class PlayerDnaView
{
    static string AxisName(Dna.Axis axis) => axis.Name switch
    {
        "Finishing" => T("Finishing", "Dứt điểm"),
        "Creation" => T("Creation", "Kiến tạo"),
        "Control" => T("Control", "Kiểm soát"),
        "Defending" => T("Defending", "Phòng ngự"),
        "Athleticism" => T("Athleticism", "Thể chất"),
        "Shot stopping" => T("Shot stopping", "Cản phá"),
        "Distribution" => T("Distribution", "Phân phối"),
        "Handling" => T("Handling", "Bắt bóng"),
        "Command" => T("Command", "Chỉ huy"),
        "Sweeping" => T("Sweeping", "Quét bóng"),
        _ => T("Reading play", "Đọc trận đấu")
    };

    sealed class Radar(Dna.Profile[] profiles, IReadOnlyList<Dna.Axis> axes) : Control
    {
        public override void Render(DrawingContext context)
        {
            double x = Bounds.Width / 2, y = Bounds.Height / 2;
            double radius = Math.Min(y - 29, x - 12);
            if (radius <= 0) return;
            Point At(int i, double score)
            {
                double angle = i * Math.PI / 3;
                return new(x + Math.Sin(angle) * radius * score / 100, y - Math.Cos(angle) * radius * score / 100);
            }
            var pen = new Pen(UiKit.BorderControl);
            for (int i = 0; i < 6; i++)
            {
                context.DrawLine(pen, new(x,y), At(i,100));
                for (int ring = 20; ring <= 100; ring += 20)
                    context.DrawLine(pen, At(i,ring), At(i + 1,ring));
                var text = new FormattedText(AxisName(axes[i]), FormatCulture, FlowDirection.LeftToRight,
                    Typeface.Default, 12, UiKit.TextSecondary);
                var point = At(i, 100);
                double left = Math.Clamp(point.X - text.Width / 2, 4, Math.Max(4, Bounds.Width - text.Width - 4));
                double top = point.Y + (point.Y < y ? -text.Height - 9 : 9);
                context.DrawText(text, new Point(left, top));
            }
            for (int j = profiles.Length - 1; j >= 0; j--)
            {
                var values = profiles[j].Values;
                var ink = Ink(j);
                var outline = new Pen(ink, 2);
                if (values.Take(6).All(v => v.HasValue))
                {
                    var polygon = new StreamGeometry();
                    using (var path = polygon.Open())
                    {
                        path.BeginFigure(At(0, values[0]!.Value), true);
                        for (int i = 1; i < 6; i++) path.LineTo(At(i, values[i]!.Value));
                        path.EndFigure(true);
                    }
                    using (context.PushOpacity(0.13)) context.DrawGeometry(ink, null, polygon);
                }
                for (int i = 0; i < 6; i++)
                {
                    if (values[i] is not double score) continue;
                    var point = At(i, score);
                    if (values[(i+1)%6] is double next) context.DrawLine(outline, point, At(i+1, next));
                    context.DrawEllipse(ink, null, point, 3, 3);
                }
            }
        }
    }
}
