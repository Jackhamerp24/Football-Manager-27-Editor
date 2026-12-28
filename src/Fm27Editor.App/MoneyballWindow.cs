using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using static Fm27Editor.App.Loc;
using static Fm27Editor.App.SquadPlannerView;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    MoneyballWindow? marketWindow;
    void ShowMarket()
    {
        if (busy || backend.SaveChanged || backend.Data is not {} data)
        {
            status.Text = S("Load game first");
            return;
        }
        if (marketWindow == null)
        {
            var w = new MoneyballWindow(data.Players,SelectedPlayerGender() ?? Gender.Men,
                p => { ShowDetailTab(p); Activate(); }, ps => ShowDevelopment(ps), () => development?.Book);
            marketWindow = w;
            w.Closed += (_,_) => marketWindow = null;
            w.Show(this);
        }
        if (marketWindow.WindowState == WindowState.Minimized) marketWindow.WindowState = WindowState.Normal;
        marketWindow.Activate();
    }
}

internal sealed class MoneyballWindow : Window
{
    readonly IReadOnlyList<PlayerRecord> pool;
    readonly Func<DevelopmentBook?>? history;
    readonly MarketPlot plot = new();
    readonly DataGrid table = ToolGrid.Create();
    readonly ComboBox gender = Choice([S("Men"),S("Women")]);
    readonly ComboBox position = Choice(Enum.GetValues<PlayerPosition>().Select(PositionLabels.Short).ToArray());
    readonly ComboBox role = Choice([]);
    readonly ComboBox cost = Choice([T("Weekly wage","Lương tuần"),T("Asking price","Giá yêu cầu"),T("3-year estimate","Ước tính 3 năm")]);
    readonly ComboBox metric;
    readonly TextBox age = Input(), budget = Input();
    readonly TextBlock notice = Label("",UiKit.TextMuted);
    readonly TextBlock count = Label("",UiKit.TextMuted);
    readonly TextBlock profile = Label("",UiKit.TextPrimary,true);
    readonly TextBlock breakdown = Label("",UiKit.TextMuted);
    readonly TextBlock subtitle = Label("",UiKit.TextSecondary);
    readonly TextBlock empty = Label("",UiKit.TextMuted);
    readonly Button inspect, dna, action, reset;
    readonly Action<PlayerRecord> open;
    readonly Action<IReadOnlyList<PlayerRecord>> add;
    CancellationTokenSource? pending;
    MarketResult result = new([],0,0);
    bool updating, closed, scatter;
    readonly TextBlock comparison = Label("",UiKit.TextSecondary,true);
    readonly DataGridTemplateColumn bars = new();
    DataGridTemplateColumn mean = null!;
    double growthRange = 1;
    MarketRow? Selected => table.SelectedItem as MarketRow;
    PlayerPosition Pos => (PlayerPosition)position.SelectedIndex;

    public MoneyballWindow(IReadOnlyList<PlayerRecord> pool,Gender initial,Action<PlayerRecord> open,
        Action<IReadOnlyList<PlayerRecord>> add,Func<DevelopmentBook?>? history = null,PlanSlot? slot = null)
    {
        this.pool = pool;
        this.history = history;
        this.open = open;
        this.add = add;
        Title = "Moneyball";
        Width = 1130; Height = 690; MinWidth = 850; MinHeight = 530;
        Background = UiKit.WindowBg;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        gender.SelectedIndex = initial == Gender.Women ? 1 : 0;
        gender.IsEnabled = slot == null;
        position.SelectedIndex = (int)(slot?.Position ?? PlayerPosition.Striker);
        Roles(slot?.Role);
        var metrics = new List<string> { T("Current ability","Năng lực hiện tại"),T("Role fit","Điểm vai trò"),
            T("Potential","Tiềm năng") };
        if (history != null) metrics.Add(T("CA change · 6 mo","Tăng CA · 6 tháng"));
        metric = Choice(metrics.ToArray());
        metric.SelectedIndex = 1;
        var root = new Grid { RowDefinitions = new("Auto,Auto,*,Auto,Auto"),RowSpacing = 10,Margin = new Thickness(12) };
        Content = root;
        void Place(Control child,int i) { Grid.SetRow(child,i); root.Children.Add(child); }
        Place(Line("112,86,*,85,150,Auto",Field(T("Gender","Giới tính"),gender),Field(T("Position","Vị trí")+" ≥ 15",position),
            Field(S("Role"),role),Field(T("Max age","Tuổi tối đa"),age),
            Field(T("Max cost","Chi phí tối đa")+" ("+CurrencySetting.Current.Code+")",budget),
            Btn(T("Refresh","Cập nhật"),Refresh)),0);
        reset = Btn(T("Clear region","Bỏ vùng chọn"),plot.Reset);
        reset.IsEnabled = false;
        var switchView = Btn("",null);
        Place(Line("Auto,152,Auto,166,*,Auto,Auto",Label(T("Cost","Chi phí")),cost,Label(T("Compare","So sánh")),metric,subtitle,reset,switchView),1);
        var canvas = new Grid();
        empty.TextWrapping = TextWrapping.Wrap;
        empty.Margin = new Thickness(20);
        empty.TextAlignment = TextAlignment.Center;
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        canvas.Children.Add(plot);

        var graph = new Grid { RowDefinitions = new("*,Auto") };
        graph.Children.Add(canvas);
        var hint = Label(T("Drag to filter  ·  Click a point to inspect","Kéo để lọc  ·  Bấm vào điểm để xem"),UiKit.TextMuted);
        hint.Margin = new Thickness(10,5);
        Grid.SetRow(hint,1);
        graph.Children.Add(hint);
        var chart = UiKit.Card(T("Market","Thị trường"),graph,rightHeader:Label(T("● Above average","● Trên trung bình"),UiKit.Brush("#2DD4BF")),fill:true);
        var list = UiKit.Card(T("Value for money","Hiệu quả chi phí"),table,rightHeader:count,fill:true);
        var body = Line("1*,1.25*",chart,list);
        var container = new Grid { Children = { body,empty } };
        Place(container,2);
        void ViewMode()
        {
            chart.IsVisible = reset.IsVisible = scatter;
            bars.IsVisible = mean.IsVisible = !scatter;
            table.RowHeight = scatter ? 30 : 39;
            body.ColumnDefinitions = new(scatter?"1*,1.25*":"*");
            if (scatter) body.ColumnDefinitions[1].MinWidth = 450;
            Grid.SetColumn(list,scatter?1:0);
            switchView.Content = scatter ? T("Show ranking","Xem xếp hạng") : T("Scatter plot","Biểu đồ phân tán");
            if (!scatter && reset.IsEnabled) plot.Reset();
            if (scatter) { plot.Load(result.Rows); plot.Select(Selected); }
            else plot.Load([]);
            Footer();
        }
        switchView.Click += (_,_) => { scatter = !scatter; ViewMode(); };
        inspect = Btn(T("Profile","Hồ sơ"),() => { if (Selected is {} row) open(row.Player); });
        dna = Btn("Player DNA",Compare);
        action = Btn(slot == null ? S("Add to watchlist") : T("Add to plan","Thêm vào kế hoạch"),() =>
        {
            if (Selected is not {} row) return;
            add(slot == null ? table.SelectedItems.Cast<MarketRow>().Select(r => r.Player).ToArray() : [row.Player]);
        });
        inspect.VerticalAlignment = dna.VerticalAlignment = action.VerticalAlignment = VerticalAlignment.Center;
        action.Classes.Add("accent");
        if (slot != null) table.SelectionMode = DataGridSelectionMode.Single;
        var facts = new StackPanel { Spacing = 4,Children = { profile,comparison,breakdown } };
        Place(new Border { Background = UiKit.SurfaceHeader,Padding = new Thickness(10),
            Child = Line("*,Auto,Auto,Auto",facts,inspect,dna,action) },3);
        notice.TextWrapping = TextWrapping.Wrap;
        Place(notice,4);
        BuildTable();
        ViewMode();
        table.SelectionChanged += (_,_) => Detail();
        table.DoubleTapped += (_,e) => { if (UiKit.OnRow(e) && Selected is {} row) open(row.Player); };
        plot.Filter += subset => { reset.IsEnabled = subset != result.Rows; Display(subset); };
        plot.Pick += row => { table.SelectedItem = row; table.ScrollIntoView(row,null); };
        position.SelectionChanged += (_,_) => { Roles(); Refresh(); };
        foreach (var box in new[] { gender,role,cost,metric }) box.SelectionChanged += (_,_) => Refresh();
        foreach (var input in new[] { age,budget })
            input.PropertyChanged += (_,change) => { if (change.Property == TextBox.TextProperty) Refresh(); };
        Opened += (_,_) => Refresh();
        Closed += (_,_) => { closed = true; pending?.Cancel(); };
        Detail();
    }

    static ComboBox Choice(string[] items) => new() { ItemsSource = items,SelectedIndex = items.Length==0?-1:0,
        Height = 32,FontSize = 12,HorizontalAlignment = HorizontalAlignment.Stretch };
    static TextBox Input() => new() { Watermark = T("Any","Tất cả"),Height = 32,
        VerticalContentAlignment = VerticalAlignment.Center,FontSize = 12 };
    static Button Btn(string caption,Action? click)
    {
        var b = new Button { Content = caption,Height = 32,FontSize = 12,Padding = new Thickness(10,0),VerticalAlignment = VerticalAlignment.Bottom };
        if (click != null) b.Click += (_,_) => click();
        return b;
    }
    static Control Field(string name,Control input) => new StackPanel { Spacing = 4, Children = { Label(name,UiKit.TextMuted),input } };

    void Roles(RoleDefinition? preferred = null)
    {
        updating = true;
        var options = SquadPlan.Roles(Pos).ToArray();
        role.ItemsSource = options.Select(r => $"{r.Code} · {ScoutingLabels.Role(r.Name)}").ToArray();
        role.SelectedIndex = Math.Max(0,Array.FindIndex(options,r => r == preferred));
        updating = false;
    }

    void BuildTable()
    {
        string price = T("Cost","Chi phí"), score = T("Score","Điểm");
        string help = T("Difference from the mean of at least 5 other players within ±25% of cost.",
            "Chênh lệch so với trung bình của ít nhất 5 người khác có chi phí trong khoảng ±25%.");
        table.Columns.Add(ToolGrid.StarText<MarketRow>("Player",x=>x.Player.DisplayName,1.6,88,S("Player"),"#F1F5F9",true));
        table.Columns.Add(ToolGrid.StarText<MarketRow>("Club",x=>x.Player.ClubName,1,55,S("Club")));
        table.Columns.Add(ToolGrid.Number<MarketRow>("Age",x=>x.Player.Age?.ToString()??"—",42,S("Age")));
        table.Columns.Add(ToolGrid.Number<MarketRow>(price,x=>CurrencySetting.Format(x.Cost),105,price));
        bars.Header = ToolGrid.Header(T("Score vs. average","Điểm so với trung bình"),help,HorizontalAlignment.Left);
        bars.Width = new DataGridLength(2.3,DataGridLengthUnitType.Star);
        bars.MinWidth = 156;
        bars.CanUserSort = false;
        bars.CellTemplate = new FuncDataTemplate<MarketRow>((row,_) =>
        {
            var metricMode = (MarketMetric)metric.SelectedIndex;
            bool growth = metricMode == MarketMetric.Growth;
            return new MarketBar(row,growth?-growthRange:0,growth?growthRange:metricMode==MarketMetric.Role?100:200)
                { Margin = new Thickness(10,0) };
        });
        table.Columns.Add(bars);
        table.Columns.Add(ToolGrid.Number<MarketRow>(score,x=>x.Score.ToString("0.#",FormatCulture),55,score));
        string average = T("Average","Trung bình");
        mean = ToolGrid.Number<MarketRow>(average,x=>x.Edge is double edge?(x.Score-edge).ToString("0.#",FormatCulture):"—",82,help);
        table.Columns.Add(mean);
        table.Columns.Add(ToolGrid.Number<MarketRow>(T("Gap","Chênh"),x=>x.Edge?.ToString("+0.#;-0.#;0",FormatCulture)??"—",64,help));
        ToolGrid.EnableSort<MarketRow>(table,new Dictionary<string,Func<MarketRow,IComparable?>>
        {
            ["Player"]=x=>x.Player.DisplayName,["Club"]=x=>x.Player.ClubName,["Age"]=x=>x.Player.Age,
            [price]=x=>x.Cost,[score]=x=>x.Score,[T("Gap","Chênh")]=x=>x.Edge,[average]=x=>x.Score-x.Edge
        });
    }

    async void Refresh()
    {
        if (updating || closed || !IsVisible || role.SelectedIndex<0) return;
        pending?.Cancel();
        using var source = new CancellationTokenSource();
        pending = source;
        var token = source.Token;
        try
        {
            role.IsEnabled = metric.SelectedIndex == 1;
            result = new([],0,0);
            reset.IsEnabled = false;
            plot.Load([]);
            Display([]);
            notice.Text = "";
            subtitle.Text = "";
            empty.Text = T("Calculating…","Đang tính…");
            static long? Parse(string? raw) => string.IsNullOrWhiteSpace(raw) ? null :
                long.TryParse(raw.Trim(),System.Globalization.NumberStyles.None,FormatCulture,out long n) ? n : -1;
            long? years = Parse(age.Text), ceiling = Parse(budget.Text);
            if (years is <1 or >100 || ceiling is <0 or >999999999999999)
            {
                empty.Text = T("Use age 1–100 and a cost of up to 15 digits.","Nhập tuổi từ 1–100 và chi phí tối đa 15 chữ số.");
                return;
            }
            var q = new MarketQuery(gender.SelectedIndex==1?Gender.Women:Gender.Men,Pos,(MarketCost)cost.SelectedIndex,
                (MarketMetric)metric.SelectedIndex,SquadPlan.Roles(Pos)[role.SelectedIndex],(int?)years,
                ceiling.HasValue ? CurrencySetting.FromDisplay(ceiling.Value) : null);
            var book = q.Metric == MarketMetric.Growth ? history?.Invoke() : null;
            await Task.Delay(135,token);
            var data = await Task.Run(()=>Moneyball.Scan(pool,q,book,token),token);
            if (token.IsCancellationRequested || closed) return;
            result = data;
            growthRange = q.Metric == MarketMetric.Growth && data.Rows.Length>0 ? Math.Max(1,data.Rows.Max(x=>Math.Abs(x.Score))) : 1;
            if (scatter) plot.Load(data.Rows);
            Display(data.Rows);
            empty.Text = q.Metric == MarketMetric.Growth ?
                T("Select an active watchlist with observations six months apart, then refresh.",
                  "Chọn danh sách có dữ liệu cách nhau sáu tháng rồi cập nhật.") :
                T("No matches. Try another cost or position.","Không có kết quả. Hãy đổi chi phí hoặc vị trí.");
            int skipped = data.MissingCost + data.MissingMetric;
            subtitle.Text = skipped == 0 ? "" : T($"Missing data · {skipped:N0}",$"Thiếu dữ liệu · {skipped.ToString("N0",FormatCulture)}");
            subtitle.Foreground = UiKit.TextMuted;
            ToolTip.SetTip(subtitle,T($"Skipped {data.MissingCost} without a known cost and {data.MissingMetric} without a score.",
                $"Bỏ qua {data.MissingCost} người thiếu chi phí và {data.MissingMetric} người thiếu điểm."));
            Footer();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!closed && !token.IsCancellationRequested) empty.Text = UserMessage.For(ex); }
        finally { if (pending == source) pending = null; }
    }

    void Footer()
    {
        notice.Text = (scatter ? T("Logarithmic cost axis. ","Trục chi phí dùng thang logarit. ") :
            T("The marker shows the average of 5+ others within ±25% of cost. ",
              "Vạch dọc là điểm trung bình của ít nhất 5 người khác có chi phí trong khoảng ±25%. ")) +
            ((MarketCost)cost.SelectedIndex switch
            {
                MarketCost.Weekly => T("Weekly wages exclude loan splits.","Lương chưa tính phần CLB mượn trả."),
                MarketCost.Asking => T("Asking prices are not agreed fees.","Giá yêu cầu có thể khác phí thực tế."),
                _ => T("Estimate = asking price + 156 weeks of wages, before bonuses and fees.",
                    "Ước tính = giá yêu cầu + 156 tuần lương, chưa gồm thưởng và phụ phí.")
            });
    }

    void Display(MarketRow[] rows)
    {
        count.Text = reset.IsEnabled ? $"{rows.Length:N0} / {result.Rows.Length:N0}" : T($"{rows.Length:N0} players",$"{rows.Length.ToString("N0",FormatCulture)} cầu thủ");
        empty.IsVisible = result.Rows.Length==0;
        table.SelectedItem = null;
        ToolGrid.SetItems(table,rows);
        if (rows.Length>0) table.SelectedIndex = 0;
        Detail();
    }

    void Detail()
    {
        var r = Selected;
        inspect.IsEnabled = dna.IsEnabled = action.IsEnabled = r != null;
        plot.Select(r);
        profile.Text = r == null ? "—" : $"{r.Player.DisplayName}  ·  {r.Player.ClubName}  ·  {r.Player.PositionSummary}";
        breakdown.Text = comparison.Text = "";
        if (r == null) return;
        string Fee(MarketCost kind) => Moneyball.Cost(r.Player,kind) is {} n ? CurrencySetting.Format(n) : "—";
        string details = T($"Ask {Fee(MarketCost.Asking)}   ·   Weekly {Fee(MarketCost.Weekly)}   ·   3 years ≈ {Fee(MarketCost.ThreeYears)}",
            $"Giá {Fee(MarketCost.Asking)}   ·   Tuần {Fee(MarketCost.Weekly)}   ·   3 năm ≈ {Fee(MarketCost.ThreeYears)}");
        if (r.From != null) profile.Text += $"  ·  {DateSetting.Format(r.From)} – {DateSetting.Format(r.To)}" +
            (r.Edited ? T(" · Edited"," · Đã sửa") : "");
        breakdown.Text = details;
        ToolTip.SetTip(profile,profile.Text);
        ToolTip.SetTip(breakdown,details);
        string diff = Math.Abs(r.Edge??0).ToString("0.#",FormatCulture);
        comparison.Text = r.Edge switch
        {
            null => T("Too few players at a similar cost to compare.","Chưa đủ người có chi phí tương đương để so sánh."),
            > 0 => T($"{diff} points above the average of {r.Peers:N0} similarly priced players",
                     $"Cao hơn {diff} điểm so với trung bình của {r.Peers:N0} cầu thủ cùng tầm giá"),
            < 0 => T($"{diff} points below the average of {r.Peers:N0} similarly priced players",
                     $"Thấp hơn {diff} điểm so với trung bình của {r.Peers:N0} cầu thủ cùng tầm giá"),
            _ => T("Matches the group average.","Bằng trung bình của nhóm.")
        };
        ToolTip.SetTip(comparison,comparison.Text);
    }

    async void Compare()
    {
        if (Selected is not {} r) return;
        var dialog = new Window { Title = "Player DNA · "+r.Player.DisplayName,Width = Width-46,Height = Height-46,
            MinWidth = 770,MinHeight = 450,WindowStartupLocation = WindowStartupLocation.CenterOwner,Background = UiKit.WindowBg };
        PlayerRecord? target = null;
        var view = new PlayerDnaView(dialog,r.Player,pool,p=>{ target=p; dialog.Close(); });
        view.SetMarketRole(Pos,SquadPlan.Roles(Pos)[role.SelectedIndex]);
        dialog.Content = new ScrollViewer { Content=view,Margin=new Thickness(10) };
        await dialog.ShowDialog(this);
        if (!closed && target != null) open(target);
    }
}
