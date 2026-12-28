using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App.Tests;

[Collection("Theme")]
public sealed class PlayerDnaLayoutTests
{
    static PlayerRecord Player(int id) => new()
    {
        Address = (ulong)id, Id = id, FirstName = "Extraordinarily Long", LastName = $"Player{id}",
        CurrentAbility = 120, PotentialAbility = 170, Height = 180, VtableRva = 0,
        CurrentReputation = 0, WorldReputation = 0, HomeReputation = 0,
        AttributeScale = 5, RawAttributes = Enumerable.Repeat((byte)65, Enum.GetValues<PlayerAttribute>().Length).ToArray(),
        Personality = new byte[8], Positions = [0,0,0,0,0,0,0,0,0,0,0,20,0,0]
    };

    [Theory]
    [InlineData(700, AppLanguage.Vietnamese)]
    [InlineData(900, AppLanguage.English)]
    [InlineData(1720, AppLanguage.Vietnamese)]
    public void CompareFromSearchAndResize(int width, AppLanguage language)
    {
        AvaloniaTestThread.Run(() =>
        {
            var old = LanguageSetting.Current;
            string? path = LanguageSetting.SettingPathOverride;
            string temp = Path.GetTempFileName();
            LanguageSetting.SettingPathOverride = temp;
            var window = new Window { Width = width, Height = 780, ShowInTaskbar = false, Opacity = 0 };
            try
            {
                LanguageSetting.Set(language);
                var players = new[] { Player(1), Player(2), Player(3) };
                PlayerRecord? opened = null;
                var ui = new PlayerDnaView(window, players[0], players, p => opened = p) { Width = width };
                window.Content = new ScrollViewer { Content = ui };
                window.Show();
                IEnumerable<T> All<T>() where T : Control => ui.GetVisualDescendants().OfType<T>().Where(x => x.IsEffectivelyVisible);
                void Wait(Func<bool> condition)
                {
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    do
                    {
                        AvaloniaTestThread.RunJobs();
                        if (condition()) return;
                        Thread.Sleep(5);
                    } while (timer.Elapsed < TimeSpan.FromSeconds(5));
                    Assert.Fail("Timed out waiting for DNA view.");
                }
                Button Action(string text) => All<Button>().First(b => b.Content as string == text);
                void Click(string text) => Action(text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i = 1; i <= 2; i++)
                {
                    Wait(() => All<TextBlock>().Any(t => t.Text == players[i-1].DisplayName));
                    Click(Loc.T("Find similar", "Tìm tương tự"));
                    Wait(() => All<DataGrid>().Any());
                    var table = All<DataGrid>().Single();
                    table.SelectedIndex = i - 1;
                    Click(Loc.T("Open player", "Mở cầu thủ"));
                    Assert.Same(players[i], opened);
                    Click(Loc.T("Compare", "So sánh"));
                }
                Wait(() => All<TextBlock>().Any(t => t.Text == players[2].DisplayName));
                Assert.False(Action(Loc.T("Add player", "Thêm cầu thủ")).IsEnabled);
                Assert.InRange(ui.Bounds.Width, width - 1, width + 1);
                foreach (var control in All<Button>().Cast<Control>().Concat(All<ComboBox>()))
                {
                    var origin = control.TranslatePoint(default, ui)!.Value;
                    Assert.InRange(origin.X, -1, ui.Bounds.Width);
                    Assert.True(origin.X + control.Bounds.Width <= ui.Bounds.Width + 1);
                }
                ui.Width = width > 1150 ? 900 : 1500;
                Wait(() => (ui.Bounds.Width >= 1150) != (width >= 1150));
                Click("×");
                Wait(() => Action(Loc.T("Add player", "Thêm cầu thủ")).IsEnabled);
            }
            finally
            {
                window.Close();
                LanguageSetting.Set(old);
                LanguageSetting.SettingPathOverride = path;
                File.Delete(temp);
            }
        });
    }
}
