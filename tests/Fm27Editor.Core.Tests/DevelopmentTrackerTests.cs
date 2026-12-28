using Fm27Editor.Core.Players;
using static Fm27Editor.Core.Tests.DevelopmentFixtures;

namespace Fm27Editor.Core.Tests;

public sealed class DevelopmentTrackerTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(),"fm-dev-"+Guid.NewGuid().ToString("N"));
    static readonly DateOnly Day = new(2026,12,16);
    static DevelopmentBook Empty => new("career","First",Day,[]);
    static HashSet<int> NoEdit => [];
    [Fact]
    public void FirstDayPreservesOpeningAndLastRatingWithoutInventingPriorHistory()
    {
        var b = Empty.Capture(Day,[Player(1)],NoEdit,true);
        Assert.Null(b.Players.Single().Baseline(0));
        b = b.Capture(Day,[Player(1)],NoEdit);
        Assert.Single(b.Players[0].Points);
        b = b.Capture(Day,[Player(1,125)],new HashSet<int>{1});
        b = b.Capture(Day,[Player(1,120)],NoEdit);
        var p = b.Players[0];
        Assert.Equal(2,p.Points.Length);
        Assert.True(p.Latest.Editor);
        Assert.Equal(120,p.Latest.Ca);
        Assert.Equal(100,p.Baseline(0)!.Ca);
        Assert.Null(p.Baseline(3));
    }

    [Theory]
    [InlineData(3,109)]
    [InlineData(6,106)]
    [InlineData(12,100)]
    public void CompareOnlyMeasuredCalendarDates(int months,int expected)
    {
        var b=Empty;
        for (int i=0;i<=12;i++)
            b=b.Capture(Day.AddMonths(i),[Player(1,(short)(100+i))],NoEdit,true);
        Assert.Equal(expected,b.Players.Single().Baseline(months)!.Ca);
        Assert.Equal(13,b.Players[0].Points.Length);
        Assert.False(b.Players[0].Latest.Editor);
    }

    [Fact]
    public void GapsAndEarlierSavesDoNotCreateFakeChanges()
    {
        var b=Empty.Capture(Day,[Player(1)],NoEdit,true)
            .Capture(Day.AddMonths(11),[Player(1,115)],NoEdit);
        Assert.Null(b.Players[0].Baseline(3));
        Assert.Null(b.Players[0].Baseline(12));
        Assert.Throws<InvalidOperationException>(() => b.Capture(Day,[Player(1)],NoEdit));
    }

    [Fact]
    public void SameIdDifferentPersonAndUntrackedPeopleAreIgnored()
    {
        var b=Empty.Capture(Day,[Player(1)],NoEdit,true)
            .Capture(Day.AddDays(1),[Player(1,150,name:"Bob"),Player(2)],NoEdit);
        Assert.Equal(100,Assert.Single(b.Players).Latest.Ca);
        b=b.Capture(Day.AddDays(2),[Player(1,120,99999)],NoEdit);
        Assert.Equal(120,b.Players[0].Latest.Ca);
    }

    [Fact]
    public void MissingAttributeIsNotAssignedOne()
    {
        var p=Player(1);
        p.RawAttributes[(int)PlayerAttribute.Finishing]=0;
        var point=DevelopmentPoint.Read(p,Day,false);
        Assert.Null(point.Value(PlayerAttribute.Finishing));
        Assert.Equal(12,point.Value(PlayerAttribute.Pace));
    }

    [Fact]
    public void StorageIsBoundedAndKeepsObservedEditsWhenCompacting()
    {
        var b=Empty;
        for (int i=0;i<=120;i++)
            b=b.Capture(Day.AddDays(i),[Player(1)],i==2 ? new HashSet<int>{1} : NoEdit,true);
        Assert.InRange(b.Players[0].Points.Length,4,6);
        Assert.True(b.Players[0].Points[0].Editor);
        Assert.Equal(Day.AddDays(120),b.Players[0].Latest.Day);
        Assert.Throws<InvalidOperationException>(() => Empty.Capture(Day,
            Enumerable.Range(1,201).Select(i=>Player(i)),NoEdit,true));
    }

    [Fact]
    public void LocalBooksAreSeparatedByManagersAndNameWithoutProcessAddresses()
    {
        var store=new DevelopmentStore(root,[Manager(1),Manager(2)]);
        var other=new DevelopmentStore(root,[Manager(3)]);
        var b=new DevelopmentBook(store.Career,"Đội trẻ",Day,[]).Capture(Day,[Player(1)],NoEdit,true);
        store.Save(b,true);
        Assert.Throws<IOException>(()=>store.Save(b,true));
        Assert.Empty(other.Names());
        Assert.Throws<InvalidDataException>(()=>other.Save(b));
        var files=Directory.GetFiles(root,"*.json",SearchOption.AllDirectories);
        Assert.DoesNotContain("Address",File.ReadAllText(Assert.Single(files)));
        var second=new DevelopmentStore(root,[Manager(2),Manager(1)]);
        var copy=second.Load(second.Names().Single());
        Assert.Equal("Đội trẻ",copy.Name);
        Assert.Equal(100,copy.Players[0].Latest.Ca);
        Assert.Empty(Directory.GetFiles(root,"*.tmp",SearchOption.AllDirectories));
    }

    [Fact]
    public void CorruptFileCannotBeSilentlyReset()
    {
        var store=new DevelopmentStore(root,[Manager()]);
        store.Save(Empty with {Career=store.Career},true);
        string file=Directory.GetFiles(root,"*.json",SearchOption.AllDirectories).Single();
        File.WriteAllText(file,"{}");
        Assert.Throws<InvalidDataException>(()=>store.Load("First"));
        Assert.Equal("{}",File.ReadAllText(file));
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root,true);
    }
}
