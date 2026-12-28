using Fm27Editor.Core.Players;
using A = Fm27Editor.Core.Players.PlayerAttribute;

namespace Fm27Editor.Core.Tests;

public class WonderkidTests
{
    static byte[] Raw() => Enumerable.Repeat((byte)51, Enum.GetValues<A>().Length).ToArray();

    [Theory]
    [MemberData(nameof(Positions))]
    public void AllPositionsRespectTargetAndOnlyRaiseVisibleSkills(PlayerPosition position)
    {
        var raw = Raw();
        var positions = new byte[14];
        positions[(int)position] = 20;
        var plan = Wonderkid.Create(raw, positions, 85, 122, position, 155, 185);
        Assert.All(raw, x => Assert.Equal(51, x));
        Assert.Equal(155, plan.Rca);
        Assert.Equal(155, plan.Ability);
        Assert.Equal(185, plan.Potential);
        foreach (var change in plan.Changes)
        {
            Assert.InRange(change.After, change.Before + 1, 20);
            Assert.NotEqual(AttributeGroup.Hidden, PlayerAttributeInfo.GroupOf(change.Attribute));
            Assert.DoesNotContain(change.Attribute, new[] { A.LeftFoot, A.RightFoot });
            if (position != PlayerPosition.Goalkeeper)
                Assert.NotEqual(AttributeGroup.Goalkeeping, PlayerAttributeInfo.GroupOf(change.Attribute));
            raw[(int)change.Attribute] = (byte)(change.After * 5);
        }
        Assert.Equal(plan.Rca, RcaCalculator.Calculate(raw, positions));
    }

    public static IEnumerable<object[]> Positions => Enum.GetValues<PlayerPosition>().Select(p => new object[] { p });

    [Fact]
    public void RoleChangesDistributionWithTheSameBudget()
    {
        var raw = Raw();
        var positions = new byte[14];
        positions[11] = positions[9] = 20;
        raw[(int)A.Marking] = 0;
        raw[(int)A.Heading] = 100;
        var role = new RoleDefinition("ST", "Forward", RoleGroup.Attack, [A.Finishing], [A.FirstTouch]);
        var standard = Wonderkid.Create(raw, positions, 90, 195, PlayerPosition.Striker, 160, 175);
        var focused = Wonderkid.Create(raw, positions, 90, 195, PlayerPosition.Striker, 160, 175, role);
        Assert.Equal(195, focused.Potential);
        Assert.Equal(standard.Rca, focused.Rca);
        Assert.DoesNotContain(focused.Changes, c => c.Attribute is A.Heading or A.Marking);
        Assert.True(focused.Changes.Single(c => c.Attribute == A.Finishing).After >
            standard.Changes.Single(c => c.Attribute == A.Finishing).After);
    }

    [Fact]
    public void NoInflatedCaForUnreachableTargetAndNoDowngradeAtCap()
    {
        var positions = new byte[14];
        positions[11] = 20;
        var capped = Wonderkid.Create(Raw(), positions, 200, 200, PlayerPosition.Striker, 155, 185);
        Assert.Equal(200, capped.Ability);
        Assert.Equal(200, capped.Potential);
        var missing = Wonderkid.Create(new byte[Raw().Length], positions, 70, 110, PlayerPosition.Striker, 155, 185);
        Assert.Empty(missing.Changes);
        Assert.Equal(70, missing.Ability);
        Assert.Equal(1, missing.Rca);
    }
}
