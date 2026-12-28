using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using A = Fm27Editor.Core.Players.PlayerAttribute;
using static Fm27Editor.Core.Players.PlayerDna;

namespace Fm27Editor.Core.Tests;

public sealed class PlayerDnaTests
{
    const PlayerPosition Pos = PlayerPosition.Striker;
    static readonly RoleDefinition Role = new("ST", "Forward", RoleGroup.Attack, [A.Finishing], [A.Pace]);
    static PlayerRecord Player(int id, int skill = 10, int rating = 20, ulong league = 1,
        Gender gender = Gender.Men, long? price = 100, ulong? traits = null, int age = 21)
    {
        var p = new PlayerRecord
        {
            Address = (ulong)id, Id = id, Gender = gender, VtableRva = 0, HomeReputation = 0,
            CurrentReputation = 0, WorldReputation = 0, CurrentAbility = 100, PotentialAbility = 120,
            Height = 180, Positions = new byte[14], Personality = new byte[8],
            RawAttributes = Enumerable.Repeat((byte)(skill * 5), Enum.GetValues<A>().Length).ToArray(),
            AttributeScale = 5, Division = new(league, "League", null), PreferredMoveBits = traits,
            DateOfBirth = new(2026 - age, 1, 1), GameDate = new(2026, 1, 1), AskingPrice = price
        };
        p.Positions[(int)Pos] = (byte)rating;
        return p;
    }

    [Fact]
    public void PercentilesUsePositionLeagueAndTiesPerAxis()
    {
        var p = Player(1);
        var missing = Player(5);
        missing.RawAttributes[(int)A.Finishing] = 0;
        PlayerRecord[] pool = [p, Player(2, 9), Player(3, 10), Player(4, 11), missing,
            Player(6, league: 2), Player(7, rating: 14), Player(8, gender: Gender.Women)];
        var result = Compare([p, missing, pool[1]], pool, Role, Pos, true);
        Assert.Equal(5, result.Count);
        Assert.Equal(4, result.Samples[0]);
        Assert.Equal(5, result.Samples[1]);
        Assert.Equal(50, result.Profiles[0].Percentiles[0]);
        Assert.Equal(12.5, result.Profiles[2].Percentiles[^1]);
        Assert.Null(result.Profiles[1].Percentiles[0]);
        Assert.Null(result.Profiles[1].Values[^1]);
        Assert.Equal(6, Compare([p], pool, Role, Pos, false).Count);
        Assert.Null(Compare([p], [], Role, Pos, false).Profiles[0].Percentiles[0]);
    }

    [Fact]
    public void KeepersHaveTheirOwnAxesAndCannotBeMixed()
    {
        var keeper = Player(1);
        keeper.Positions[0] = 20;
        var p = Player(2);
        Assert.Equal(PlayerPosition.Goalkeeper, MainPosition(keeper));
        Assert.Contains(A.Reflexes, Axes(keeper)[0].Fields);
        Assert.Throws<ArgumentException>(() => Compare([keeper,p], [], Role, Pos, false));
        Assert.Empty(Find(p, [keeper,p,Player(2)], Role, Pos, false, new()));
    }

    [Fact]
    public void StyleIgnoresUniformDeclineButReplacementPenalizesIt()
    {
        var p = Player(1, 15);
        var weak = Player(2, 9);
        var strong = Player(3, 15);
        strong.RawAttributes[(int)A.Pace] = 90;
        var w = new Weights(100,0,0,0);
        var style = Find(p, [strong, weak], Role, Pos, false, w);
        Assert.Same(weak, style[0].Player);
        Assert.Equal(100, style[0].Similarity);
        var cover = Find(p, [weak,strong,Player(4,20,14)], Role, Pos, true, w);
        Assert.Equal(2, cover.Count);
        Assert.Same(strong, cover[0].Player);
        Assert.Equal(81, cover[0].RoleScore);
        Assert.Equal(A.Pace, cover[0].Gain);
        Assert.Equal(3, cover[0].GainBy);
        Assert.Equal(-6, cover[1].LossBy);
    }

    [Fact]
    public void FiltersRejectUnknownPriceAgeAndMissingAttributes()
    {
        var p = Player(1);
        var unknown = Player(2);
        unknown.GameDate = null;
        var broken = Player(3);
        broken.RawAttributes[(int)A.Pace] = 255;
        var result = Find(p, [unknown, broken, Player(4,price:null), Player(5,price:101),
            Player(6,age:22), Player(7,league:2), Player(8)], Role, Pos, false, new(), 21, 100, true);
        Assert.Equal(8, Assert.Single(result).Player.Id);
        Assert.Empty(Find(broken, [p], Role, Pos, false, new()));
    }

    [Fact]
    public void WeightsAndMissingTraitsChangeOnlyAvailableTerms()
    {
        ulong bit = PreferredMovesAccess.Editable & (~PreferredMovesAccess.Editable + 1);
        var p = Player(1, traits:bit);
        var match = Player(2, traits:0);
        var unknown = Player(3);
        var hits = Find(p, [match,unknown], Role, Pos, false, new(50,0,0,50));
        Assert.True(hits[0].MissingTraits);
        Assert.Equal(100, hits[0].Similarity);
        Assert.Equal(50, hits[1].Similarity);
        match.RawAttributes[(int)A.LeftFoot] = 100;
        Assert.True(Find(p, [match], Role, Pos, false, new(50,0,50,0))[0].Similarity < 100);
    }

    [Fact]
    public void BoundedRankingKeepsBestLateCandidatesAndBreaksTiesById()
    {
        var pool = Enumerable.Range(2, 150).Reverse().Select(i => Player(i, i < 5 ? 20 : 5)).ToArray();
        var p = Player(1);
        var matches = Find(p, pool, Role, Pos, true, new(), limit: 2);
        Assert.Equal(new int?[] { 2, 3 }, matches.Select(m => m.Player.Id));
        Assert.Throws<OperationCanceledException>(() => Find(p, pool, Role, Pos, true, new(), token: new(true)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Find(p, pool, Role, Pos, true, new(0)));
    }
}
