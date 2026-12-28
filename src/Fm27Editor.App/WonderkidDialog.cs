using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;
using static Fm27Editor.App.Loc;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    async Task ShowWonderkidAsync(PlayerRecord player, PlayerDraft draft)
    {
        var (attributes, positions) = draft.PreviewRatings();
        int ca = draft.Value(PlayerFields.All.Single(f => f.Id == "CA"));
        int pa = draft.Value(PlayerFields.All.Single(f => f.Id == "PA"));
        string? reason = informationDirty?.Invoke() == true ?
            T("Save or discard pending personal details first.", "Hãy lưu hoặc hủy thay đổi thông tin cá nhân trước.") :
            player.AttributeScale != 5 || ca is < 1 or > 200 || pa is < 1 or > 200 || attributes.Any(x => x > 100) ?
            T("Invalid ratings. Reload the player and check CA and PA.", "Chỉ số không hợp lệ. Hãy tải lại cầu thủ và kiểm tra CA, PA.") :
            !positions.Any(x => x is >= 2 and <= 20) ?
            T("Set a playing position first.", "Hãy chọn vị trí thi đấu trước.") : null;
        if (reason != null)
        {
            await NoticeDialog.Show(this, "Make a Wonderkid", reason);
            return;
        }
        var dialog = new WonderkidDialog(player.DisplayName, attributes, positions, ca, pa);
        if (await dialog.ShowDialog<WonderkidPlan?>(this) is not { } plan) return;
        if (selected?.Address != player.Address || selected.Id != player.Id ||
            !drafts.TryGetValue(player.Address, out var current) || !ReferenceEquals(current, draft))
        {
            status.Text = T("Player changed. Open the preview again.", "Cầu thủ đã thay đổi. Hãy mở lại bản xem trước.");
            return;
        }
        draft.StageWonderkid(plan);
        pendingSection = "Information";
        RenderEditor();
        UpdateScalarDraftState(player);
        status.Text = T("Wonderkid preview applied. Save changes to write to FM.",
            "Đã cập nhật bản nháp thần đồng. Chọn Lưu thay đổi để ghi vào FM.");
    }
}

internal sealed class WonderkidDialog : Window
{
    internal WonderkidPlan? Preview { get; private set; }

    public WonderkidDialog(string name, byte[] attributes, byte[] positions, int ca, int pa)
    {
        Title = $"{S("Make a Wonderkid")} · {name}";
        Width = 740;
        Height = 556;
        MinWidth = 620;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiKit.WindowBg;

        var choices = Enum.GetValues<PlayerPosition>().Where(p => positions[(int)p] is >= 2 and <= 20)
            .OrderByDescending(p => positions[(int)p]).ToArray();
        var position = new ComboBox { ItemsSource = choices.Select(p => $"{PositionLabels.Short(p)} · {positions[(int)p]}").ToArray(),
            SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var role = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        RoleDefinition[] roles = [];
        int minimum = Math.Max(ca, RcaCalculator.Calculate(attributes, positions));
        var target = Number(minimum, Math.Clamp(minimum + 15, 155, 200));
        var potential = Number(Math.Max(pa, minimum), Math.Max(185, Math.Max(pa, (int)target.Value!.Value)));
        var controls = new Grid { ColumnDefinitions = new("110,*,116,116"), ColumnSpacing = 8 };
        void Field(int col, string title, Control input)
        {
            var field = new StackPanel { Spacing = 4, Children = { Text(title), input } };
            Grid.SetColumn(field, col);
            controls.Children.Add(field);
        }
        Field(0, S("Position"), position);
        Field(1, S("Role"), role);
        Field(2, T("Target CA", "CA mục tiêu"), target);
        Field(3, T("Minimum PA", "PA tối thiểu"), potential);

        var summary = Text("");
        summary.Foreground = UiKit.TextPrimary;
        summary.FontWeight = FontWeight.SemiBold;
        var grid = ToolGrid.Create();
        grid.CanUserSortColumns = false;
        grid.Columns.Add(ToolGrid.StarText<WonderkidChange>("Attribute", c => ScoutingLabels.Attribute(c.Attribute),
            1.6, 120, S("Attribute"), "#F1F5F9", true));
        grid.Columns.Add(ToolGrid.StarText<WonderkidChange>(T("Group", "Nhóm"), c => S(PlayerAttributeInfo.GroupOf(c.Attribute).ToString()),
            1, 92, T("Attribute group", "Nhóm chỉ số")));
        grid.Columns.Add(ToolGrid.Number<WonderkidChange>(T("Weight", "Trọng số"), c => c.Weight.ToString("0.#", FormatCulture),
            90, T("Position weight in RCA", "Trọng số vị trí trong RCA")));
        grid.Columns.Add(ToolGrid.Number<WonderkidChange>(T("Before", "Trước"), c => c.Before.ToString(), 76, S("Before")));
        grid.Columns.Add(ToolGrid.Number<WonderkidChange>(T("After", "Sau"), c => c.After.ToString(), 76, S("After")));
        grid.Columns.Add(ToolGrid.Number<WonderkidChange>(T("Gain", "Tăng"), c => $"+{c.After-c.Before}", 64, T("Increase", "Mức tăng")));
        var apply = new Button { Content = T("Apply to draft", "Áp dụng vào bản nháp"), Classes = { "accent" } };
        var cancel = new Button { Content = S("Cancel"), IsCancel = true };
        var note = Text("");
        note.TextWrapping = TextWrapping.Wrap;
        var footer = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 8, Children = { note, cancel, apply } };
        Grid.SetColumn(cancel, 1);
        Grid.SetColumn(apply, 2);
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), Margin = new Thickness(12), RowSpacing = 10 };
        var card = UiKit.Card(T("Attribute changes", "Thay đổi chỉ số"), grid, rightHeader: summary, fill: true);
        Grid.SetRow(card, 1);
        Grid.SetRow(footer, 2);
        layout.Children.Add(controls);
        layout.Children.Add(card);
        layout.Children.Add(footer);
        Content = layout;

        void Refresh()
        {
            if (position.SelectedIndex < 0 || role.SelectedIndex < 0 || role.SelectedIndex > roles.Length ||
                target.Value == null || potential.Value == null)
            {
                summary.Text = "";
                note.Text = T("Enter CA and PA to preview.", "Nhập CA và PA để xem trước.");
                grid.ItemsSource = null;
                Preview = null;
                apply.IsEnabled = false;
                return;
            }
            var plan = Wonderkid.Create(attributes, positions, ca, pa, choices[position.SelectedIndex],
                (int)target.Value.Value, (int)potential.Value.Value, role.SelectedIndex == 0 ? null : roles[role.SelectedIndex - 1]);
            Preview = plan;
            summary.Text = $"RCA  {plan.BeforeRca} → {plan.Rca}       CA  {ca} → {plan.Ability}       PA  {pa} → {plan.Potential}";
            ToolGrid.SetItems(grid, plan.Changes.OrderByDescending(c => c.After - c.Before).ThenByDescending(c => c.Weight).ToArray());
            apply.IsEnabled = plan.Changes.Count != 0 || plan.Ability != ca || plan.Potential != pa;
            note.Text = plan.Rca < target.Value.Value ?
                T($"Achievable RCA: {plan.Rca}. Try another position.", $"RCA đạt được là {plan.Rca}. Có thể thử vị trí khác.") :
                !apply.IsEnabled ? T("No changes at these targets.", "Không có thay đổi với mục tiêu này.") :
                T($"{plan.Changes.Count} attributes · Age unchanged", $"{plan.Changes.Count} chỉ số · Giữ nguyên tuổi");
        }
        void LoadRoles()
        {
            if (position.SelectedIndex < 0) return;
            bool keeper = choices[position.SelectedIndex] == PlayerPosition.Goalkeeper;
            roles = RoleScores.All.Where(r => (r.Group == RoleGroup.Goalkeeper) == keeper).ToArray();
            role.ItemsSource = new[] { T("Position only", "Theo vị trí") }.Concat(roles.Select(r => $"{r.Code} · {ScoutingLabels.Role(r.Name)}")).ToArray();
            role.SelectedIndex = 0;
            Refresh();
        }
        position.SelectionChanged += (_, _) => LoadRoles();
        role.SelectionChanged += (_, _) => Refresh();
        target.ValueChanged += (_, _) => Refresh();
        potential.ValueChanged += (_, _) => Refresh();
        cancel.Click += (_, _) => Close();
        apply.Click += (_, _) => Close(Preview);
        LoadRoles();
    }

    static TextBlock Text(string text) => new() { Text = text, FontSize = 12, Foreground = UiKit.TextSecondary,
        VerticalAlignment = VerticalAlignment.Center };
    static NumericUpDown Number(int min, int value) => new() { Minimum = min, Maximum = 200, Value = value,
        FormatString = "0", Increment = 1, ClipValueToMinMax = true, HorizontalAlignment = HorizontalAlignment.Stretch };
}
