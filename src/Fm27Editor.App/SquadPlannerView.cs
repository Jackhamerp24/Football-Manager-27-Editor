using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Media;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using static Fm27Editor.App.Loc;

namespace Fm27Editor.App;

// The weak table owning this state is keyed by the club draft. Discard the scenario
// on a new data set, squad change or budget change, even when club IDs are reused.
internal sealed class PlannerState
{
    IReadOnlyList<PlayerRecord>? source;
    PlayerRecord[] roster = [];
    SquadPlan? plan;
    public SquadPlan Resolve(IReadOnlyList<PlayerRecord> pool, IReadOnlyList<PlayerRecord> squad, long? budget)
    {
        if (plan == null || source != pool || plan.Baseline.Budget != budget ||
            !roster.Select(p => p.Address).SequenceEqual(squad.Select(p => p.Address)))
        {
            source = pool;
            roster = squad.ToArray();
            plan = new SquadPlan(roster,budget);
        }
        return plan;
    }
}

internal sealed partial class SquadPlannerView : Grid
{
    readonly Window owner;
    readonly SquadPlan plan;
    readonly IReadOnlyList<PlayerRecord> pool;
    readonly Action<PlayerRecord> open;
    readonly Grid main = new() { ColumnDefinitions = new("1.1*,1*"), ColumnSpacing = 8 };
    readonly Border totals = new();
    readonly TextBlock notice = Label("");
    int active, tab;
    bool compact;


    public SquadPlannerView(Window owner, SquadPlan plan, IReadOnlyList<PlayerRecord> pool, Action<PlayerRecord> open)
    {
        this.owner = owner;
        this.plan = plan;
        this.pool = pool;
        this.open = open;
        RowDefinitions = new("Auto,Auto,Auto,Auto");
        RowSpacing = 8;
        var shape = new ComboBox { ItemsSource = SquadPlan.Formations, SelectedItem = plan.Formation, Height = 30,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        ToolTip.SetTip(shape, T("Formation","Sơ đồ"));
        shape.SelectionChanged += (_,_) =>
        {
            if (shape.SelectedItem is not string option || option == plan.Formation) return;
            plan.SetFormation(option);
            active = 0;
            Refresh();
        };
        var best = Button(T("Best XI","Đội hình tối ưu"), () => { plan.BestXI(); Refresh(); });
        best.Classes.Add("accent");
        ToolTip.SetTip(best,T("Reassign all 11 slots for the selected roles. Position rating must be at least 10.",
            "Xếp lại 11 vị trí theo vai trò đã chọn. Điểm vị trí tối thiểu là 10."));
        var reset = Button(T("Reset","Đặt lại"), () => { plan.Reset(); shape.SelectedItem = plan.Formation; active = tab = 0; Refresh(); });
        var add = Button(T("Add player","Thêm cầu thủ"), Pick);
        var heading = Label(T("Simulation","Mô phỏng"),UiKit.TextMuted,true);
        heading.HorizontalAlignment = HorizontalAlignment.Right;
        ToolTip.SetTip(heading,T("This plan never changes FM.", "Kế hoạch này không ghi vào FM."));
        Children.Add(Line("110,Auto,*,Auto,Auto,Auto",shape,best,heading,Button("Moneyball",Market),add,reset));
        SetRow(totals,1); SetRow(main,2); SetRow(notice,3);
        Children.Add(totals); Children.Add(main); Children.Add(notice);
        notice.Foreground = UiKit.Brush("#FBBF24");
        SizeChanged += (_,e) =>
        {
            bool small = e.NewSize.Width < 960;
            if (compact != small) { compact = small; Refresh(); }
        };
        AttachedToVisualTree += (_,_) => { owner.SizeChanged += Resize; ResizeToOwner(); };
        DetachedFromVisualTree += (_,_) => owner.SizeChanged -= Resize;
        Refresh();
    }
    void Resize(object? sender, SizeChangedEventArgs e) => ResizeToOwner();
    void ResizeToOwner()
    {
        double h = Math.Clamp(owner.ClientSize.Height - 331,440,780);
        if (plan.Totals != plan.Baseline) h -= 19;
        main.Height = h;
    }

    internal static Grid Line(string columns,params Control[] cells)
    {
        var g = new Grid { ColumnDefinitions = new(columns), ColumnSpacing = 8 };
        for (int i = 0; i < cells.Length; i++) { SetColumn(cells[i],i); g.Children.Add(cells[i]); }
        return g;
    }
    internal static TextBlock Label(string text, IBrush? ink = null, bool bold = false) => new()
    {
        Text = text, FontSize = 12, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center, Foreground = ink ?? UiKit.TextSecondary,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    static Button Button(string text, Action click)
    {
        var button = new Button { Content = text, FontSize = 12, Height = 30, Padding = new Thickness(9,0),
            HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Click += (_,_) => click();
        return button;
    }
    static string Money(long? n) => n is long v ? CurrencySetting.Format(v) : "—";
    static string Score(double? n) => n?.ToString("0.#",FormatCulture) ?? "—";
    string Position(int i) => PositionLabels.Short(plan.Slots[i].Position);

    Control Metric(string name, string before, string after, string tip)
    {
        var title = Label(name,UiKit.TextMuted);
        var now = Label(after, UiKit.TextPrimary,true);
        now.FontSize = 14;
        var prior = Label(T($"Before  {before}",$"Trước  {before}"),UiKit.TextMuted);
        prior.IsVisible = plan.Totals != plan.Baseline;
        var box = new StackPanel { Spacing = 3, Margin = new Thickness(10,6),
            Children = { title, now, prior } };
        ToolTip.SetTip(box,$"{tip}\n{before} → {after}");
        return box;
    }

    void Refresh()
    {
        ResizeToOwner();
        notice.IsVisible = false;
        var a = plan.Baseline;
        var b = plan.Totals;
        string xi = T("XI fit","Điểm đội hình");
        string depth = T("With cover","Có dự bị");
        string wages = T("Squad wages / wk","Lương đội / tuần");
        string funds = T("Transfer budget","Quỹ chuyển nhượng");
        totals.Background = UiKit.SurfaceHeader;
        totals.CornerRadius = new CornerRadius(4);
        totals.ClipToBounds = true;
        totals.Child = Line("1*,1*,1.4*,1.4*",
            Metric(xi,Score(a.XI),Score(b.XI),T("Mean role fit of a complete XI, adjusted for position familiarity.",
                "Điểm vai trò trung bình của đủ 11 người, có tính độ quen vị trí.")),
            Metric(depth,$"{a.Covered}/11",$"{b.Covered}/11",T("Each substitute covers one slot.","Mỗi cầu thủ dự bị chỉ được tính một lần.")),
            Metric(wages,Money(a.WeeklyWage),Money(b.WeeklyWage),T("Weekly contracts in this squad, including injured players. Loan splits excluded.",
                "Lương hợp đồng trong đội, gồm cả người bị thương. Chưa tính chia lương cho mượn.")),
            Metric(funds,Money(a.Budget),Money(b.Budget),T("Remaining budget plus sales minus purchases. Assumes full reinvestment.",
                "Ngân sách còn lại cộng phí bán và trừ phí mua. Giả định được dùng toàn bộ tiền bán.")));
        main.Children.Clear();
        var pitch = new PlannerPitch(plan,active,i => { active = i; tab = 0; Refresh(); }, Assign);
        var board = UiKit.Card(plan.Manual ? T("Custom XI","Tự xếp") : T("Starting XI","Đội hình chính"),pitch,
            rightHeader: Label($"{b.Filled}/11",UiKit.TextMuted),fill:true);
        main.Children.Add(board);
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        void Show(int index)
        {
            tab = index;
            host.Content = index switch { 1 => Depth(), 2 => Changes(), _ => Players(pitch) };
        }
        var pages = new[] { T("Players","Cầu thủ"),T("Depth","Chiều sâu"),T("Changes","Thay đổi") };
        var tabs = UiKit.OptionTabs(pages.Select(title => (title,(Control)new Panel())).ToArray(), tab,Show);
        var right = new DockPanel();
        DockPanel.SetDock(tabs,Dock.Top);
        right.Children.Add(tabs);
        right.Children.Add(host);
        SetColumn(right,1);
        main.Children.Add(right);
        Show(tab);
    }

    void Assign(int i,PlayerRecord player)
    {
        if (!plan.Assign(i,player))
        {
            notice.Text = T("Choose a compatible player with a position rating of at least 10 and complete role attributes.",
                "Chọn cầu thủ phù hợp, có điểm vị trí từ 10 và đủ chỉ số vai trò.");
            notice.IsVisible = true;
            return;
        }
        active = i; tab = 0; Refresh();
    }

    sealed record Option(PlayerRecord Player, int Slot, double? Fit);
    Control Players(PlannerPitch pitch)
    {
        int index = active;
        var slot = plan.Slots[index];
        var roles = SquadPlan.Roles(slot.Position);
        var role = new ComboBox { Height = 30, HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((name,_) => Label(name ?? "",UiKit.TextPrimary)),
            ItemsSource = roles.Select(r => $"{r.Code} · {ScoutingLabels.Role(r.Name)}").ToArray(),
            SelectedIndex = roles.ToList().IndexOf(slot.Role) };
        ToolTip.SetTip(role, ScoutingLabels.Role(slot.Role.Name));
        role.SelectionChanged += (_,_) =>
        {
            if (role.SelectedIndex < 0 || roles[role.SelectedIndex] == slot.Role) return;
            plan.SetRole(index,roles[role.SelectedIndex]);
            Refresh();
        };
        var source = plan.BaselineXI[index] is { } original && !plan.Available.Contains(original)
            ? original : plan.Starters[index] ?? plan.BaselineXI[index];
        var find = Button(T("Find similar","Tìm tương tự"), () => Scout(source));
        find.IsEnabled = source != null;
        ToolTip.SetTip(find,source?.DisplayName ?? T("Add a player to this slot first.","Hãy xếp một cầu thủ vào vị trí này trước."));
        var header = Line("Auto,*,Auto",Label(Position(index),UiKit.TextPrimary,true),role,find);
        var table = ToolGrid.Create();
        table.SelectionMode = DataGridSelectionMode.Single;
        var xi = plan.Starters.ToList();
        var options = plan.Available.Select(p => new Option(p,xi.IndexOf(p),plan.Fit(index,p)))
            .OrderByDescending(x => x.Slot == index).ThenByDescending(x => x.Fit).ThenBy(x => x.Player.DisplayName).ToArray();
        table.Columns.Add(ToolGrid.StarText<Option>("Player",x => x.Player.DisplayName,2,90,S("Player"),"#F1F5F9",true));
        if (!compact) table.Columns.Add(ToolGrid.Number<Option>("Age",x => x.Player.Age?.ToString() ?? "—",46,S("Age")));
        table.Columns.Add(ToolGrid.Text<Option>("XI",x => x.Slot < 0 ? "—" : Position(x.Slot),44,T("Starting position","Vị trí đá chính")));
        table.Columns.Add(ToolGrid.Number<Option>(Position(index),x => x.Player.Position(slot.Position).ToString(),48,S("Position")));
        table.Columns.Add(ToolGrid.Number<Option>(T("Fit","Điểm"),x => Score(x.Fit),57,
            T("Role score adjusted for position familiarity. Requires position ≥ 10.","Điểm vai trò theo độ quen vị trí. Yêu cầu điểm vị trí ≥ 10.")));
        if (!compact) table.Columns.Add(ToolGrid.Number<Option>(S("Wage"),x => Money(plan.PlannedWage(x.Player)),100,T("Weekly wage","Lương tuần")));
        Option? Picked() => table.SelectedItem as Option;
        var use = Button("", () =>
        {
            if (Picked() is not { } x) return;
            if (x.Slot == index) { plan.Assign(index,null); Refresh(); }
            else Assign(index,x.Player);
        });
        var injure = Button(T("Injured","Chấn thương"), () =>
        {
            if (Picked() is not { } x) return;
            plan.Simulate(new(x.Player,PlanAction.Injured)); Refresh();
        });
        var sell = Button(T("Sell","Bán"), () => { if (Picked() is { } x) Transfer(x.Player,false); });
        var link = UiKit.MetaLinkButton("");
        link.Click += (_,_) => { if (Picked() is { } x) open(x.Player); };
        void Selection()
        {
            var x = Picked();
            link.Content = Label(x?.Player.DisplayName ?? "—",UiKit.Brush("#C084FC"),true);
            use.Content = x?.Slot == index ? T("Bench","Dự bị") : T("Start","Đá chính");
            use.IsEnabled = x?.Fit != null;
            ToolTip.SetTip(use,x?.Fit == null ? T("Requires position ≥ 10 and known role attributes.","Cần điểm vị trí ≥ 10 và đủ chỉ số vai trò.") : use.Content);
            bool signing = plan.Changes.Any(c => c.Player == x?.Player && c.Action == PlanAction.Sign);
            sell.IsEnabled = injure.IsEnabled = x != null && !signing;
        }
        table.SelectionChanged += (_,_) => Selection();
        ToolGrid.EnableSort<Option>(table,new Dictionary<string,Func<Option,IComparable?>>
        {
            ["Player"] = x => x.Player.DisplayName, ["Age"] = x => x.Player.Age,
            ["XI"] = x => x.Slot, [Position(index)] = x => x.Player.Position(slot.Position),
            [T("Fit","Điểm")] = x => x.Fit, [S("Wage")] = x => plan.PlannedWage(x.Player)
        });
        EnableDrag(table,pitch);
        ToolGrid.SetItems(table,options);
        if (options.Length > 0) table.SelectedIndex = 0;
        Selection();
        table.DoubleTapped += (_,e) => { if (UiKit.OnRow(e) && Picked() is { } x) open(x.Player); };
        var footer = new WrapPanel { Children = { use,injure,sell } };
        injure.Margin = new Thickness(6,0);
        var panel = new Grid { RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 6 };
        SetRow(table,1); SetRow(link,2); SetRow(footer,3);
        panel.Children.Add(header); panel.Children.Add(table); panel.Children.Add(link); panel.Children.Add(footer);
        return panel;
    }

    // Only capture after the pointer starts moving horizontally. A click or
    // double-click must still go to the grid, and dropping outside cancels.
    void EnableDrag(DataGrid table,PlannerPitch pitch)
    {
        PlayerRecord? player = null;
        Point start = default;
        Border? ghost = null;
        void Clear()
        {
            if (ghost != null) main.Children.Remove(ghost);
            ghost = null;
            player = null;
            pitch.ClearHover();
        }
        table.AddHandler(PointerPressedEvent, (_,e) =>
        {
            Clear();
            if (!e.GetCurrentPoint(table).Properties.IsLeftButtonPressed || e.Source is not Visual v) return;
            var row = v as DataGridRow ?? v.FindAncestorOfType<DataGridRow>();
            if (row?.DataContext is not Option x) return;
            player = x.Player;
            start = e.GetPosition(main);
        },RoutingStrategies.Tunnel);
        table.AddHandler(PointerMovedEvent, (_,e) =>
        {
            if (player == null) return;
            if (!e.GetCurrentPoint(table).Properties.IsLeftButtonPressed) { Clear(); return; }
            var point = e.GetPosition(main);
            if (ghost == null)
            {
                if (Math.Abs(point.X-start.X) < 7) return;
                e.Pointer.Capture(table);
                ghost = new Border { Child = Label(player.DisplayName,UiKit.TextPrimary,true),
                    Padding = new Thickness(8,4), Background = UiKit.AccentSoft, IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    CornerRadius = new CornerRadius(4), ZIndex = 5, MaxWidth = 200 };
                main.Children.Add(ghost);
            }
            ghost.RenderTransform = new TranslateTransform(point.X+8,point.Y+8);
            pitch.Highlight(e.GetPosition(pitch),player);
            e.Handled = true;
        },RoutingStrategies.Tunnel);
        table.AddHandler(PointerReleasedEvent, (_,e) =>
        {
            var p = player;
            bool dragging = ghost != null;
            Clear();
            if (!dragging || p == null) return;
            int target = pitch.At(e.GetPosition(pitch));
            e.Pointer.Capture(null);
            e.Handled = true;
            if (target >= 0) Assign(target,p);
        },RoutingStrategies.Tunnel);
        table.PointerCaptureLost += (_,e) => { if (e.Source == table) Clear(); };
    }
}
