using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using Fm27Editor.Core.Staff;
using static Fm27Editor.App.Loc;
using static Fm27Editor.App.SquadPlannerView;

namespace Fm27Editor.App;

internal sealed class ClubDashboardView : Grid
{
    readonly ClubDashboard data;
    readonly Action<PlayerRecord> open;
    readonly Action<StaffRecord> staff;
    readonly Action allStaff;
    readonly Border detail = new();
    readonly Grid body = new() { ColumnSpacing=10, RowSpacing=10, RowDefinitions=new("Auto,Auto") };
    readonly StackPanel charts = new() { Spacing=10 };
    readonly List<Button> tabs = [];
    readonly List<Button> bars = [];
    readonly string[] names = [T("Expiring","Sắp hết hạn"),T("Thin cover","Vị trí mỏng"),
        T("U21 prospects","Ứng viên U21"),T("Staff gaps","Thiếu nhân sự")];
    int active;

    public ClubDashboardView(ClubDashboard data,Action<PlayerRecord> open,Action<StaffRecord> staff,Action allStaff)
    {
        this.data=data; this.open=open; this.staff=staff; this.allStaff=allStaff;
        RowDefinitions=new("Auto,Auto,Auto"); RowSpacing=10;
        var heading=Line("*,Auto",Label(T($"First team  ·  {data.Squad.Length} players",$"Đội một  ·  {data.Squad.Length} cầu thủ"),
            UiKit.TextPrimary,true),Label(DateSetting.Format(data.Day),UiKit.TextMuted));
        Children.Add(heading);
        bool available=data.Squad.Length>0;
        int?[] counts=[available && data.Day!=null ? data.Expiring.Length:null,
            available ? data.Depth.Count(c=>c.Players.Length<2):null,
            data.Day!=null ? data.Youth.Length:null,data.StaffKnown ? data.Staff.Count(d=>d.People.Length==0):null];
        for(int i=0;i<names.Length;i++)
        {
            int index=i;
            var value=Label(counts[i]?.ToString() ?? "—",UiKit.TextPrimary,true);
            value.FontSize=19;
            var title=Label(names[i],UiKit.TextPrimary,true);
            var button=Link(Line("*,Auto",title,value),()=>Show(index));
            button.Height=50; button.Padding=new Thickness(12,0);
            ToolTip.SetTip(button,Reason(i));
            tabs.Add(button);
        }
        var strip=Line("*,*,*,*",tabs.ToArray());
        SetRow(strip,1); Children.Add(strip);
        charts.Children.Add(Distribution(false));
        charts.Children.Add(Distribution(true));
        body.Children.Add(charts); body.Children.Add(detail);
        SetRow(body,2); Children.Add(body);
        void Layout(bool narrow)
        {
            body.ColumnDefinitions=new(narrow?"*":"1*,1.65*");
            SetColumn(detail,narrow?0:1); SetRow(detail,narrow?1:0);
            bool stackTabs=Bounds.Width<640 && Bounds.Width>0;
            strip.ColumnDefinitions=new(stackTabs?"*,*":"*,*,*,*");
            strip.RowDefinitions=new(stackTabs?"Auto,Auto":"Auto");
            strip.RowSpacing=6;
            for(int i=0;i<tabs.Count;i++)
            {
                SetRow(tabs[i],stackTabs?i/2:0);
                SetColumn(tabs[i],stackTabs?i%2:i);
            }
        }
        Layout(false);
        SizeChanged+=(_,e)=> { if((e.NewSize.Width<680)!=(body.ColumnDefinitions.Count==1) || (e.NewSize.Width<640)!=(strip.ColumnDefinitions.Count==2)) Layout(e.NewSize.Width<680); };
        Show(0);
    }

    static Button Link(Control content,Action click)
    {
        var b=new Button { Content=content, Background=Brushes.Transparent, BorderThickness=new Thickness(0), Cursor=new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
        b.HorizontalAlignment=HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        b.Height=30; b.Padding=new Thickness(8,0);
        b.Click+=(_,_)=>click();
        return b;
    }

    static TextBlock Note(string text)
    {
        var note=Label(text,UiKit.TextMuted);
        note.TextWrapping=TextWrapping.Wrap; note.Margin=new Thickness(10,7);
        return note;
    }

    Control Distribution(bool money)
    {
        var stack=new StackPanel { Margin=new Thickness(3,4) };
        long Value(ClubDashboard.Group g)=>money ? g.Wage??0:g.Members.Length;
        long max=Math.Max(1,data.Bands.Max(Value));
        foreach(var band in data.Bands)
        {
            var track=new Grid { Height=6, Background=UiKit.BorderControl, VerticalAlignment=VerticalAlignment.Center };
            double fraction=(double)Value(band)/max;
            track.ColumnDefinitions.Add(new ColumnDefinition(fraction,GridUnitType.Star));
            track.ColumnDefinitions.Add(new ColumnDefinition(1-fraction,GridUnitType.Star));
            if(fraction>0) track.Children.Add(new Border { Background=money?UiKit.Brush("#14B8A6"):UiKit.Brush("#A78BFA") });
            var value=Label(money ? Money(band.Wage):band.Members.Length.ToString(),UiKit.TextPrimary,true);
            value.HorizontalAlignment=HorizontalAlignment.Right;
            var b=Link(Line(money?"40,*,96":"40,*,28",Label(band.Label),track,value),()=>Show(4,band));
            b.IsEnabled=band.Members.Length>0;
            b.Tag=band;
            bars.Add(b);
            stack.Children.Add(b);
        }
        var ages=data.Squad.Select(data.Age).OfType<int>().ToArray();
        string average=ages.Length==0?"—":ages.Average().ToString("0.0",FormatCulture);
        string total=data.UnknownWages==data.Squad.Length?"—":Money(data.Bands.Sum(Value));
        var header=Label(money?total:T($"Avg. {average}",$"TB {average}"),UiKit.TextSecondary,true);
        var card=UiKit.Card(money?T("Weekly wages","Lương tuần"):T("Age profile","Độ tuổi"),stack,rightHeader:header);
        if(money) ToolTip.SetTip(card,T($"Contract wages by age, before loan splits. Unknown wages: {data.UnknownWages}.",
            $"Lương hợp đồng theo tuổi, chưa chia lương cho mượn. Thiếu lương của {data.UnknownWages} người."));
        return card;
    }

    static string Money(long? n)=>n is {} v?CurrencySetting.Format(v):"—";
    string Reason(int page)=>page switch
    {
        0=>T($"First-team contracts at this club ending by {DateSetting.Format(data.Day?.AddMonths(12))}, including overdue deals. " + (data.UnknownExpiry>0?$"Unknown: {data.UnknownExpiry}.":""),
            $"Hợp đồng đội một với CLB hết hạn vào hoặc trước {DateSetting.Format(data.Day?.AddMonths(12))}, kể cả đã hết hạn. " + (data.UnknownExpiry>0?$"Thiếu dữ liệu của {data.UnknownExpiry} người.":"")),
        1=>T("Thin cover means fewer than two players rated 15+. A player can cover several positions.",
            "Vị trí mỏng có dưới hai cầu thủ đạt 15 điểm trở lên. Một người có thể đá nhiều vị trí."),
        2=>T("Players aged 21 or younger in other teams at this club, ranked by CA then PA.",
            "Cầu thủ từ 21 tuổi trở xuống ở các đội khác của CLB, xếp theo CA rồi PA."),
        3=>T("A gap means no matching job in loaded data. Check the staff list to confirm.",
            "Vị trí thiếu người là vị trí chưa tìm thấy ai đảm nhiệm trong dữ liệu đã tải. Bấm để kiểm tra."),
        _=>T("First team by weekly contract wage, before loan splits.","Đội một theo lương hợp đồng mỗi tuần, chưa chia lương cho mượn.")
    };

    void Show(int page,ClubDashboard.Group? band=null)
    {
        active=page;
        for(int i=0;i<tabs.Count;i++)
        {
            tabs[i].Background=page==i?UiKit.AccentSoft:UiKit.SurfaceHeader;
            tabs[i].BorderThickness=new Thickness(0,0,0,2);
            tabs[i].BorderBrush=page==i?UiKit.Accent:UiKit.BorderSubtle;
        }
        foreach(var b in bars) b.Background=ReferenceEquals(b.Tag,band)?UiKit.AccentSoft:Brushes.Transparent;
        string title=page switch {0=>T("Next 12 months","12 tháng tới"),1=>T("Squad depth","Chiều sâu đội hình"),
            3=>T("Staff coverage","Nhân sự CLB"),4=>T($"Age  {band!.Label}",$"Độ tuổi  {band!.Label}"),_=>names[page]};
        if(data.Day==null && page is 0 or 2 || data.Squad.Length==0 && page is 0 or 1 || !data.StaffKnown && page==3)
        {
            detail.Child=UiKit.Card(title,Note(T("Data unavailable. Reload game data to check again.",
                "Chưa có dữ liệu. Hãy tải lại dữ liệu game để kiểm tra.")));
            return;
        }
        if(page==1)
        {
            Table(title,Reason(page),data.Depth.Length,i=>
            {
                var c=data.Depth[i];
                return Link(Line("52,*,36",Label(PositionLabels.Short(c.Position),UiKit.TextPrimary,true),
                Label(c.Players.Length==0?T("No cover","Chưa có người"):string.Join(", ",c.Players.Take(3).Select(p=>p.DisplayName))),
                Label(c.Players.Length.ToString(),c.Players.Length<2?UiKit.Brush("#F59E0B"):UiKit.TextPrimary,true)),
                ()=>Players(PositionLabels.Short(c.Position),c.Players,c.Position));
            });

        }
        else if(page==3)
        {
            string Role(int code)=>code switch { 16=>T("Manager","HLV trưởng"),20=>T("Assistant manager","Trợ lý HLV"),2=>T("Coach","HLV"),
                34=>T("GK coach","HLV thủ môn"),26=>T("Fitness coach","HLV thể lực"),12=>T("Physio","Vật lý trị liệu"),
                14=>T("Scouting","Tuyển trạch"),10=>T("Director of football","Giám đốc bóng đá"),64=>T("Head of youth development","Trưởng đào tạo trẻ"),_=>"—"};

            Table(title,Reason(page),data.Staff.Length,i=>
            {
                var d=data.Staff[i];
                string role=Role(d.Role);
                return Link(Line("*,Auto",Label(role),Label(d.People.Length>0?d.People.Length.ToString():T("Review staff →","Xem nhân sự →"),
                    d.People.Length>0?UiKit.TextPrimary:UiKit.Brush("#F59E0B"),true)),()=>
                {
                    if(d.People.Length==0) allStaff();
                    else Table(role,Reason(3),d.People.Length,j=>Link(Label(d.People[j].FullName??d.People[j].DisplayName),()=>staff(d.People[j])),true);
                });
            });
        }
        else Players(title,band?.Members??(page==0?data.Expiring:data.Youth));
    }

    void Players(string title,PlayerRecord[] players,PlayerPosition? pos=null)
    {
        string last=active switch {0=>T("Expiry","Hết hạn"),1=>T("Rating","Điểm"),2=>"CA / PA",_=>T("Wage","Lương")};
        const string columns="2.15*,46,*,102";
        Grid Row(string name,string age,string position,string value)
        {
            var amount=Label(value,UiKit.TextPrimary,true);
            amount.HorizontalAlignment=HorizontalAlignment.Right;
            return Line(columns,Label(name,UiKit.TextPrimary,true),Label(age),Label(position),amount);
        }
        var heading=Row(T("Player","Cầu thủ"),T("Age","Tuổi"),T("Pos.","Vị trí"),last);
        heading.Margin=new Thickness(8,6);
        Table(title,Reason(active),players.Length,i=>
        {
            var p=players[i];
            var value=active switch {0=>DateSetting.Format(p.Contract?.Expires),1=>p.Position(pos!.Value).ToString(),
                2=>$"{p.CurrentAbility} / {(p.PotentialAbility>0?p.PotentialAbility.ToString():"—")}",_=>Money(p.Contract?.Wage>=0?p.Contract.Wage:null)};
            var row=Link(Row(p.DisplayName,data.Age(p)?.ToString()??"—",p.PositionSummary,value),()=>open(p));
            ToolTip.SetTip(row,p.DisplayName+" · "+p.PositionSummary);
            return row;
        },pos!=null,heading);
    }

    void Table(string title,string help,int count,Func<int,Button> build,bool back=false,Control? heading=null)
    {
        var stack=new StackPanel { Margin=new Thickness(2,0,2,4) };
        stack.Children.Add(Note(help));
        if(heading!=null && count>0) stack.Children.Add(heading);
        if(count==0) stack.Children.Add(Note(T("No matching players.","Không có cầu thủ phù hợp.")));
        var rows=new StackPanel();
        stack.Children.Add(rows);
        const int size=10;
        void Draw(int start)
        {
            rows.Children.Clear();
            for(int i=start;i<Math.Min(start+size,count);i++)
            {
                var row=build(i);
                if(i%2==0) row.Background=UiKit.SurfaceZebra;
                rows.Children.Add(row);
            }
            if(count<=size) return;
            var prev=Link(Label("‹"),()=>Draw(start-size));
            var next=Link(Label("›"),()=>Draw(start+size));
            prev.IsEnabled=start>0; next.IsEnabled=start+size<count;
            var page=Label($"{start+1}–{Math.Min(start+size,count)} / {count}");
            page.HorizontalAlignment=HorizontalAlignment.Center;
            rows.Children.Add(Line("34,*,34",prev,page,next));
        }
        Draw(0);
        detail.Child=UiKit.Card(title,stack,rightHeader:back?Link(Label(T("← Back","← Trở lại")),()=>Show(active)):Label(count.ToString(),UiKit.TextMuted));
    }
}
