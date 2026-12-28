using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using static Fm27Editor.App.Loc;
using Dna = Fm27Editor.Core.Players.PlayerDna;
using Match = Fm27Editor.Core.Players.PlayerDna.Match;

namespace Fm27Editor.App;

internal sealed partial class PlayerDnaView
{
    readonly StackPanel filters = new() { Spacing = 6 };
    readonly ComboBox mode = Choice([T("Similar style", "Cùng phong cách"), T("Ready replacement", "Thay thế ngay")], 0,
        T("Style compares strengths relative to each player's average. Replacement measures shortfalls and requires position ≥ 15.",
        "Phong cách so với trung bình của từng người. Thay thế tính điểm còn thiếu và yêu cầu vị trí ≥ 15."));
    readonly TextBox age = Input(), price = Input();
    readonly TextBox[] weights = [Input("60"), Input("20"), Input("10"), Input("10")];

    static TextBox Input(string? value = null) => new() { Text = value, Height = 32, FontSize = 12,
        Watermark = T("Any", "Tất cả"), VerticalContentAlignment = VerticalAlignment.Center };

    void BuildFilters()
    {
        static Control Field(string caption, Control control) =>
            new StackPanel { Spacing = 3, Children = { Label(caption, UiKit.TextMuted), control } };
        var criteria = Line("1.3*,0.7*,1.4*", Field(T("Search mode", "Kiểu tìm"), mode),
            Field(T("Max age", "Tuổi tối đa"), age),
            Field(T("Max asking price", "Giá yêu cầu tối đa") + $" ({CurrencySetting.Current.Code})", price));
        var names = new[] { T("Attributes", "Chỉ số"), S("Position"), T("Feet", "Hai chân"), T("Traits", "Đặc điểm") };
        var options = Line("*,*,*,*", weights.Select((box,i) => Field(names[i], box)).ToArray());
        options.Margin = new Thickness(10, 6, 10, 10);
        filters.Children.Add(criteria);
        filters.Children.Add(UiKit.Card(T("Search weights", "Trọng số tìm kiếm"), options,
            rightHeader: Label(source.DisplayName, UiKit.TextMuted)));
        mode.SelectionChanged += (_, _) => { if (searching) Refresh(); };
        foreach (var input in weights.Append(age).Append(price))
            input.TextChanged += (_, _) => { if (searching) Refresh(); };
    }

    async Task Search(RoleDefinition r, PlayerPosition pos, bool league, CancellationToken token)
    {
        static long? Read(TextBox box) => string.IsNullOrWhiteSpace(box.Text) ? null :
            long.TryParse(box.Text.Trim(), System.Globalization.NumberStyles.None, FormatCulture, out long number) ? number : -1;
        var ceiling = Read(price);
        var years = Read(age);
        var w = weights.Select(x => Read(x) ?? -1).ToArray();
        string? message = years is < 1 or > 100 ? T("Enter an age from 1 to 100.", "Nhập tuổi từ 1 đến 100.") :
            ceiling is < 0 or > 999999999999999 ? T("Enter a price using up to 15 digits.", "Nhập giá tối đa 15 chữ số.") :
            w.Any(x => x is < 0 or > 100) || w[0] == 0 ?
                T("Use weights from 0 to 100, with at least 1 for attributes.", "Nhập trọng số từ 0 đến 100, riêng chỉ số tối thiểu 1.") :
            r.Primary.Concat(r.Secondary).Any(a => !Dna.Known(source, a)) ?
                T("Missing role attributes. Choose another role.", "Thiếu chỉ số cho vai trò này. Hãy chọn vai trò khác.") : null;
        if (message != null) { body.Content = Label(message); return; }
        var factors = new Dna.Weights((int)w[0], (int)w[1], (int)w[2], (int)w[3]);
        long? pounds = ceiling.HasValue ? CurrencySetting.FromDisplay(ceiling.Value) : null;
        bool replacement = mode.SelectedIndex == 1;
        await Task.Delay(160, token);
        var pool = rows.OfType<PlayerRecord>();
        if (excludedFromSearch is { } excluded) pool = pool.Where(p => !excluded.Contains(p.Address));
        var results = await Task.Run(() => Dna.Find(source, pool, r, pos,
            replacement, factors, (int?)years, pounds, league, token), token);
        if (token.IsCancellationRequested) return;
        body.Content = results.Count == 0 ? Label(T("No matches. Try widening the filters.",
            "Không tìm thấy cầu thủ. Hãy nới điều kiện tìm.")) : Results(results, r, pos);
    }

    internal Control Results(IReadOnlyList<Match> results, RoleDefinition r, PlayerPosition pos)
    {
        static string Difference(PlayerAttribute? field, int delta) =>
            field.HasValue ? $"{delta:+0;-0} {ScoutingLabels.Attribute(field.Value)}" : "—";
        var grid = ToolGrid.Create();
        grid.Height = 406;
        grid.SelectionMode = DataGridSelectionMode.Single;
        grid.Columns.Add(ToolGrid.StarText<Match>("Player", m => m.Player.DisplayName, 1.4, 102, S("Player"), "#F1F5F9", true));
        grid.Columns.Add(ToolGrid.StarText<Match>("Club", m => string.IsNullOrEmpty(m.Player.ClubName) ? "—" : m.Player.ClubName, 1, 70, S("Club")));
        grid.Columns.Add(ToolGrid.Number<Match>("Age", m => m.Player.Age?.ToString() ?? "—", 45, S("Age")));
        grid.Columns.Add(ToolGrid.Number<Match>(PositionLabels.Short(pos), m => m.Position.ToString(), 48, S("Position")));
        grid.Columns.Add(ToolGrid.Number<Match>(T("Match", "Khớp"), m => Score(m.Similarity) + "%", 64,
            T("Weighted similarity", "Độ tương đồng theo trọng số"), m => m.MissingTraits ?
                T("Traits unavailable and excluded", "Không có dữ liệu đặc điểm, đã bỏ qua") : null));
        grid.Columns.Add(ToolGrid.Number<Match>(S("Role"), m => Score(m.RoleScore), 62, ScoutingLabels.Role(r.Name)));
        grid.Columns.Add(ToolGrid.Number<Match>(T("Price", "Giá"), m =>
            m.Player.DisplayAskingPrice is long value ? CurrencySetting.Format(value) : "—", 110, S("Asking Price")));
        grid.Columns.Add(ToolGrid.StarText<Match>(T("Gain", "Hơn"), m => Difference(m.Gain, m.GainBy), 1.2, 92,
            T("Biggest gain", "Chênh lệch tốt nhất"), "#4ADE80"));
        grid.Columns.Add(ToolGrid.StarText<Match>(T("Loss", "Kém"), m => Difference(m.Loss, m.LossBy), 1.2, 92,
            T("Biggest loss", "Chênh lệch kém nhất"), "#FB7185"));
        var compare = ActionButton(T("Compare", "So sánh"), () => { if (grid.SelectedItem is Match m) Include(m.Player); });
        var view = ActionButton(T("Open player", "Mở cầu thủ"), () => { if (grid.SelectedItem is Match m) open(m.Player); });
        var sign = ActionButton(T("Add to plan", "Thêm vào kế hoạch"), () =>
        {
            if (grid.SelectedItem is Match m) addToPlan?.Invoke(m.Player);
        });
        sign.IsVisible = addToPlan != null;
        sign.IsEnabled = compare.IsEnabled = view.IsEnabled = false;
        grid.SelectionChanged += (_, _) =>
        {
            sign.IsEnabled = view.IsEnabled = grid.SelectedItem != null;
            compare.IsEnabled = grid.SelectedItem is Match m && selected.Count < 3 && selected.All(p => Dna.Compatible(p, m.Player));
        };
        if (selected.Count == 3) ToolTip.SetTip(compare, T("Remove a player in DNA first.", "Hãy bỏ bớt một cầu thủ ở DNA."));
        grid.DoubleTapped += (_, e) => { if (UiKit.OnRow(e) && grid.SelectedItem is Match m) open(m.Player); };
        ToolGrid.EnableSort<Match>(grid, new Dictionary<string, Func<Match,IComparable?>>
        {
            ["Player"] = m => m.Player.DisplayName, ["Club"] = m => string.IsNullOrEmpty(m.Player.ClubName) ? "—" : m.Player.ClubName,
            ["Age"] = m => m.Player.Age, [PositionLabels.Short(pos)] = m => m.Position,
            [T("Match", "Khớp")] = m => m.Similarity, [S("Role")] = m => m.RoleScore,
            [T("Price", "Giá")] = m => m.Player.DisplayAskingPrice,
            [T("Gain", "Hơn")] = m => m.GainBy, [T("Loss", "Kém")] = m => m.LossBy
        });
        ToolGrid.SetItems(grid, results);
        var count = Label(T($"Top {results.Count} matches", $"{results.Count} cầu thủ phù hợp nhất"), UiKit.TextMuted);
        return new StackPanel { Spacing = 6, Children = { Line("*,Auto,Auto,Auto", count, view, compare, sign), grid } };
    }
}
