using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using static Fm27Editor.App.Loc;

namespace Fm27Editor.App;

internal sealed class DevelopmentWindow : Window
{
    readonly DevelopmentSession session;
    readonly Action<PlayerRecord> open;
    readonly ComboBox lists = new() { Height = 32, PlaceholderText = T("Choose watchlist","Chọn danh sách"), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox range = new() { ItemsSource = new[] { T("All dates","Toàn bộ"),T("3 months","3 tháng"),
        T("6 months","6 tháng"),T("12 months","12 tháng") }, SelectedIndex = 0, Height = 32, Width = 118 };
    readonly TextBox query = new() { Watermark = T("Search player or club","Tìm cầu thủ hoặc CLB"),Height = 30 };
    readonly TextBlock summary = Text("");
    readonly TextBlock message = Text("");
    readonly DataGrid grid = ToolGrid.Create();
    readonly Grid details = new() { RowDefinitions = new("Auto,Auto,*,1.35*"), RowSpacing = 8 };
    readonly Button create, add, refresh, remove;
    readonly Panel root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 9, Margin = new Thickness(12) };
    readonly Grid columns = new() { ColumnDefinitions = new("2*,3*"),ColumnSpacing = 10 };
    readonly StackPanel empty = new() { Spacing = 9, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    IReadOnlyList<PlayerRecord>? pending;
    int? selectedId;
    bool updating;
    int tab;
    int metric;
    readonly PlayerAttribute[] attributes = Enum.GetValues<PlayerAttribute>().OrderBy(ScoutingLabels.Attribute).ToArray();
    int Months => range.SelectedIndex switch { 1 => 3, 2 => 6, 3 => 12, _ => 0 };
    TrackedPlayer? Selected => grid.SelectedItem as TrackedPlayer;

    public DevelopmentWindow(DevelopmentSession session,Action<PlayerRecord> open)
    {
        this.session = session;
        this.open = open;
        Title = S("Development Tracker");
        Width = 1040; Height = 690; MinWidth = 810; MinHeight = 540;
        Background = UiKit.WindowBg;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        create = Btn(T("New list","Tạo danh sách"),NewList);
        add = Btn(T("Add player","Thêm cầu thủ"),Pick);
        add.Classes.Add("accent");
        refresh = Btn(T("Record today","Ghi nhận hôm nay"),() => _ = session.CaptureAsync());
        ToolTip.SetTip(refresh,T("Records the current in-game date. Monthly updates run while this list is active.",
            "Ghi chỉ số theo ngày trong game. Danh sách đang dùng tự cập nhật hàng tháng."));
        remove = Btn(T("Remove","Bỏ theo dõi"),Remove);
        var top = Line("*,Auto,Auto,Auto,Auto",lists,create,range,refresh,add);
        root.Children.Add(top);
        Grid.SetRow(columns,1);
        root.Children.Add(columns);
        var start = Text(T("Choose a watchlist for this save or create a new one.",
            "Chọn danh sách cho bản lưu này hoặc tạo danh sách mới."),true);
        var first = Btn(T("Create watchlist","Tạo danh sách theo dõi"),NewList);
        first.HorizontalAlignment = HorizontalAlignment.Center;
        first.Classes.Add("accent");
        empty.Children.Add(start); empty.Children.Add(first);
        Grid.SetRow(empty,1);
        root.Children.Add(empty);
        message.TextWrapping = TextWrapping.Wrap;
        message.Foreground = UiKit.TextMuted;
        Grid.SetRow(message,2);
        root.Children.Add(message);
        var left = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8 };
        Grid.SetRow(grid,1);
        left.Children.Add(query); left.Children.Add(grid);
        var footer = Line("*,Auto",summary,remove);
        Grid.SetRow(footer,2);
        left.Children.Add(footer);
        columns.Children.Add(left);
        Grid.SetColumn(details,1);
        columns.Children.Add(details);
        Content = root;
        grid.SelectionMode = DataGridSelectionMode.Single;
        grid.Columns.Add(ToolGrid.StarText<TrackedPlayer>("Player",p=>p.Name,1.6,88,S("Player"),"#F1F5F9",true));
        grid.Columns.Add(ToolGrid.StarText<TrackedPlayer>("Club",p=>Club(p.Latest),1,48,S("Club")));
        grid.Columns.Add(ToolGrid.Number<TrackedPlayer>("CA",p=>p.Latest.Ca.ToString(),40,S("Current Ability")));
        grid.Columns.Add(ToolGrid.Number<TrackedPlayer>("PA",p=>p.Latest.Pa.ToString(),40,S("Potential Ability")));
        grid.Columns.Add(ToolGrid.Number<TrackedPlayer>("Δ CA",p=>Delta(p.Latest.Ca-p.Baseline(Months)?.Ca),55,
            T("CA change over the selected period","Thay đổi CA trong giai đoạn đã chọn")));
        ToolGrid.EnableSort<TrackedPlayer>(grid,new Dictionary<string,Func<TrackedPlayer,IComparable?>>
        {
            ["Player"]=p=>p.Name, ["Club"]=p=>p.Latest.Club, ["CA"]=p=>p.Latest.Ca, ["PA"]=p=>p.Latest.Pa,
            ["Δ CA"]=p=>p.Latest.Ca-p.Baseline(Months)?.Ca
        });
        grid.SelectionChanged += (_,_) => { if (!updating) Detail(); };
        grid.DoubleTapped += (_,e) => { if (UiKit.OnRow(e) && Selected is { } p) Open(p); };
        lists.SelectionChanged += async (_,_) =>
        {
            if (updating || lists.SelectedItem is not string name || session.Book?.Name == name) return;
            await session.ActivateAsync(name,false,pending);
        };
        range.SelectionChanged += (_,_) => Filter();
        query.TextChanged += (_,_) => Filter();
        session.Changed += RenderBook;
        Closed += (_,_) => session.Changed -= RenderBook;
        RenderBook();
    }

    static string Club(DevelopmentPoint point) => string.IsNullOrEmpty(point.Club) ? "—" : point.Club;
    static string Delta(int? n) => n?.ToString("+0;-0;0",FormatCulture) ?? "—";
    static TextBlock Text(string text,bool bold = false) => new() { Text = text, FontSize = bold ? 14 : 12,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, Foreground = bold ? UiKit.TextPrimary : UiKit.TextSecondary,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    static Button Btn(string title,Action click)
    {
        var btn = new Button { Content = title,Height = 32,Padding = new Thickness(10,0),FontSize = 12 };
        btn.Click += (_,_) => click();
        return btn;
    }
    static Grid Line(string widths,params Control[] controls)
    {
        var line = new Grid { ColumnDefinitions = new(widths),ColumnSpacing = 8 };
        for (int i = 0; i < controls.Length; i++) { Grid.SetColumn(controls[i],i); line.Children.Add(controls[i]); }
        return line;
    }

    public void AddSelection(IReadOnlyList<PlayerRecord> players)
    {
        if (session.Busy) { message.Text = T("Update in progress. Try again shortly.","Đang cập nhật. Vui lòng thử lại sau."); return; }
        query.Text = "";
        selectedId = players[0].Id;
        if (session.Book != null) { _ = session.CaptureAsync(players); return; }
        pending = players;
        message.Text = T($"{players.Count} selected. Choose a list above or create one.",
            $"Đã chọn {players.Count} cầu thủ. Chọn hoặc tạo danh sách ở trên.");
        if (lists.ItemCount == 0) NewList();
        else lists.IsDropDownOpen = true;
    }

    void RenderBook()
    {
        root.IsEnabled = !session.Busy;
        if (session.Busy) { message.Text = T("Updating…","Đang cập nhật…"); return; }
        var book = session.Book;
        updating = true;
        try
        {
            lists.ItemsSource = session.Names;
            lists.SelectedItem = book?.Name;
        }
        catch (Exception ex) { message.Text = UserMessage.For(ex); return; }
        finally { updating = false; }
        if (book != null) pending = null;
        refresh.IsEnabled = add.IsEnabled = range.IsEnabled = book != null;
        columns.IsVisible = book != null;
        empty.IsVisible = book == null;
        message.Text = session.Message.Length > 0 ? session.Message :
            book == null ? T("Watchlists are stored locally.","Danh sách được lưu trên máy.") :
            T($"Last recorded {DateSetting.Format(book.Day)} · Monthly tracking while this list is active",
                $"Ghi nhận ngày {DateSetting.Format(book.Day)} · Tự cập nhật hàng tháng khi dùng danh sách này");
        Filter();
    }

    void Filter()
    {
        if (session.Book is not { } book) return;
        var visible = book.Players.Where(p => string.IsNullOrWhiteSpace(query.Text) ||
            PickerSearch.Hit(query.Text,p.Name,p.Latest.Club,p.Id)).OrderBy(p => p.Name).ToArray();
        updating = true;
        ToolGrid.SetItems(grid,visible);
        grid.SelectedItem = visible.FirstOrDefault(p => p.Id == selectedId) ?? visible.FirstOrDefault();
        updating = false;
        summary.Text = T($"{visible.Length} of {book.Players.Length} players",$"{visible.Length} / {book.Players.Length} cầu thủ");
        Detail();
    }

    void Open(TrackedPlayer p)
    {
        if (session.Find(p.Id) is { } player) open(player);
    }

    async void Pick()
    {
        if (session.Book is not { } book) return;
        var existing = book.Players.Select(p => p.Id).ToHashSet();
        var p = await PickerDialog.Show<PlayerRecord>(this,S("Choose player…"),q => session.Pool
            .Where(p => p.Id is > 0 && !existing.Contains(p.Id.Value) && PickerSearch.Hit(q,p.DisplayName,p.ClubName,p.Id))
            .Take(80).Select(p => ($"{p.DisplayName} · {p.ClubName} · {p.PositionSummary}",p)).ToArray());
        if (p != null) AddSelection([p]);
    }

    async void NewList()
    {
        string title = T("New watchlist","Danh sách theo dõi mới");
        var input = new TextBox { Watermark = T("Name this save or scenario","Tên bản lưu hoặc kịch bản"), MaxLength = 36 };
        var dialog = Dialog(title,input,T("Create","Tạo"),out var confirm);
        confirm.IsEnabled = false;
        input.TextChanged += (_,_) => confirm.IsEnabled = DevelopmentStore.Valid(input.Text ?? "") &&
            !lists.Items.OfType<string>().Contains(input.Text,StringComparer.CurrentCultureIgnoreCase);
        dialog.Opened += (_,_) => input.Focus();
        if (await dialog.ShowDialog<bool>(this) == true) await session.ActivateAsync(input.Text!,true,pending);
    }

    async void Remove()
    {
        if (Selected is not { } p) return;
        var question = Text(T($"Remove {p.Name} and delete their recorded history from this list?",
            $"Bỏ theo dõi {p.Name} và xóa lịch sử đã ghi của cầu thủ trong danh sách này?"));
        question.TextWrapping = TextWrapping.Wrap;
        var dialog = Dialog(S("Watchlist"),question,T("Remove","Bỏ theo dõi"),out _);
        if (await dialog.ShowDialog<bool>(this) == true) await session.RemoveAsync(p.Id);
    }

    static Window Dialog(string title,Control body,string action,out Button confirm)
    {
        var dialog = new Window { Title = title, Width = 390, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = UiKit.WindowBg };
        confirm = Btn(action,() => dialog.Close(true));
        confirm.Classes.Add("accent");
        confirm.IsDefault = true;
        var cancel = Btn(S("Cancel"),() => dialog.Close(false));
        cancel.IsCancel = true;
        dialog.Content = new StackPanel { Margin = new Thickness(14),Spacing = 12,
            Children = { body,Line("*,Auto,Auto",new Panel(),cancel,confirm) } };
        return dialog;
    }

    void Detail()
    {
        details.Children.Clear();
        remove.IsEnabled = Selected != null;
        if (Selected is not { } p)
        {
            details.Children.Add(Text(T("No players to show.","Không có cầu thủ để hiển thị.")));
            return;
        }
        selectedId = p.Id;
        var last = p.Latest;
        var first = p.Baseline(Months);
        var start = first?.Day ?? (Months == 0 ? p.Points[0].Day : last.Day.AddMonths(-Months));
        var points = p.Points.Where(x => x.Day >= start).ToArray();
        var name = UiKit.MetaLinkButton(Text(p.Name,true));
        name.IsEnabled = session.Find(p.Id) != null;
        name.Click += (_,_) => Open(p);
        ToolTip.SetTip(name,p.Name);
        string period = points.Length == 1 ? DateSetting.Format(last.Day) :
            $"{DateSetting.Format(points[0].Day)} — {DateSetting.Format(last.Day)}";
        details.Children.Add(Line("*,Auto",name,Text(period)));
        Control Stat(string title,int current,int? prior,IBrush color)
        {
            var label = Text(title);
            label.Foreground = color;
            var n = Text(current.ToString(),true);
            var change = Text(Delta(current-prior));
            change.Foreground = current == prior || !prior.HasValue ? UiKit.TextMuted :
                UiKit.Brush(current > prior ? "#4ADE80" : "#F87171");
            return new Border { Background = UiKit.SurfaceHeader, CornerRadius = new CornerRadius(4),
                Padding = new Thickness(9,7), Child = Line("*,Auto,Auto",label,n,change) };
        }
        var stats = Line("*,*,*",Stat("CA",last.Ca,first?.Ca,DevelopmentChart.Ca),
            Stat("PA",last.Pa,first?.Pa,DevelopmentChart.Pa),Stat("RCA",last.Rca,first?.Rca,DevelopmentChart.Rca));
        Grid.SetRow(stats,1);
        details.Children.Add(stats);
        bool edited = points.Any(x => x.Editor);
        var hint = Text(edited ? T("Editor activity","Có chỉnh sửa") : "");
        hint.Foreground = UiKit.Brush("#FBBF24");
        ToolTip.SetTip(hint,T("Includes observed rating edits or Undo. See the history for dates.",
            "Có thay đổi chỉ số hoặc hoàn tác đã ghi nhận. Xem ngày trong lịch sử."));
        details.RowDefinitions[2].Height = points.Length == 1 ? GridLength.Auto : new GridLength(1,GridUnitType.Star);
        Control chart;
        if (points.Length == 1)
        {
            var text = Text(T("One observation in this period.","Có một mốc ghi nhận trong giai đoạn này."));
            text.Foreground = UiKit.TextMuted;
            chart = Line("*,Auto",text,hint);
        }
        else
        {
            var selector = new ComboBox { Height = 26, MinHeight = 26, FontSize = 12, Width = 188,
                HorizontalAlignment = HorizontalAlignment.Left, SelectedIndex = -1,
                ItemsSource = new[] { "CA / PA / RCA" }.Concat(attributes.Select(ScoutingLabels.Attribute)).ToArray() };
            selector.SelectedIndex = metric;
            var host = new Border();
            void Plot()
            {
                if (selector.SelectedIndex < 0) return;
                metric = selector.SelectedIndex;
                host.Child = new DevelopmentChart(points,metric == 0 ? null : attributes[metric-1]);
            }
            selector.SelectionChanged += (_,_) => Plot();
            Plot();
            chart = UiKit.Card("",host,customTitle:selector,rightHeader:hint,fill:true);
        }
        Grid.SetRow(chart,2); details.Children.Add(chart);
        var tabs = UiKit.OptionTabs([(T("Attributes","Chỉ số"),Attributes(last,first)),
            (T("History","Lịch sử"),History(points))],tab,i=>tab=i,stretchContent:true);
        Grid.SetRow(tabs,3); details.Children.Add(tabs);
    }

    sealed record AttributeRow(string Name,int? Before,int? After)
    {
        public int? Change => After-Before;
    }
    Control Attributes(DevelopmentPoint last, DevelopmentPoint? first)
    {
        var table = ToolGrid.Create();
        var data = Enum.GetValues<PlayerAttribute>().Select(a => new AttributeRow(ScoutingLabels.Attribute(a),first?.Value(a),last.Value(a)))
            .OrderByDescending(x=>Math.Abs(x.Change ?? 0)).ThenBy(x=>x.Name).ToArray();
        table.Columns.Add(ToolGrid.StarText<AttributeRow>("Attribute",x=>x.Name,1,100,S("Attribute")));
        if (first != null) table.Columns.Add(ToolGrid.Number<AttributeRow>("Before",x=>x.Before?.ToString() ?? "—",68,
            first != null ? DateSetting.Format(first.Day) : T("No baseline for this period","Thiếu mốc đầu kỳ")));
        table.Columns.Add(ToolGrid.Number<AttributeRow>(first == null ? T("Rating","Điểm") : "After",x=>x.After?.ToString() ?? "—",64,DateSetting.Format(last.Day)));
        if (first != null) table.Columns.Add(ToolGrid.Number<AttributeRow>("Δ",x=>Delta(x.Change),50,T("Change","Thay đổi")));
        ToolGrid.EnableSort<AttributeRow>(table,new Dictionary<string,Func<AttributeRow,IComparable?>>
        {
            ["Attribute"]=x=>x.Name,["Before"]=x=>x.Before,[first == null ? T("Rating","Điểm") : "After"]=x=>x.After,["Δ"]=x=>x.Change
        });
        ToolGrid.SetItems(table,data);
        if (first != null || Months == 0) return table;
        var note = Text(T("No observation near the start of this period.","Chưa có mốc ghi nhận gần đầu giai đoạn này."));
        note.Margin = new Thickness(4,5);
        var panel = new DockPanel();
        DockPanel.SetDock(note,Dock.Top);
        panel.Children.Add(note); panel.Children.Add(table);
        return panel;
    }

    static DataGrid History(DevelopmentPoint[] points)
    {
        var table = ToolGrid.Create();
        table.CanUserSortColumns = false;
        table.Columns.Add(ToolGrid.Text<DevelopmentPoint>("Date",x=>DateSetting.Format(x.Day),102,S("Date")));
        table.Columns.Add(ToolGrid.StarText<DevelopmentPoint>("Club",Club,1,60,S("Club")));
        table.Columns.Add(ToolGrid.Number<DevelopmentPoint>("CA",x=>x.Ca.ToString(),48,S("Current Ability")));
        table.Columns.Add(ToolGrid.Number<DevelopmentPoint>("PA",x=>x.Pa.ToString(),48,S("Potential Ability")));
        table.Columns.Add(ToolGrid.Number<DevelopmentPoint>("RCA",x=>x.Rca.ToString(),50,"RCA"));
        table.Columns.Add(ToolGrid.Text<DevelopmentPoint>(T("Editor","Chỉnh sửa"),x=>x.Editor ? S("Yes") : "—",84,
            T("Editor activity observed","Có ghi nhận thay đổi qua editor"),"#FBBF24"));
        ToolGrid.SetItems(table,points.Reverse().ToArray());
        return table;
    }
}
