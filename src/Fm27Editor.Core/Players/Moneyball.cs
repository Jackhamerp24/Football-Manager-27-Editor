using Fm27Editor.Core.Offsets;

namespace Fm27Editor.Core.Players;

public enum MarketCost { Weekly, Asking, ThreeYears }
public enum MarketMetric { Ability, Role, Potential, Growth }

public sealed record MarketQuery(Gender Gender, PlayerPosition Position, MarketCost Cost,
    MarketMetric Metric, RoleDefinition Role, int? MaxAge = null, long? Budget = null);

public sealed record MarketRow(PlayerRecord Player, long Cost, double Score,
    DateOnly? From = null, DateOnly? To = null, bool Edited = false)
{
    public int Peers { get; internal set; }
    public double? Edge { get; internal set; }
}

public sealed record MarketResult(MarketRow[] Rows, int MissingCost, int MissingMetric);

public static class Moneyball
{
    public static long? Cost(PlayerRecord p, MarketCost kind)
    {
        long? wage = p.Contract?.Wage is >= 0 ? p.Contract.Wage : null;
        long? fee = p.DisplayAskingPrice is > 0 and <= int.MaxValue ? p.DisplayAskingPrice : null;
        return kind switch
        {
            MarketCost.Weekly => wage,
            MarketCost.Asking => fee,
            MarketCost.ThreeYears => fee + wage * 156,
            _ => null
        };
    }

    static bool Known(PlayerRecord p, PlayerAttribute[] fields)
    {
        foreach (var field in fields)
            if (!PlayerDna.Known(p,field)) return false;
        return true;
    }

    static bool Edited(TrackedPlayer p, DateOnly start)
    {
        foreach (var point in p.Points)
            if (point.Day >= start && point.Editor) return true;
        return false;
    }

    public static MarketResult Scan(IReadOnlyList<PlayerRecord> pool, MarketQuery q,
        DevelopmentBook? history = null, CancellationToken token = default)
    {
        var tracked = q.Metric == MarketMetric.Growth ? history?.Players.ToDictionary(x => x.Id) : null;
        int missingCost = 0, missingMetric = 0;
        var rows = new List<MarketRow>();
        foreach (var p in pool)
        {
            token.ThrowIfCancellationRequested();
            if (p.Gender != q.Gender || p.Position(q.Position) is < 15 or > 20 ||
                PlayerDna.Keeper(p) != (q.Position == PlayerPosition.Goalkeeper) ||
                q.MaxAge is int limit && (p.Age is not >= 0 || p.Age > limit)) continue;
            if (Cost(p,q.Cost) is not long cost) { missingCost++; continue; }
            if (cost > q.Budget) continue;
            DevelopmentPoint? start = null, end = null;
            bool edited = false;
            double? score = null;
            switch (q.Metric)
            {
                case MarketMetric.Ability when p.CurrentAbility is >= 1 and <= 200:
                    score = p.CurrentAbility;
                    break;
                case MarketMetric.Potential when p.PotentialAbility is >= 1 and <= 200:
                    score = p.PotentialAbility;
                    break;
                case MarketMetric.Role:
                    if (Known(p,q.Role.Primary) && Known(p,q.Role.Secondary))
                        score = RoleScores.Evaluate(q.Role,p);
                    break;
                case MarketMetric.Growth:
                    if (p.Id is int id && tracked?.GetValueOrDefault(id) is {} person && person.Matches(p) &&
                        person.Baseline(6) is {} earlier && person.Latest.Day == history!.Day)
                    {
                        start = earlier;
                        end = person.Latest;
                        score = end.Ca - start.Ca;
                        edited = Edited(person,earlier.Day);
                    }
                    break;
            }
            if (!score.HasValue) { missingMetric++; continue; }
            rows.Add(new(p,cost,score.Value,From:start?.Day,To:end?.Day,Edited:edited));
        }

        // Both limits advance monotonically. Equal prices get the same cohort, excluding self.
        rows.Sort((a,b) => a.Cost.CompareTo(b.Cost));
        int lo = 0, hi = 0;
        double total = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[i];
            while (hi < rows.Count && rows[hi].Cost * 4 <= row.Cost * 5) total += rows[hi++].Score;
            while (lo < i && rows[lo].Cost * 4 < row.Cost * 3) total -= rows[lo++].Score;
            int n = hi - lo - 1;
            row.Peers = n;
            row.Edge = n < 5 ? null : Math.Round(row.Score - (total - row.Score) / n, 2);
        }
        rows.Sort(static (a,b) =>
        {
            int order = Nullable.Compare(b.Edge,a.Edge);
            if (order == 0) order = b.Score.CompareTo(a.Score);
            if (order == 0) order = a.Cost.CompareTo(b.Cost);
            if (order == 0) order = Nullable.Compare(a.Player.Id,b.Player.Id);
            return order;
        });
        return new(rows.ToArray(),missingCost,missingMetric);
    }
}
