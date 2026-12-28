using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Clubs;

/// <summary>One club snapshot. Only the first team needs a fresh squad read.</summary>
public sealed class ClubDashboard
{
    public sealed record Group(string Label, PlayerRecord[] Members)
    {
        public long? Wage => Members.Length == 0 ? 0 : Members.Any(p => p.Contract?.Wage >= 0)
            ? Members.Sum(p => Math.Max(0L,p.Contract?.Wage ?? 0)) : null;
    }
    public sealed record Cover(PlayerPosition Position, PlayerRecord[] Players);
    public sealed record Department(int Role, StaffRecord[] People);
    public DateOnly? Day { get; }
    public PlayerRecord[] Squad { get; }
    public Group[] Bands { get; }
    public PlayerRecord[] Expiring { get; }
    public PlayerRecord[] Youth { get; }
    public Cover[] Depth { get; }
    public Department[] Staff { get; }
    public bool StaffKnown { get; }
    public int UnknownExpiry { get; }
    public int UnknownWages { get; }
    public int? Age(PlayerRecord p) => Day is {} d && p.AgeOn(d) is >= 0 and <= 100 and int n ? n : null;

    public ClubDashboard(ulong club, ulong[] teams, DateOnly? day, IEnumerable<PlayerRecord> first,
        IReadOnlyList<PlayerRecord> pool, IReadOnlyList<StaffRecord> staff)
    {
        Day = day;
        Squad = first.DistinctBy(p => p.Address).ToArray();
        var owned = Squad.Where(p => p.Club?.Address == club).ToArray();
        UnknownExpiry = Squad.Count(p => p.Club == null || p.Club.Address == club && p.Contract?.Expires == null);
        UnknownWages = Squad.Count(p => p.Contract?.Wage is null or < 0);
        Expiring = day is {} date ? owned.Where(p => p.Contract?.Expires <= date.AddMonths(12))
            .OrderBy(p => p.Contract!.Expires).ToArray() : [];
        string[] labels = ["≤20","21–23","24–27","28–30","31+","—"];
        int Band(PlayerRecord p) => Age(p) switch { null => 5, <=20 => 0, <=23 => 1, <=27 => 2, <=30 => 3, _ => 4 };
        var groups = Squad.ToLookup(Band);
        Bands = labels.Select((label,i) => new Group(label,groups[i].OrderByDescending(p => p.Contract?.Wage).ToArray()))
            .Where(g => g.Label != "—" || g.Members.Length > 0).ToArray();
        var secondary = teams.Skip(1).ToHashSet();
        var starters = Squad.Select(p => p.Address).ToHashSet();
        Youth = pool.Where(p => p.Club?.Address == club && p.PlayingTeamAddress is {} team &&
                secondary.Contains(team) && !starters.Contains(p.Address) && Age(p) is <= 21)
            .DistinctBy(p => p.Address).OrderByDescending(p => p.CurrentAbility).ThenByDescending(p => p.PotentialAbility).ToArray();
        Depth = Enum.GetValues<PlayerPosition>().Select(pos => new Cover(pos,
            Squad.Where(p => p.Position(pos) is >= 15 and <= 20)
                .OrderByDescending(p => p.Position(pos)).ThenByDescending(p => p.CurrentAbility).ToArray()))
            .OrderBy(c => c.Players.Length).ToArray();
        var members = staff.Where(s => s.Club?.Address == club && s.JobCode != null).ToArray();
        StaffKnown = members.Length != 0;
        int[][] jobs = [[16,144],[20],[2],[34],[26],[12,50],[14,44],[10],[64]];
        Staff = jobs.Select(codes => new Department(codes[0],members.Where(s =>
            codes.Contains(s.JobCode!.Value) && (codes[0] is not (16 or 20 or 2 or 34 or 26) ||
            s.TeamAddress == 0 || s.TeamAddress == teams.FirstOrDefault())).ToArray()))
            .OrderBy(d => d.People.Length).ToArray();
    }
}
