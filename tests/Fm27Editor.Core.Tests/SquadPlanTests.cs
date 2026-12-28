using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Offsets;
using P = Fm27Editor.Core.Players.PlayerPosition;

namespace Fm27Editor.Core.Tests;

public sealed class SquadPlanTests
{
    static PlayerRecord Player(int id, P position, int rating = 12, int? wage = 100, Gender gender = Gender.Men)
    {
        var p = new PlayerRecord
        {
            Id = id, Address = (ulong)id, Gender = gender, VtableRva = 0, Height = 180,
            CurrentAbility = 100, PotentialAbility = 140, HomeReputation = 0, CurrentReputation = 0, WorldReputation = 0,
            AttributeScale = 5, RawAttributes = Enumerable.Repeat((byte)(rating*5),Enum.GetValues<PlayerAttribute>().Length).ToArray(),
            Positions = new byte[14], Personality = new byte[8],
            Contract = wage.HasValue ? new((ulong)id,wage.Value,null,null,null) : null
        };
        p.Positions[(int)position] = 20;
        return p;
    }

    [Fact]
    public void AssignmentMatchesExhaustiveSearchWithMoreSlotsThanPlayers()
    {
        var random = new Random(42);
        for (int size = 0; size <= 6; size++)
        {
            var matrix = new double[5,size];
            for (int i = 0; i < 5; i++)
                for (int j = 0; j < size; j++) matrix[i,j] = random.Next(8);
            double Best(int row,int used)
            {
                if (row == 5) return 0;
                double best = Best(row+1,used);
                for (int col = 0; col < size; col++)
                    if ((used & (1<<col)) == 0)
                        best = Math.Max(best,matrix[row,col]+Best(row+1,used | (1<<col)));
                return best;
            }
            var result = SquadPlan.Assignment(matrix);
            Assert.Equal(Best(0,0),result.Select((col,row) => col < 0 ? 0 : matrix[row,col]).Sum());
            Assert.Equal(result.Count(i => i>=0),result.Where(i => i>=0).Distinct().Count());
        }
    }

    [Fact]
    public void OneVersatilePlayerCannotFillTwoJobs()
    {
        var versatile = Player(1,P.Striker,18);
        versatile.Positions[(int)P.AttackingMidCentral] = 18;
        var specialist = Player(2,P.Striker,14);
        var cover = Player(3,P.Striker,10);
        cover.Positions[(int)P.AttackingMidCentral] = 18;
        var plan = new SquadPlan([versatile,specialist,cover,versatile],1000);
        Assert.Same(specialist,plan.Starters[0]);
        Assert.Same(versatile,plan.Starters[2]);
        Assert.Equal(2,plan.Totals.Filled);
        Assert.Equal(1,plan.Totals.Covered);
        Assert.Null(plan.Totals.XI);
        Assert.Equal(70,plan.Fit(0,specialist));
        Assert.Equal(86.4,plan.Fit(2,versatile)!.Value,6);
    }

    [Theory]
    [InlineData("4-3-3")]
    [InlineData("4-4-2")]
    [InlineData("4-2-3-1")]
    [InlineData("4-1-2-1-2")]
    [InlineData("3-4-2-1")]
    [InlineData("3-5-2")]
    [InlineData("5-3-2")]
    public void CompleteFormationUsesTwentyTwoDistinctPlayers(string formation)
    {
        var players = Enumerable.Range(1,22).Select(i => Player(i,i<=2 ? P.Goalkeeper : P.Striker)).ToArray();
        foreach(var p in players.Skip(2)) Array.Fill(p.Positions,(byte)20,1,13);
        var plan = new SquadPlan(players,0);
        plan.SetFormation(formation);
        Assert.Equal(60,plan.Totals.XI);
        Assert.Equal(11,plan.Totals.Covered);
        Assert.Equal(22,plan.Starters.Concat(plan.Cover).OfType<PlayerRecord>().Distinct().Count());
        Assert.True(PlayerDna.Keeper(plan.Starters[10]!));
    }

    [Fact]
    public void TransferAndInjuryKeepContractSnapshotIntact()
    {
        var a = Player(1,P.Striker,15,300);
        var b = Player(2,P.Striker,10,100);
        var signing = Player(3,P.Striker,20,999);
        var plan = new SquadPlan([a,b],1000);
        plan.Simulate(new(a,PlanAction.Injured));
        Assert.Same(b,plan.Starters[0]);
        Assert.Equal(400,plan.Totals.WeeklyWage);
        plan.Simulate(new(b,PlanAction.Sell,500));
        plan.Simulate(new(signing,PlanAction.Sign,1600,450));
        Assert.Same(signing,plan.Starters[0]);
        Assert.Equal(-100,plan.Totals.Budget);
        Assert.Equal(750,plan.Totals.WeeklyWage);
        Assert.Equal(450,plan.PlannedWage(signing));
        Assert.Equal(999,signing.Contract!.Wage);
        Assert.Equal(400,plan.Baseline.WeeklyWage);
        plan.Revert(signing);
        Assert.Null(plan.Starters[0]);
        plan.Reset();
        Assert.Equal(plan.Baseline,plan.Totals);
        Assert.Same(a,plan.Starters[0]);
    }

    [Fact]
    public void ManualSwapIsUniqueAndBestXiCanRestoreIt()
    {
        var a = Player(1,P.Striker,16);
        var b = Player(2,P.AttackingMidCentral,13);
        a.Positions[9] = b.Positions[11] = 12;
        var plan = new SquadPlan([a,b],null);
        Assert.True(plan.Assign(2,a));
        Assert.Same(b,plan.Starters[0]);
        Assert.False(plan.Assign(10,b));
        Assert.True(plan.Manual);
        plan.SetRole(0,SquadPlan.Roles(P.Striker).Last());
        Assert.Same(b,plan.Starters[0]);
        plan.BestXI();
        Assert.Same(a,plan.Starters[0]);
        Assert.False(plan.Manual);
    }

    [Fact]
    public void SellingOnlyUnknownWageMakesRemainingTotalKnown()
    {
        var unknown = Player(1,P.Striker,wage:null);
        var plan = new SquadPlan([unknown,Player(2,P.Striker,wage:120)],500);
        Assert.Null(plan.Baseline.WeeklyWage);
        plan.Simulate(new(unknown,PlanAction.Sell,1000));
        plan.SetFormation("4-4-2");
        Assert.Null(plan.Baseline.WeeklyWage);
        Assert.Equal(120,plan.Totals.WeeklyWage);
        Assert.Equal(1500,plan.Totals.Budget);
        plan.Revert(unknown);
        Assert.Null(plan.Totals.WeeklyWage);
    }

    [Fact]
    public void InvalidCandidatesMissingSkillsAndUnknownCosts()
    {
        var a = Player(1,P.Striker);
        a.RawAttributes[(int)PlayerAttribute.Finishing] = 0;
        var plan = new SquadPlan([a],1000);
        Assert.Null(plan.Fit(0,a));
        Assert.False(plan.CanAdd(Player(1,P.Striker)));
        Assert.False(plan.CanAdd(Player(3,P.Striker,gender:Gender.Women)));
        Assert.Throws<ArgumentException>(() => plan.Simulate(new(a,PlanAction.Sign)));
        var free = Player(2,P.Striker,wage:null);
        plan.Simulate(new(free,PlanAction.Sign));
        Assert.Null(plan.Totals.Budget);
        Assert.Null(plan.Totals.WeeklyWage);
        Assert.Throws<ArgumentException>(() => plan.Simulate(new(a,PlanAction.Sell,-1)));
    }
}
