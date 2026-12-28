using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App.Tests;

[Collection("Theme")]
public class MoneyballWindowTests
{
    static PlayerRecord Player(int id)
    {
        var p = new PlayerRecord
        {
            Address=(ulong)id,Id=id,FirstName="Player "+id,VtableRva=0,Gender=Gender.Men,
            CurrentAbility=120,PotentialAbility=170,Height=180,CurrentReputation=0,WorldReputation=0,HomeReputation=0,
            Contract=new(1,id*100,null,null,null),AskingPrice=500,AttributeScale=5,
            RawAttributes=Enumerable.Repeat((byte)(30+id),Enum.GetValues<PlayerAttribute>().Length).ToArray(),
            Personality=new byte[8],Positions=new byte[14]
        };
        p.Positions[(int)PlayerPosition.Striker]=20;
        return p;
    }

    [Theory]
    [InlineData(850,AppLanguage.Vietnamese)]
    [InlineData(1130,AppLanguage.English)]
    [InlineData(1580,AppLanguage.Vietnamese)]
    public void RankingSelectionAndBrush(int width, AppLanguage lang)
    {
        AvaloniaTestThread.Run(() =>
        {
            var saved=LanguageSetting.Current;
            var path=LanguageSetting.SettingPathOverride;
            var temp=Path.GetTempFileName();
            LanguageSetting.SettingPathOverride=temp;
            LanguageSetting.Set(lang);
            var pool=Enumerable.Range(1,60).Select(Player).ToArray();
            IReadOnlyList<PlayerRecord>? watched=null;
            var window=new MoneyballWindow(pool,Gender.Men,_=>{},p=>watched=p,()=>null)
                {Width=width,Height=width==850?530:690,Opacity=0,ShowInTaskbar=false};
            try
            {
                window.Show();
                void Pump()=>AvaloniaTestThread.RunJobs();
                Pump();
                var grid=window.GetVisualDescendants().OfType<DataGrid>().Single();
                void Wait(int expected)
                {
                    var timeout=System.Diagnostics.Stopwatch.StartNew();
                    while ((grid.ItemsSource?.Cast<MarketRow>().Count()!=expected || grid.SelectedItem==null) && timeout.ElapsedMilliseconds<5000)
                    { Thread.Sleep(5); Pump(); }
                    Assert.Equal(expected,grid.ItemsSource!.Cast<MarketRow>().Count());
                }
                void Click(string en,string vi)
                {
                    var btn=window.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string==Loc.T(en,vi));
                    Assert.True(btn.IsEnabled);
                    btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump();
                }
                Wait(60);
                Assert.Contains(grid.GetVisualDescendants().OfType<MarketBar>(),b=>b.Bounds.Width>30);
                foreach(var b in window.GetVisualDescendants().OfType<Button>().Where(b=>b.IsEffectivelyVisible && b.Content is string))
                    Assert.InRange(b.TranslatePoint(default,window)!.Value.X,-1,width-b.Bounds.Width+1);
                var row=(MarketRow)grid.SelectedItem!;
                Click("Add to watchlist","Thêm vào theo dõi");
                Assert.Same(row.Player,Assert.Single(watched!));
                Click("Scatter plot","Biểu đồ phân tán");
                var plot=window.GetVisualDescendants().OfType<MarketPlot>().Single();
                Assert.True(plot.IsEffectivelyVisible);
                var start=plot.TranslatePoint(new Point(plot.Bounds.Width-1,plot.Bounds.Height-1),window)!.Value;
                var end=plot.TranslatePoint(new Point(plot.Bounds.Width*0.72,0),window)!.Value;
                var pointer=new Pointer(Pointer.GetNextFreeId(),PointerType.Mouse,true);
                var pressed=new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed);
                var released=new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased);
                plot.RaiseEvent(new PointerPressedEventArgs(plot,pointer,window,start,1,pressed,KeyModifiers.None));
                plot.RaiseEvent(new PointerReleasedEventArgs(plot,pointer,window,end,3,released,KeyModifiers.None,MouseButton.Left));
                Pump();
                Assert.InRange(grid.ItemsSource.Cast<MarketRow>().Count(),1,59);
                Click("Show ranking","Xem xếp hạng");
                Wait(60);
                var budget=window.GetVisualDescendants().OfType<TextBox>().Last(t=>t.Watermark==Loc.T("Any","Tất cả"));
                budget.Text="invalid";
                Pump();
                Assert.Null(grid.SelectedItem);
                budget.Text=CurrencySetting.ToDisplay(1000).ToString("0");
                Pump();
                Wait(10);
                Click("Player DNA","Player DNA");
                var dialog=window.OwnedWindows.Single();
                Assert.Single(dialog.GetVisualDescendants().OfType<PlayerDnaView>());
                dialog.Close();
                Pump();
            }
            finally
            {
                window.Close();
                LanguageSetting.Set(saved);
                LanguageSetting.SettingPathOverride=path;
                File.Delete(temp);
            }
        });
    }
}
