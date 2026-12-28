using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using static Fm27Editor.App.Loc;

namespace Fm27Editor.App;

internal sealed partial class SquadPlannerView
{
    Control Depth()
    {
        var table = ToolGrid.Create();
        table.SelectionMode = DataGridSelectionMode.Single;
        table.CanUserSortColumns = false;
        table.Columns.Add(ToolGrid.Text<int>("Pos",Position,47,S("Position")));
        if (!compact) table.Columns.Add(ToolGrid.Text<int>("Role",i => plan.Slots[i].Role.Code,75,S("Role")));
        table.Columns.Add(ToolGrid.StarText<int>(T("Starter","Đá chính"),i => plan.Starters[i]?.DisplayName ?? "—",1,80,S("Player"),"#F1F5F9",true));
        table.Columns.Add(ToolGrid.StarText<int>(T("Cover","Dự bị"),i => plan.Cover[i]?.DisplayName ?? "—",1,80,
            T("One distinct substitute per position","Mỗi vị trí một cầu thủ dự bị riêng")));
        table.Columns.Add(ToolGrid.Number<int>(T("Gap","Lệch"),i =>
            plan.Starters[i] is { } p && plan.Cover[i] is { } q ?
            (plan.Fit(i,q)-plan.Fit(i,p))?.ToString("+0.#;-0.#;0",FormatCulture) ?? "—" : "—",55,
            T("Substitute fit minus starter fit","Điểm dự bị trừ điểm đá chính")));
        ToolGrid.SetItems(table,Enumerable.Range(0,11).ToArray());
        table.SelectedIndex = active;
        void Edit() { if (table.SelectedItem is int i) { active = i; tab = 0; Refresh(); } }
        table.DoubleTapped += (_,e) => { if (UiKit.OnRow(e)) Edit(); };
        var button = Button(T("View options","Xem lựa chọn"),Edit);
        return WithFooter(table,button);
    }

    static Control WithFooter(Control table, Control footer)
    {
        var panel = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 8 };
        SetRow(footer,1);
        panel.Children.Add(table); panel.Children.Add(footer);
        return panel;
    }

    Control Changes()
    {
        var differences = Enumerable.Range(0,11).Where(i => plan.BaselineXI[i] != plan.Starters[i]).ToArray();
        if (plan.Changes.Count == 0 && differences.Length == 0)
            return Label(T("No changes to the squad.","Đội hình chưa thay đổi."),UiKit.TextMuted);
        var table = ToolGrid.Create();
        table.SelectionMode = DataGridSelectionMode.Single;
        table.Columns.Add(ToolGrid.StarText<PlanChange>("Player",x => x.Player.DisplayName,1,90,S("Player")));
        table.Columns.Add(ToolGrid.Text<PlanChange>(T("Action","Thao tác"),x => x.Action switch
        {
            PlanAction.Sign => T("In","Mua"),
            PlanAction.Sell => T("Out","Bán"),
            _ => T("Injured","Chấn thương")
        },93,T("Action","Thao tác")));
        table.Columns.Add(ToolGrid.Number<PlanChange>(T("Fee","Phí"),x => Money(x.Fee),111,T("Transfer fee","Phí chuyển nhượng")));
        if (!compact) table.Columns.Add(ToolGrid.Number<PlanChange>("Wage",x =>
            Money(x.Action == PlanAction.Sign ? x.WeeklyWage : SquadPlan.Wage(x.Player)),105,T("Weekly wage","Lương tuần")));
        var restore = Button(T("Revert change","Hoàn tác thay đổi"), () =>
        {
            if (table.SelectedItem is not PlanChange change) return;
            plan.Revert(change.Player);
            Refresh();
        });
        table.DoubleTapped += (_,e) => { if (UiKit.OnRow(e) && table.SelectedItem is PlanChange change) open(change.Player); };
        table.SelectionChanged += (_,_) => restore.IsEnabled = table.SelectedItem != null;
        ToolGrid.SetItems(table,plan.Changes.ToArray());
        if (plan.Changes.Count > 0) table.SelectedIndex = 0;
        var moves = ToolGrid.Create();
        moves.CanUserSortColumns = false;
        moves.Columns.Add(ToolGrid.Text<int>("Pos",Position,46,S("Position")));
        moves.Columns.Add(ToolGrid.StarText<int>(S("Before"),i => plan.BaselineXI[i]?.DisplayName ?? "—",1,84,S("Before")));
        moves.Columns.Add(ToolGrid.StarText<int>(S("After"),i => plan.Starters[i]?.DisplayName ?? "—",1,84,S("After"),"#F1F5F9",true));
        ToolGrid.SetItems(moves,differences);
        moves.DoubleTapped += (_,e) =>
        {
            if (UiKit.OnRow(e) && moves.SelectedItem is int i) { active = i; tab = 0; Refresh(); }
        };
        if (plan.Changes.Count == 0) return moves;
        if (differences.Length == 0) return WithFooter(table,restore);
        var split = new Grid { RowDefinitions = new("*,1.3*"), RowSpacing = 8 };
        var top = WithFooter(table,restore);
        split.Children.Add(top);
        SetRow(moves,1);
        split.Children.Add(moves);
        return split;
    }

    async void Market()
    {
        var current = plan.Available.Concat(plan.Changes.Select(c=>c.Player)).ToArray();
        var addresses = current.Select(p=>p.Address).ToHashSet();
        var ids = current.Select(p=>p.Id).Where(id=>id>0).ToHashSet();
        var candidates = pool.Where(p=>!addresses.Contains(p.Address) && !ids.Contains(p.Id)).ToArray();
        PlayerRecord? inspect = null;
        MoneyballWindow dialog = null!;
        dialog = new MoneyballWindow(candidates,current.FirstOrDefault()?.Gender ?? Fm27Editor.Core.Offsets.Gender.Men,
            p => { inspect = p; dialog.Close(); }, chosen => dialog.Close(chosen[0]),slot:plan.Slots[active]);
        void Detached(object? sender,Avalonia.VisualTreeAttachmentEventArgs e) => dialog.Close();
        DetachedFromVisualTree += Detached;
        try
        {
            var pick = await dialog.ShowDialog<PlayerRecord?>(owner);
            if (VisualRoot == null) return;
            if (inspect != null) open(inspect);
            else if (pick != null && CanRecruit(pick)) Transfer(pick,true);
        }
        finally { DetachedFromVisualTree -= Detached; }
    }

    async void Pick()
    {
        var p = await PickerDialog.Show<PlayerRecord>(owner,T("Add to plan","Thêm vào kế hoạch"),q =>
            pool.Where(p => PickerSearch.Hit(q,p.DisplayName,p.ClubName,p.Id) && CanRecruit(p))
                .Take(80).Select(p => ($"{p.DisplayName} · {p.ClubName} · {p.PositionSummary}",p)).ToArray());
        if (p != null && VisualRoot != null) Transfer(p,true);
    }
    bool CanRecruit(PlayerRecord p) => plan.CanAdd(p);

    async void Scout(PlayerRecord? player)
    {
        if (player == null) return;
        var dialog = new Window { Title = $"{T("Find similar","Tìm tương tự")} · {player.DisplayName}",
            Width = Math.Clamp(owner.ClientSize.Width - 70,810,1260), Height = Math.Clamp(owner.ClientSize.Height-60,540,820),
            MinWidth = 770, MinHeight = 450, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = UiKit.WindowBg };
        var excluded = plan.Available.Concat(plan.Changes.Select(x => x.Player)).Select(x => x.Address).ToHashSet();
        PlayerRecord? inspect = null;
        var dna = new PlayerDnaView(dialog,player,pool,
            p => { inspect = p; dialog.Close(); });
        dna.StartReplacement(plan.Slots[active],excluded,p => dialog.Close(p));
        dialog.Content = new ScrollViewer { Content = dna, Margin = new Thickness(10) };
        var pick = await dialog.ShowDialog<PlayerRecord?>(owner);
        if (VisualRoot == null) return;
        if (inspect != null) open(inspect);
        else if (pick != null && CanRecruit(pick)) Transfer(pick,true);
    }

    async void Transfer(PlayerRecord p,bool incoming)
    {
        string caption = incoming ? T("Simulate signing","Mô phỏng mua") : T("Simulate sale","Mô phỏng bán");
        var dialog = new Window { Title = caption, Width = 420, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = UiKit.WindowBg };
        string currency = CurrencySetting.Current.Code;
        TextBox Amount(long? pounds) => new() { Text = pounds.HasValue ? CurrencySetting.ToDisplay(pounds.Value).ToString("0") : "",
            Watermark = T("Unknown","Chưa rõ"), HorizontalContentAlignment = HorizontalAlignment.Right };
        var fee = Amount(p.DisplayAskingPrice);
        var wage = Amount(SquadPlan.Wage(p));
        var apply = Button(T("Add to plan","Thêm vào kế hoạch"), () => dialog.Close(true));
        apply.Classes.Add("accent");
        var cancel = Button(S("Cancel"), () => dialog.Close(false));
        cancel.IsCancel = true;
        var panel = new StackPanel { Margin = new Thickness(14), Spacing = 10 };
        panel.Children.Add(Label(p.DisplayName,UiKit.TextPrimary,true));
        panel.Children.Add(Line("*,175",Label(T("Transfer fee","Phí chuyển nhượng") + $" ({currency})"),fee));
        if (incoming) panel.Children.Add(Line("*,175",Label(T("Weekly wage","Lương tuần") + $" ({currency})"),wage));
        var warning = Label(T("Enter whole numbers or leave blank.","Nhập số nguyên hoặc để trống."),UiKit.Brush("#FBBF24"));
        static bool Valid(TextBox box) => string.IsNullOrWhiteSpace(box.Text) ||
            long.TryParse(box.Text.Trim(),System.Globalization.NumberStyles.None,FormatCulture,out long v) && v <= 999999999999999;
        static long? Value(TextBox box) => string.IsNullOrWhiteSpace(box.Text) ? null : CurrencySetting.FromDisplay(long.Parse(box.Text.Trim(),FormatCulture));
        void Validate()
        {
            apply.IsEnabled = Valid(fee) && (!incoming || Valid(wage));
            warning.IsVisible = !apply.IsEnabled;
        }
        fee.TextChanged += (_,_) => Validate();
        wage.TextChanged += (_,_) => Validate();
        Validate();
        panel.Children.Add(warning);
        panel.Children.Add(Line("*,Auto,Auto",new Panel(),cancel,apply));
        dialog.Content = panel;
        if (await dialog.ShowDialog<bool>(owner) != true || VisualRoot == null || !apply.IsEnabled) return;
        plan.Simulate(new(p,incoming ? PlanAction.Sign : PlanAction.Sell,Value(fee),incoming ? Value(wage) : null));
        tab = 2;
        Refresh();
    }
}
