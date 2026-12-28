using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using static Fm27Editor.Core.Tests.DevelopmentFixtures;

namespace Fm27Editor.App.Tests;

[Collection("Theme")]
public sealed class DevelopmentWindowTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(),"fm-dev-ui-"+Guid.NewGuid().ToString("N"));
    static void Pump(Func<bool> done)
    {
        var timer=System.Diagnostics.Stopwatch.StartNew();
        do
        {
            AvaloniaTestThread.RunJobs();
            if (done()) return;
            Thread.Sleep(5);
        } while (timer.Elapsed < TimeSpan.FromSeconds(5));
        Assert.Fail("Waiting for the development window timed out.");
    }

    [Theory]
    [InlineData(810,AppLanguage.Vietnamese)]
    [InlineData(1040,AppLanguage.English)]
    [InlineData(1720,AppLanguage.Vietnamese)]
    public void TrackOnlyChosenPlayersAndReactToMonthlyTicksAndWrites(int width,AppLanguage language)
    {
        AvaloniaTestThread.Run(() =>
        {
            var store=new DevelopmentStore(root,[Manager()]);
            var old=LanguageSetting.Current;
            string? path=LanguageSetting.SettingPathOverride;
            var temp=Path.GetTempFileName();
            LanguageSetting.SettingPathOverride=temp;
            LanguageSetting.Set(language);
            var players=new[] {Player(1),Player(2,address:20000)};
            var day=new DateOnly(2026,12,16);
            int reads=0;
            var session=new DevelopmentSession(store,players,()=>day,a=>
            {
                reads++;
                return players.Single(p=>p.Address==a);
            },[50,70]);
            var w=new DevelopmentWindow(session,_=>{}) { Width=width,Opacity=0,ShowInTaskbar=false };
            try
            {
                w.Show();
                Pump(()=>w.IsVisible);
                session.Tick();
                Assert.Equal(0,reads);
                _=session.ActivateAsync("Test",true,[players[0]]);
                Pump(()=>!session.Busy);
                Assert.Equal("",session.Message);
                Assert.Equal(1,reads);
                var buttons=w.GetVisualDescendants().OfType<Button>().Where(b=>b.IsEffectivelyVisible && b.Content is string);
                foreach (var b in buttons)
                {
                    var pt=b.TranslatePoint(default,w)!.Value;
                    Assert.True(pt.X >= -1 && pt.X+b.Bounds.Width <= w.Bounds.Width+1);
                }
                session.Observe(20050,1);
                session.Tick();session.Tick();
                Assert.Equal(1,reads);
                players[0]=Player(1,125);
                session.Observe(10050,2);
                session.Tick();
                Pump(()=>!session.Busy);
                Assert.True(session.Book!.Players[0].Latest.Editor);
                Assert.Equal(2,reads);
                _=session.CaptureAsync(Enumerable.Range(2,DevelopmentBook.Limit).Select(id=>Player(id)).ToArray());
                Pump(()=>!session.Busy);
                Assert.NotEmpty(session.Message);
                Assert.Single(session.Book.Players);
                day=day.AddMonths(1);
                players[0]=Player(1,127);
                session.Tick();session.Tick();
                Pump(()=>!session.Busy);
                Assert.Equal(3,reads);
                Assert.False(session.Book.Players[0].Latest.Editor);
                Assert.Single(w.GetVisualDescendants().OfType<DevelopmentChart>());
                Assert.Equal(127,store.Load("Test").Players[0].Latest.Ca);
                day=day.AddMonths(-3);
                session.Tick();session.Tick();
                Pump(()=>!session.Busy);
                Assert.NotEmpty(session.Message);
                Assert.Equal(127,store.Load("Test").Players[0].Latest.Ca);
                session.Stop();
                session.Tick();
                Assert.Equal(3,reads);
            }
            finally
            {
                w.Close();
                LanguageSetting.Set(old);
                LanguageSetting.SettingPathOverride=path;
                File.Delete(temp);
            }
        });
    }

    [Fact]
    public async Task ChangingSaveDuringReadDoesNotCommitSnapshot()
    {
        var store=new DevelopmentStore(root,[Manager()]);
        var player=Player(1);
        DateOnly? day=new(2026,12,16);
        var session=new DevelopmentSession(store,[player],()=>day,_=> { day=null; return player; },[10]);
        await session.ActivateAsync("Test",true,[player]);
        Assert.Null(session.Book);
        Assert.Empty(store.Names());
        Assert.NotEmpty(session.Message);
    }

    [Fact]
    public async Task DuplicateIdCannotSilentlyTrackTheWrongRecord()
    {
        var store=new DevelopmentStore(root,[Manager()]);
        var players=new[]{Player(1),Player(1,address:40000)};
        var session=new DevelopmentSession(store,players,()=>new DateOnly(2026,12,16),_=>players[0],[10]);
        await session.ActivateAsync("Test",true,[players[0]]);
        Assert.Empty(session.Book!.Players);
        Assert.NotEmpty(session.Message);
    }
    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root,true);
    }
}
