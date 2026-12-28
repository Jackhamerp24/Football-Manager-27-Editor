using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.VisualTree;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App.Tests;

[Collection("Theme")]
public sealed class SquadPlannerLayoutTests
{
    static PlayerRecord Player(int id)
    {
        var p = new PlayerRecord
        {
            Gender = Fm27Editor.Core.Offsets.Gender.Men, Address = (ulong)id, Id = id, FirstName = "Long Given Name", LastName = $"Surname{id}",
            CurrentAbility = 120, PotentialAbility = 170, Height = 180, VtableRva = 0,
            CurrentReputation = 0, WorldReputation = 0, HomeReputation = 0, AskingPrice = 1500,
            Contract = new((ulong)id,100,null,null,null),
            AttributeScale = 5, RawAttributes = Enumerable.Repeat((byte)65, Enum.GetValues<PlayerAttribute>().Length).ToArray(),
            Personality = new byte[8], Positions = new byte[14]
        };
        if (id <= 2) p.Positions[0] = 20;
        else Array.Fill(p.Positions,(byte)20,1,13);
        return p;
    }

    [Fact]
    public void ScenarioDoesNotSurviveReloadOrBudgetChange()
    {
        var players = new[]{Player(1),Player(2)};
        var state = new PlannerState();
        var plan = state.Resolve(players,players,200);
        Assert.Same(plan,state.Resolve(players,players,200));
        Assert.NotSame(plan,state.Resolve(players,players,500));
        var refreshed = state.Resolve(players,players,500);
        Assert.NotSame(refreshed,state.Resolve(players.ToArray(),players,500));
    }

    [Theory]
    [InlineData(700,AppLanguage.Vietnamese)]
    [InlineData(900,AppLanguage.English)]
    [InlineData(1720,AppLanguage.Vietnamese)]
    public void PlanAndRecruitInBothLayouts(int width,AppLanguage language)
    {
        AvaloniaTestThread.Run(() =>
        {
            var pool = Enumerable.Range(1,25).Select(Player).ToArray();
            var plan = new SquadPlan(pool.Take(24),5000);
            var saved = LanguageSetting.Current;
            var path = LanguageSetting.SettingPathOverride;
            var temp = Path.GetTempFileName();
            LanguageSetting.SettingPathOverride = temp;
            var window = new Window { Width = width, Height = 820, Opacity = 0, ShowInTaskbar = false };
            try
            {
                LanguageSetting.Set(language);
                var ui = new SquadPlannerView(window,plan,pool,_=>{}) { Width = width };
                window.Content = new ScrollViewer { Content = ui };
                window.Show();
                void Pump() => AvaloniaTestThread.RunJobs();
                void Click(string en,string vi,Visual? root = null)
                {
                    var button = (root ?? ui).GetVisualDescendants().OfType<Button>()
                        .First(b => b.IsEffectivelyVisible && b.Content as string == Loc.T(en,vi));
                    Assert.True(button.IsEnabled);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump();
                }
                Pump();
                var formation = ui.GetVisualDescendants().OfType<ComboBox>().First();
                foreach (string shape in SquadPlan.Formations)
                {
                    formation.SelectedItem = shape;
                    Pump();
                    Assert.Equal(shape,plan.Formation);
                    var pitch = ui.GetVisualDescendants().OfType<PlannerPitch>().Single();
                    var tiles = pitch.Children.OfType<Border>().ToArray();
                    Assert.Equal(11,tiles.Length);
                    foreach (var tile in tiles)
                    {
                        Assert.True(tile.Bounds.Width > 45 && tile.Bounds.Height > 40);
                        Assert.True(tile.Bounds.Right <= pitch.Bounds.Width+1);
                        Assert.DoesNotContain(tiles, other => other != tile && other.Bounds.Intersects(tile.Bounds));
                    }
                }
                void Drag(Control from,Control to)
                {
                    var start = from.TranslatePoint(new Point(10,from.Bounds.Height/2),window)!.Value;
                    var end = to.TranslatePoint(new Point(to.Bounds.Width/2,to.Bounds.Height/2),window)!.Value;
                    var pointer = new Pointer(Pointer.GetNextFreeId(),PointerType.Mouse,true);
                    var pressed = new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed);
                    var moved = new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other);
                    var released = new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased);
                    from.RaiseEvent(new PointerPressedEventArgs(from,pointer,window,start,1,pressed,KeyModifiers.None));
                    from.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,from,pointer,window,end,2,moved,KeyModifiers.None));
                    from.RaiseEvent(new PointerReleasedEventArgs(from,pointer,window,end,3,released,KeyModifiers.None,MouseButton.Left));
                    Pump();
                }
                Border[] Cards() => ui.GetVisualDescendants().OfType<PlannerPitch>().Single().Children.OfType<Border>().ToArray();
                var first = plan.Starters[0];
                Drag(Cards()[0],Cards()[1]);
                Assert.Same(first,plan.Starters[1]);
                var row = ui.GetVisualDescendants().OfType<DataGridRow>().OrderBy(r => r.Bounds.Y).Skip(1).First();
                Drag(row,Cards()[1]);
                Assert.NotSame(first,plan.Starters[1]);
                Click("Best XI","Đội hình tối ưu");
                Click("Injured","Chấn thương");
                Assert.Single(plan.Changes);
                Click("Depth","Chiều sâu");
                Click("View options","Xem lựa chọn");
                Click("Find similar","Tìm tương tự");
                var search = window.OwnedWindows.Single();
                var timeout = System.Diagnostics.Stopwatch.StartNew();
                while (!search.GetVisualDescendants().OfType<DataGrid>().Any() && timeout.ElapsedMilliseconds < 5000)
                {
                    Thread.Sleep(5);
                    Pump();
                }
                var results = search.GetVisualDescendants().OfType<DataGrid>().Single();
                Assert.Single(results.ItemsSource.Cast<PlayerDna.Match>());
                results.SelectedIndex = 0;
                Click("Add to plan","Thêm vào kế hoạch",search);
                var transfer = window.OwnedWindows.Single();
                Click("Add to plan","Thêm vào kế hoạch",transfer);
                Assert.Equal(2,plan.Changes.Count);
                Assert.Equal(3500,plan.Totals.Budget);
                Click("Revert change","Hoàn tác thay đổi");
                Assert.Single(plan.Changes);
                Click("Reset","Đặt lại");
                Assert.Equal(plan.Baseline,plan.Totals);
                Assert.Empty(plan.Changes);
                Click("Moneyball","Moneyball");
                var market = Assert.IsType<MoneyballWindow>(window.OwnedWindows.Single());
                timeout.Restart();
                var candidates = market.GetVisualDescendants().OfType<DataGrid>().Single();
                while (candidates.SelectedItem == null && timeout.ElapsedMilliseconds < 4000)
                {
                    Thread.Sleep(5);
                    Pump();
                }
                Assert.Single(candidates.ItemsSource.Cast<MarketRow>());
                Click("Add to plan","Thêm vào kế hoạch",market);
                Click("Add to plan","Thêm vào kế hoạch",window.OwnedWindows.Single());
                Assert.Same(pool.Last(),Assert.Single(plan.Changes).Player);
            }
            finally
            {
                window.Close();
                LanguageSetting.Set(saved);
                LanguageSetting.SettingPathOverride = path;
                File.Delete(temp);
            }
        });
    }
}
