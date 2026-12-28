using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Settings;
using static Fm27Editor.App.Loc;
using Dna = Fm27Editor.Core.Players.PlayerDna;

namespace Fm27Editor.App;

internal sealed partial class PlayerDnaView : StackPanel
{
    readonly Window owner;
    readonly PlayerRecord source;
    readonly IReadOnlyList<object> rows;
    readonly Action<PlayerRecord> open;
    readonly List<PlayerRecord> selected;
    readonly ContentControl body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    readonly Button add, toggle;
    readonly ComboBox position, role, scope;
    readonly PlayerPosition[] positions;
    readonly RoleDefinition[] roles;
    CancellationTokenSource? pending;
    bool searching;
    int detail;
    bool wide;
    Dna.Comparison? current;
    static IBrush Ink(int i) => UiKit.Brush(i switch { 0 => "#A78BFA", 1 => "#2DD4BF", _ => "#FBBF24" });

    public PlayerDnaView(Window owner, PlayerRecord source, IReadOnlyList<object> rows, Action<PlayerRecord> open)
    {
        this.owner = owner;
        this.source = source;
        this.rows = rows;
        this.open = open;
        selected = [source];
        Spacing = 8;
        bool keeper = Dna.Keeper(source);
        positions = Enum.GetValues<PlayerPosition>().Where(p => (p == PlayerPosition.Goalkeeper) == keeper).ToArray();
        roles = RoleScores.All.Where(r => (r.Group == RoleGroup.Goalkeeper) == keeper).ToArray();
        position = Choice(positions.Select(PositionLabels.Short), Array.IndexOf(positions, Dna.MainPosition(source)), S("Position"));
        role = Choice(roles.Select(r => $"{r.Code} · {ScoutingLabels.Role(r.Name)}"),
            Array.IndexOf(roles, roles.MaxBy(r => RoleScores.Evaluate(r, source))!), S("Role"));
        scope = Choice([T("All leagues", "Mọi giải đấu"), T("Same league", "Cùng giải")], 0,
            source.DivisionName.Length > 0 ? source.DivisionName : T("No league", "Chưa có giải đấu"));
        scope.IsEnabled = source.Division is { Address: > 0 };
        position.IsEnabled = !keeper;
        void RoleTip() { if (role.SelectedIndex >= 0) ToolTip.SetTip(role, ScoutingLabels.Role(roles[role.SelectedIndex].Name)); }
        RoleTip();
        role.SelectionChanged += (_, _) => RoleTip();
        add = ActionButton(T("Add player", "Thêm cầu thủ"), Pick);
        toggle = ActionButton("", () => { searching = !searching; Refresh(); });
        toggle.Background = UiKit.Accent;
        toggle.Foreground = Brushes.White;
        Children.Add(Line("78,*,144,Auto,Auto", position, role, scope, add, toggle));
        BuildFilters();
        Children.Add(filters);
        Children.Add(body);
        foreach (var box in new[] { position, role, scope })
            box.SelectionChanged += (_, _) => { if (VisualRoot != null) Refresh(); };
        SizeChanged += (_, e) =>
        {
            bool next = e.NewSize.Width >= 1150;
            if (wide == next) return;
            wide = next;
            if (!searching && current != null) body.Content = Overview(current, roles[role.SelectedIndex], positions[position.SelectedIndex]);
        };
        AttachedToVisualTree += (_, _) => Refresh();
        DetachedFromVisualTree += (_, _) => pending?.Cancel();
    }

    Action<PlayerRecord>? addToPlan;
    IReadOnlySet<ulong>? excludedFromSearch;
    internal void SetMarketRole(PlayerPosition pos, RoleDefinition selectedRole)
    {
        position.SelectedIndex = Array.IndexOf(positions,pos);
        role.SelectedIndex = Array.IndexOf(roles,selectedRole);
    }

    internal void StartReplacement(PlanSlot slot, IReadOnlySet<ulong> excluded, Action<PlayerRecord> choose)
    {
        position.SelectedIndex = Array.IndexOf(positions, slot.Position);
        role.SelectedIndex = Array.IndexOf(roles, slot.Role);
        excludedFromSearch = excluded;
        addToPlan = choose;
        mode.SelectedIndex = 1;
        searching = true;
    }

    static Grid Line(string columns, params Control[] items)
    {
        var grid = new Grid { ColumnDefinitions = new(columns), ColumnSpacing = 8 };
        for (int i = 0; i < items.Length; i++)
        {
            Grid.SetColumn(items[i], i);
            grid.Children.Add(items[i]);
        }
        return grid;
    }

    static TextBlock Label(string text, IBrush? ink = null, bool bold = false) => new()
    {
        Text = text, Foreground = ink ?? UiKit.TextSecondary, FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal
    };

    static Button ActionButton(string title, Action action)
    {
        var b = new Button { Content = title, Padding = new Thickness(10, 0), Height = 32, FontSize = 12 };
        b.Click += (_, _) => action();
        return b;
    }

    static ComboBox Choice(IEnumerable<string> options, int index, string hint)
    {
        var box = new ComboBox { ItemsSource = options.ToArray(), SelectedIndex = index, Height = 32,
            FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        ToolTip.SetTip(box, hint);
        return box;
    }

    async void Pick()
    {
        var other = await PickerDialog.Show<PlayerRecord>(owner, S("Choose player…"), q =>
            rows.OfType<PlayerRecord>().Where(p => selected.All(a => Dna.Compatible(a, p)) &&
                PickerSearch.Hit(q, p.DisplayName, p.ClubName, p.Id)).Take(100)
                .Select(p => ($"{p.DisplayName} · {p.ClubName} · {p.PositionSummary}", p)).ToList());
        if (other != null) Include(other);
    }

    void Include(PlayerRecord p)
    {
        if (selected.Count == 3 || selected.Contains(p)) return;
        selected.Add(p);
        searching = false;
        Refresh();
    }

    async void Refresh()
    {
        pending?.Cancel();
        using var operation = new CancellationTokenSource();
        pending = operation;
        var token = operation.Token;
        try
        {
            add.IsVisible = !searching;
            add.IsEnabled = selected.Count < 3;
            filters.IsVisible = searching;
            toggle.Content = searching ? T("Back to DNA", "Về DNA") : T("Find similar", "Tìm tương tự");
            if (role.SelectedIndex < 0 || position.SelectedIndex < 0) return;
            var r = roles[role.SelectedIndex];
            var pos = positions[position.SelectedIndex];
            bool league = scope.SelectedIndex == 1;
            current = null;
            var players = selected.ToArray();
            body.Content = Label(T("Calculating…", "Đang tính…"));
            if (searching)
            {
                await Search(r, pos, league, token);
                return;
            }
            var data = await Task.Run(() => Dna.Compare(players, rows.OfType<PlayerRecord>(), r, pos, league, token), token);
            if (!token.IsCancellationRequested) body.Content = Overview(current = data, r, pos);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { if (pending == operation) pending = null; }
    }

    static string Score(double? score) => score?.ToString("0.#", FormatCulture) ?? "—";
    static string Rank(double? rank) => rank.HasValue ? $"P{Math.Floor(rank.Value)}" : "—";

    Control Summary(Dna.Profile profile, int i, bool solo)
    {
        var p = profile.Player;
        var name = UiKit.MetaLinkButton(Label(p.DisplayName, Ink(i), true));
        name.Click += (_, _) => open(p);
        ToolTip.SetTip(name, p.DisplayName);
        var remove = ActionButton("×", () => { selected.Remove(p); Refresh(); });
        remove.Height = 22;
        remove.MinHeight = 0;
        remove.Padding = new Thickness(6, 0);
        remove.IsVisible = i > 0;
        ToolTip.SetTip(remove, T("Remove from comparison", "Bỏ khỏi so sánh"));
        var value = profile.Values[^1];
        var meter = new Grid { Height = 4, Background = UiKit.BorderControl };
        if (value.HasValue)
        {
            meter.ColumnDefinitions.Add(new ColumnDefinition(Math.Clamp(value.Value, 0, 100), GridUnitType.Star));
            meter.ColumnDefinitions.Add(new ColumnDefinition(Math.Max(0, 100 - value.Value), GridUnitType.Star));
            meter.Children.Add(new Border { Background = Ink(i) });
        }
        var info = string.Join(" · ", new[] { p.ClubName, p.PositionSummary, p.Age?.ToString() }.Where(s => !string.IsNullOrEmpty(s)));
        var meta = Label(info, UiKit.TextMuted);
        ToolTip.SetTip(meta, info);
        var ability = Label($"CA {Ability(p.CurrentAbility)}   PA {Ability(p.PotentialAbility)}");
        var fit = Label($"{Score(value)}   {Rank(profile.Percentiles[^1])}", Ink(i), true);
        ToolTip.SetTip(fit, T("Role score / 100 and percentile", "Điểm vai trò / 100 và phân vị"));
        if (solo && !wide)
            return new StackPanel { Spacing = 6, Margin = new Thickness(10, 5, 10, 8),
                Children = { Line("1*,2*,Auto,Auto", name, meta, ability, fit), meter } };
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(10, 5, 10, 5),
            Children = { Line("*,Auto", name, remove), meta, Line("*,Auto", ability, fit), meter } };
        if (solo)
        {
            void Fact(string label, string value) => panel.Children.Add(Line("*,Auto", Label(label, UiKit.TextMuted), Label(value)));
            meter.Margin = new Thickness(0, 2, 0, 10);
            Fact(S("Nationality"), p.NationalityName);
            Fact(S("League"), p.DivisionName);
            Fact(S("Asking Price"), p.DisplayAskingPrice is long cost ? CurrencySetting.Format(cost) : "—");
            foreach (var a in new[] { PlayerAttribute.LeftFoot, PlayerAttribute.RightFoot })
                Fact(ScoutingLabels.Attribute(a), Dna.Known(p, a) ? p.Attribute(a).ToString() : "—");
        }
        return panel;
        static string Ability(int value) => value > 0 ? value.ToString() : "—";
    }

    internal Control Overview(Dna.Comparison data, RoleDefinition r, PlayerPosition pos)
    {
        var profiles = data.Profiles;
        var people = profiles.Select((p,i) => Summary(p, i, profiles.Length == 1)).ToArray();
        Panel summary = wide ? new StackPanel() : Line(string.Join(",", profiles.Select(_ => "*")), people);
        if (wide) foreach (var person in people) summary.Children.Add(person);
        var code = Label(r.Code, UiKit.TextMuted);
        ToolTip.SetTip(code, $"{ScoutingLabels.Role(r.Name)} · n = {data.Samples[^1]}");
        var fit = UiKit.Card(T("Role score", "Điểm vai trò"), summary, rightHeader: code);
        var axes = Dna.Axes(source);
        var chart = UiKit.Card("Player DNA", new Radar(profiles, axes) { Height = 242 });
        var table = new StackPanel { Margin = new Thickness(10, 5) };
        var heading = Label(T("Score · rank", "Điểm · phân vị"), UiKit.TextMuted);
        ToolTip.SetTip(heading, T("Score out of 100. P90 means the 90th percentile. Ties share the midpoint.",
            "Điểm trên 100. P90 là phân vị thứ 90. Các điểm bằng nhau dùng thứ hạng trung bình."));
        table.Children.Add(Row(heading, profiles, j => profiles[j].Player.DisplayName, true));
        for (int i = 0; i < axes.Count; i++)
        {
            var title = Label(AxisName(axes[i]));
            var row = Row(title, profiles, j => $"{Score(profiles[j].Values[i])}   {Rank(profiles[j].Percentiles[i])}");
            ToolTip.SetTip(row, $"{string.Join(", ", axes[i].Fields.Select(ScoutingLabels.Attribute))} · n = {data.Samples[i]}");
            table.Children.Add(row);
        }
        var count = Label($"{PositionLabels.Short(pos)} · {data.Count.ToString("N0", FormatCulture)} " + T("players", "cầu thủ"), UiKit.TextMuted);
        ToolTip.SetTip(count, T("Position rating ≥ 15. Missing attributes are excluded per row.",
            "Điểm vị trí ≥ 15. Loại dữ liệu thiếu theo từng dòng."));
        var scores = UiKit.Card(T("Profile", "Chỉ số"), table, rightHeader: count);
        if (wide)
            return new StackPanel { Spacing = 8, Children = {
                Line("*,*", Line("*,*", fit, chart), scores),
                Line("*,*", Attributes(profiles, r), Hidden(profiles)) } };
        var tabs = UiKit.OptionTabs([
            (T("Role attributes", "Chỉ số vai trò"), Attributes(profiles, r)),
            (T("Hidden & personality", "Chỉ số ẩn và tính cách"), Hidden(profiles))
        ], detail, i => detail = i);
        return new StackPanel { Spacing = 8, Children = {
            fit,
            Line("*,*", chart, scores), tabs } };
    }

    static Control Row(TextBlock label, Dna.Profile[] profiles, Func<int,string> text, bool header = false, bool compact = false)
    {
        var cells = new List<Control> { label };
        for (int j = 0; j < profiles.Length; j++)
        {
            string value = text(j);
            string caption = value;
            if (header && profiles.Length > 1)
            {
                var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 1 && profiles.Count(p => p.Player.DisplayName.EndsWith(" " + parts[^1], StringComparison.Ordinal)) == 1)
                    caption = parts[^1];
            }
            var cell = Label(caption, header ? Ink(j) : UiKit.TextPrimary, header);
            cell.TextAlignment = TextAlignment.Right;
            if (header) ToolTip.SetTip(cell, value);
            cells.Add(cell);
        }
        string width = compact ? "0.85*" : "1.15*";
        return new Border { Height = compact ? 27 : 33, BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = Line((compact ? "1.55*," : "1.8*,") + string.Join(",", profiles.Select(_ => width)), cells.ToArray()) };
    }

    static Control Values(string title, Dna.Profile[] profiles, IEnumerable<(string Label, Func<PlayerRecord,int?> Read)> fields)
    {
        var panel = new StackPanel { Margin = new Thickness(10, 0, 10, 8) };
        panel.Children.Add(Row(Label(S("Attribute"), UiKit.TextMuted), profiles, j => profiles[j].Player.DisplayName, true, true));
        foreach (var (label, read) in fields)
        {
            var name = Label(label);
            ToolTip.SetTip(name, label);
            panel.Children.Add(Row(name, profiles, j => read(profiles[j].Player)?.ToString() ?? "—", compact: true));
        }
        return UiKit.Card(title, panel);
    }

    static Control Fields(string title, Dna.Profile[] profiles, IEnumerable<PlayerAttribute> fields) =>
        Values(title, profiles, fields.Select(a => (ScoutingLabels.Attribute(a),
            (Func<PlayerRecord,int?>)(p => Dna.Known(p, a) ? p.Attribute(a) : null))));

    static Control Attributes(Dna.Profile[] profiles, RoleDefinition r) =>
        Line("*,*", Fields(T("Primary · 60%", "Chính · 60%"), profiles, r.Primary),
            Fields(T("Secondary · 40%", "Phụ · 40%"), profiles, r.Secondary));

    static Control Hidden(Dna.Profile[] profiles) =>
        Line("*,*", Fields(T("Hidden", "Chỉ số ẩn"), profiles, Enum.GetValues<PlayerAttribute>().Where(a => PlayerAttributeInfo.GroupOf(a) == AttributeGroup.Hidden)),
            Values(S("Personality"), profiles, Enum.GetValues<PersonalityAttribute>().Select(a =>
                (S(a.ToString()), (Func<PlayerRecord,int?>)(p => p.PersonalityValue(a) is >= 1 and <= 20 ? p.PersonalityValue(a) : null)))));
}
