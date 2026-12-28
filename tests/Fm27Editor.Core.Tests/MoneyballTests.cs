using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public class MoneyballTests
{
    static readonly DateOnly Day = new(2026,12,16);
    static readonly MarketQuery Query = new(Gender.Men, PlayerPosition.Striker, MarketCost.Weekly,
        MarketMetric.Ability, SquadPlan.Roles(PlayerPosition.Striker)[0]);

    static PlayerRecord Player(int id, int wage, int ca = 100, long? price = 500, Gender gender = Gender.Men)
    {
        var p = new PlayerRecord
        {
            Id=id, Address=(ulong)id, VtableRva=0, FirstName="M", LastName=id.ToString(), Gender=gender,
            CurrentAbility=(short)ca, PotentialAbility=160, Height=180, CurrentReputation=0, WorldReputation=0, HomeReputation=0,
            GameDate=Day, DateOfBirth=Day.AddYears(-20), AskingPrice=price, Contract=new(1,wage,null,null,null),
            AttributeScale=5, RawAttributes=Enumerable.Repeat((byte)60,Enum.GetValues<PlayerAttribute>().Length).ToArray(),
            Personality=new byte[8], Positions=new byte[14]
        };
        p.Positions[(int)PlayerPosition.Striker]=15;
        return p;
    }

    [Fact]
    public void PriceBoundsAreInclusiveAndSelfIsNotAPeer()
    {
        var pool = new[]{ Player(1,100,150),Player(2,75),Player(3,125),Player(4,100),Player(5,101),Player(6,120),
            Player(7,74,200),Player(8,126,200) };
        var row = Moneyball.Scan(pool,Query).Rows.Single(x=>x.Player.Id==1);
        Assert.Equal(5,row.Peers);
        Assert.Equal(50,row.Edge);
        Assert.Null(Moneyball.Scan(pool[..5],Query).Rows[0].Edge);
    }

    [Fact]
    public void RollingComparisonAgreesWithIndependentReferenceForTiesAndZero()
    {
        var rng=new Random(87);
        var pool=Enumerable.Range(1,440).Select(i=>Player(i,rng.Next(0,30)*20,rng.Next(10,200))).ToArray();
        var rows=Moneyball.Scan(pool,Query).Rows;
        foreach(var row in rows)
        {
            var peers=pool.Where(p=>p!=row.Player && Math.Abs(p.Contract!.Wage-row.Cost)<=row.Cost/4d).ToArray();
            Assert.Equal(peers.Length,row.Peers);
            if(peers.Length<5) Assert.Null(row.Edge);
            else Assert.Equal(Math.Round(row.Score-peers.Average(p=>(double)p.CurrentAbility),2),row.Edge);
        }
    }

    [Fact]
    public void MissingInputsStayUnknownAndLongCostsDoNotOverflow()
    {
        var p=Player(1,int.MaxValue,price:int.MaxValue);
        Assert.Equal(157L*int.MaxValue,Moneyball.Cost(p,MarketCost.ThreeYears));
        Assert.Null(Moneyball.Cost(Player(2,0,price:0),MarketCost.Asking));
        Assert.Null(Moneyball.Cost(Player(3,-1),MarketCost.ThreeYears));
        Assert.Null(Moneyball.Cost(Player(4,100,price:null),MarketCost.ThreeYears));
        Assert.Equal(0,Moneyball.Cost(Player(5,0),MarketCost.Weekly));
    }

    [Fact]
    public void GenderAgePositionAndBudgetApplyBeforeComparison()
    {
        var pool = new[]{ Player(1,10),Player(2,11),Player(3,10,gender:Gender.Women),Player(4,10),Player(5,10),Player(6,10) };
        pool[3].Positions[(int)PlayerPosition.Striker]=14;
        pool[4].Positions[0]=20;
        pool[5].GameDate=null;
        Assert.Same(pool[0],Assert.Single(Moneyball.Scan(pool,Query with {MaxAge=20,Budget=10}).Rows).Player);
        Assert.Empty(Moneyball.Scan(pool,Query with {MaxAge=19}).Rows);
    }

    [Fact]
    public void RoleUsesVerifiedRatingsAndSkipsUnavailableData()
    {
        var missing=Player(1,10);
        missing.RawAttributes[(int)Query.Role.Primary.First()]=0;
        var data=Moneyball.Scan([missing,Player(2,10)],Query with {Metric=MarketMetric.Role});
        Assert.Equal(1,data.MissingMetric);
        Assert.Equal(60,Assert.Single(data.Rows).Score);
    }

    [Fact]
    public void GrowthUsesMatchingObservedDatesAndMarksEdits()
    {
        var p=Player(1,100);
        var first=DevelopmentPoint.Read(p,Day.AddMonths(-6),false);
        var last=DevelopmentPoint.Read(Player(1,100,115),Day,true);
        var tracked=new TrackedPlayer(1,p.DisplayName,TrackedPlayer.IdentityOf(p),p.DateOfBirth!.Value,[first,last]);
        var book=new DevelopmentBook("c","test",Day,[tracked]);
        var q=Query with {Metric=MarketMetric.Growth};
        var row=Assert.Single(Moneyball.Scan([p],q,book).Rows);
        Assert.Equal(15,row.Score);
        Assert.True(row.Edited);
        Assert.Equal(first.Day,row.From);
        Assert.Empty(Moneyball.Scan([p],q,book with {Players=[tracked with {Identity="Different"}]}).Rows);
        Assert.Empty(Moneyball.Scan([p],q,book with {Day=Day.AddDays(1)}).Rows);
        Assert.Empty(Moneyball.Scan([p],q).Rows);
    }

    [Fact]
    public void CancelledSearchStopsBeforeRanking()
    {
        Assert.Throws<OperationCanceledException>(()=>Moneyball.Scan([Player(1,5)],Query,token:new CancellationToken(true)));
    }
}
