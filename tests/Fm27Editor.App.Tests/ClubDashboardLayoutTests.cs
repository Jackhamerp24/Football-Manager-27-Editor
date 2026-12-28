using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Settings;
using static Fm27Editor.Core.Tests.DevelopmentFixtures;

namespace Fm27Editor.App.Tests;

[Collection("Theme")]
public class ClubDashboardLayoutTests
{
    [Theory]
    [InlineData(560,AppLanguage.Vietnamese)]
    [InlineData(700,AppLanguage.Vietnamese)]
    [InlineData(940,AppLanguage.English)]
    [InlineData(1500,AppLanguage.English)]
    public void InspectBandsCoverAndStaff(int width,AppLanguage language)
    {
        AvaloniaTestThread.Run(() =>
        {
            var old=LanguageSetting.Current;
            var path=LanguageSetting.SettingPathOverride;
            var temp=Path.GetTempFileName();
            LanguageSetting.SettingPathOverride=temp;
            var window=new Window { Width=width,Height=850,Opacity=0,ShowInTaskbar=false };
            try
            {
                LanguageSetting.Set(language);
                int opened=0,review=0;
                var players=Enumerable.Range(1,14).Select(i=>Player(i,address:(ulong)i)).ToArray();
                var data=new ClubDashboard(20,[1],new(2026,12,16),players,[],
                    [Manager() with { Club=new(20,"Club","C"),JobCode=16,TeamAddress=1 }]);
                var ui=new ClubDashboardView(data,_=>opened++,_=>{},()=>review++) { Width=width };
                window.Content=new ScrollViewer { Content=ui };
                window.Show();
                void Pump()=>AvaloniaTestThread.RunJobs();
                Pump();
                Button[] Buttons()=>ui.GetVisualDescendants().OfType<Button>().Where(b=>b.IsEffectivelyVisible).ToArray();
                void Click(Button b)
                {
                    Assert.True(b.IsEnabled);
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump();
                    foreach(var button in Buttons())
                    {
                        var x=button.TranslatePoint(default,ui)!.Value.X;
                        Assert.InRange(x,-1,width+1-button.Bounds.Width);
                    }
                }
                var tabs=Buttons().Where(b=>b.Height==50).ToArray();
                Assert.Equal(4,tabs.Length);
                Click(Buttons().First(b=>b.Tag is ClubDashboard.Group && b.IsEnabled));
                Click(Buttons().Last());
                Click(Buttons().First(b=>b.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="Ada Example")));
                Assert.Equal(1,opened);
                Click(tabs[1]);
                Click(Buttons().First(b=>b.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="GK")));
                Click(tabs[2]);
                Click(tabs[3]);
                Click(Buttons().First(b=>b.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.EndsWith("→")==true)));
                Assert.Equal(1,review);
            }
            finally
            {
                window.Close();
                LanguageSetting.Set(old);
                LanguageSetting.SettingPathOverride=path;
                File.Delete(temp);
            }
        });
    }
}
