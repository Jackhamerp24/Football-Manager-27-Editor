using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;
using static Fm27Editor.Core.Tests.DevelopmentFixtures;

namespace Fm27Editor.Core.Tests;

public class ClubDashboardTests
{
    static readonly DateOnly Day = new(2026,12,16);
    static readonly ClubInfo Club = new(20,"Club","C");

    static PlayerRecord Member(int id, int age = 21, int days = 365, int wage = 100, ulong team = 1, ulong club = 20) => new()
    {
        Address = (ulong)id, Id = id, FirstName = "Test", VtableRva = 0, PlayingTeamAddress = team,
        CurrentAbility = (short)(100 + id), PotentialAbility = 170, Height = 180,
        CurrentReputation = 0, WorldReputation = 0, HomeReputation = 0, DateOfBirth = Day.AddYears(-age),
        Contract = new((ulong)id,wage,Day.AddDays(days),null,Club with { Address = club }),
        AttributeScale = 5, RawAttributes = new byte[64], Personality = new byte[8], Positions = new byte[14]
    };

    [Fact]
    public void IncludesDueTodayOverdueAndBoundaryButNotBorrowedOrRepeated()
    {
        var p = Member(1);
        var data = new ClubDashboard(20,[1],Day,[p,p,Member(2,days:366),Member(3,days:0),
            Member(4,days:-1),Member(5,days:1,club:30),Player(6)],[],[]);
        Assert.Equal([4,3,1],data.Expiring.Select(p => p.Id!.Value));
        Assert.Equal(1,data.UnknownExpiry);
        Assert.Equal(6,data.Squad.Length);
    }

    [Fact]
    public void BandsCountMissingWagesAndAvoidIntegerOverflow()
    {
        var data = new ClubDashboard(20,[1],Day,[Member(1,20,wage:int.MaxValue),Member(2,20,wage:int.MaxValue),
            Member(3,23,wage:-1),Member(4,24),Member(5,28),Member(6,31)],[],[]);
        Assert.Equal(2L*int.MaxValue,data.Bands[0].Wage);
        Assert.Null(data.Bands[1].Wage);
        Assert.Equal(1,data.UnknownWages);
        Assert.Equal([2,1,1,1,1],data.Bands.Select(g => g.Members.Length));
    }

    [Fact]
    public void OnlyYoungPlayersAtOwnSecondaryTeamsAreRanked()
    {
        var p = Member(1,team:2);
        var data = new ClubDashboard(20,[1,2],Day,[p], [p,Member(2,team:2),Member(3,22,team:2),
            Member(4,team:3),Member(5,team:2,club:30),Member(6,20,team:2)],[]);
        Assert.Equal([6,2],data.Youth.Select(p => p.Id!.Value));
    }

    [Fact]
    public void MultiPositionCoverageUsesFifteenAndIgnoresInvalidRatings()
    {
        var p = Member(1);
        p.Positions[1]=14; p.Positions[2]=15; p.Positions[3]=20; p.Positions[4]=255;
        var data = new ClubDashboard(20,[1],Day,[p],[],[]);
        Assert.Equal(14,data.Depth.Length);
        Assert.Equal(2,data.Depth.Sum(c => c.Players.Length));
    }

    [Fact]
    public void StaffUsesFirstTeamCoachesAndClubDepartments()
    {
        var s = Manager() with { Club = Club, TeamAddress = 2, JobCode = 16 };
        var data = new ClubDashboard(20,[1,2],Day,[],[],[s,s with {JobCode=50},s with {JobCode=44},
            s with {TeamAddress=1,JobCode=144},s with {Club=null,JobCode=20}]);
        Assert.Equal([12,14,16],data.Staff.Where(d => d.People.Length>0).Select(d => d.Role).Order());
        Assert.Single(data.Staff.Single(d => d.Role==16).People);
    }

    [Fact]
    public void MissingDateDoesNotInventAgeOrExpiry()
    {
        var data = new ClubDashboard(20,[1,2],null,[Member(1)],[Member(2,team:2)],[]);
        Assert.Empty(data.Youth);
        Assert.Empty(data.Expiring);
        Assert.False(data.StaffKnown);
        Assert.Equal("—",data.Bands.Last().Label);
    }
}
