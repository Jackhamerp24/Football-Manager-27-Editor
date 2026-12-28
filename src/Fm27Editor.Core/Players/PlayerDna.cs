using System.Numerics;
using A = Fm27Editor.Core.Players.PlayerAttribute;

namespace Fm27Editor.Core.Players;

/// <summary>Read-only scouting calculations on a loaded player snapshot. No live game reads.</summary>
public static class PlayerDna
{
    public sealed record Axis(string Name, A[] Fields);
    public sealed record Weights(int Attributes = 60, int Position = 20, int Foot = 10, int Traits = 10);
    public sealed record Match(PlayerRecord Player, double Similarity, double RoleScore, int Position,
        A? Gain, int GainBy, A? Loss, int LossBy, bool MissingTraits);
    public sealed record Profile(PlayerRecord Player, double?[] Values, double?[] Percentiles);
    public sealed record Comparison(Profile[] Profiles, int Count, int[] Samples);
    static readonly Axis[] Outfield =
    [
        new("Finishing", [A.Finishing, A.Composure, A.OffTheBall, A.LongShots]),
        new("Creation", [A.Passing, A.Vision, A.Crossing, A.Flair]),
        new("Control", [A.FirstTouch, A.Dribbling, A.Technique, A.Balance]),
        new("Defending", [A.Tackling, A.Marking, A.Positioning, A.Concentration]),
        new("Athleticism", [A.Acceleration, A.Pace, A.Strength, A.Stamina]),
        new("Reading play", [A.Anticipation, A.Decisions, A.Teamwork, A.WorkRate])
    ];
    static readonly Axis[] Keepers =
    [
        new("Shot stopping", [A.Reflexes, A.OneOnOnes, A.Agility]),
        new("Distribution", [A.Kicking, A.Throwing, A.Passing]),
        new("Handling", [A.Handling, A.Concentration, A.Composure]),
        new("Command", [A.CommandOfArea, A.Communication, A.AerialReach]),
        new("Sweeping", [A.RushingOut, A.Acceleration, A.Anticipation]),
        new("Reading play", [A.Positioning, A.Decisions, A.Teamwork])
    ];

    public static bool Keeper(PlayerRecord p) => p.Position(PlayerPosition.Goalkeeper) >= 15;
    public static IReadOnlyList<Axis> Axes(PlayerRecord p) => Keeper(p) ? Keepers : Outfield;
    public static bool Compatible(PlayerRecord a, PlayerRecord b) =>
        a.Address != b.Address && (a.Id is not > 0 || a.Id != b.Id) &&
        a.Gender == b.Gender && Keeper(a) == Keeper(b);
    public static PlayerPosition MainPosition(PlayerRecord p) => Keeper(p) ? PlayerPosition.Goalkeeper :
        Enum.GetValues<PlayerPosition>().Skip(1).MaxBy(p.Position);

    public static bool Known(PlayerRecord p, A a) => p.AttributeScale > 0 && p.Raw(a) > 0 && p.Raw(a) <= p.AttributeScale * 20;

    static double? Value(PlayerRecord p, IReadOnlyList<Axis> axes, int index, RoleDefinition role)
    {
        if (index == axes.Count)
        {
            foreach (var a in role.Primary) if (!Known(p, a)) return null;
            foreach (var a in role.Secondary) if (!Known(p, a)) return null;
            return RoleScores.Evaluate(role, p);
        }
        var fields = axes[index].Fields;
        int sum = 0;
        foreach (var a in fields)
        {
            if (!Known(p, a)) return null;
            sum += p.Attribute(a);
        }
        return sum * 5.0 / fields.Length;
    }

    // One streaming pass. Equal scores share the midpoint of their percentile range.
    public static Comparison Compare(IReadOnlyList<PlayerRecord> selected, IEnumerable<PlayerRecord> pool,
        RoleDefinition role, PlayerPosition position, bool division, CancellationToken token = default)
    {
        if (selected.Count is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(selected));
        var first = selected[0];
        var axes = Axes(first);
        int n = axes.Count + 1, count = 0;
        var samples = new int[n];
        var points = new int[selected.Count, n];
        var profiles = new Profile[selected.Count];
        for (int j = 0; j < selected.Count; j++)
        {
            var player = selected[j];
            for (int k = 0; k < j; k++)
                if (!Compatible(selected[k], player)) throw new ArgumentException("Incompatible players.");
            profiles[j] = new(player, Enumerable.Range(0, n).Select(i => Value(player, axes, i, role)).ToArray(), new double?[n]);
        }
        foreach (var p in pool)
        {
            token.ThrowIfCancellationRequested();
            if (p.Gender != first.Gender || Keeper(p) != Keeper(first) || p.Position(position) < 15 ||
                division && (first.Division is not { Address: > 0 } d || p.Division?.Address != d.Address)) continue;
            count++;
            for (int i = 0; i < n; i++)
            {
                if (Value(p, axes, i, role) is not double value) continue;
                samples[i]++;
                for (int j = 0; j < profiles.Length; j++)
                    if (profiles[j].Values[i] is double x) points[j,i] += x > value ? 2 : x == value ? 1 : 0;
            }
        }
        for (int j = 0; j < profiles.Length; j++)
            for (int i = 0; i < n; i++)
                if (samples[i] > 0 && profiles[j].Values[i] != null)
                    profiles[j].Percentiles[i] = points[j,i] * 50.0 / samples[i];
        return new(profiles, count, samples);
    }

    // Style compares the shape of a role's attributes, ignoring a uniform shift.
    // Replacement penalizes only shortfalls and requires an accomplished position.
    public static IReadOnlyList<Match> Find(PlayerRecord source, IEnumerable<PlayerRecord> pool, RoleDefinition role,
        PlayerPosition position, bool replacement, Weights weights, int? maxAge = null, long? maxPrice = null,
        bool division = false, CancellationToken token = default, int limit = 100)
    {
        if (limit < 1) throw new ArgumentOutOfRangeException(nameof(limit));
        if (weights.Attributes <= 0 || weights.Position < 0 || weights.Foot < 0 || weights.Traits < 0)
            throw new ArgumentOutOfRangeException(nameof(weights));
        var fields = role.Primary.Concat(role.Secondary).Distinct().ToArray();
        if (fields.Any(a => !Known(source, a))) return [];
        // Retain only the best matches. The root is the worst retained candidate.
        var best = new PriorityQueue<Match, (double Similarity, double Role, long Id)>();
        foreach (var p in pool)
        {
            token.ThrowIfCancellationRequested();
            if (!Compatible(source, p) || replacement && p.Position(position) < 15 ||
                maxAge.HasValue && (p.Age is not int age || age > maxAge) ||
                maxPrice.HasValue && (p.DisplayAskingPrice is not long price || price > maxPrice) ||
                division && (source.Division is not { Address: > 0 } d || p.Division?.Address != d.Address)) continue;
            int gain = 0, loss = 0;
            A? up = null, down = null;
            double shift = 0, distance = 0;
            bool complete = true;
            foreach (var a in fields)
            {
                if (!Known(p, a)) { complete = false; break; }
                int delta = p.Attribute(a) - source.Attribute(a);
                if (delta > gain) { gain = delta; up = a; }
                if (delta < loss) { loss = delta; down = a; }
                shift += delta;
            }
            if (!complete) continue;
            shift /= fields.Length;
            foreach (var a in fields)
            {
                int delta = p.Attribute(a) - source.Attribute(a);
                distance += replacement ? Math.Max(0, -delta) : Math.Abs(delta - shift);
            }
            double penalty = weights.Attributes * distance / fields.Length / 19;
            double total = weights.Attributes + (double)weights.Position;
            int target = replacement ? 20 : source.Position(position);
            penalty += weights.Position * Math.Abs(target - p.Position(position)) / 20.0;
            if (Known(p, A.LeftFoot) && Known(p, A.RightFoot) && Known(source, A.LeftFoot) && Known(source, A.RightFoot))
            {
                penalty += weights.Foot * (Math.Abs(p.Attribute(A.LeftFoot) - source.Attribute(A.LeftFoot)) +
                    Math.Abs(p.Attribute(A.RightFoot) - source.Attribute(A.RightFoot))) / 38.0;
                total += weights.Foot;
            }
            bool missing = !source.PreferredMoveBits.HasValue || !p.PreferredMoveBits.HasValue;
            if (!missing)
            {
                ulong a = source.PreferredMoveBits.GetValueOrDefault() & PreferredMovesAccess.Editable;
                ulong b = p.PreferredMoveBits.GetValueOrDefault() & PreferredMovesAccess.Editable;
                if ((a | b) != 0)
                {
                    penalty += weights.Traits * BitOperations.PopCount(a ^ b) / (double)BitOperations.PopCount(a | b);
                    total += weights.Traits;
                }
            }
            double similarity = Math.Clamp(100 * (1 - penalty / total), 0, 100);
            if (best.Count == limit && best.TryPeek(out _, out var tail) && similarity < tail.Similarity) continue;
            double score = RoleScores.Evaluate(role, p);
            var priority = (similarity, score, -(long)(p.Id ?? int.MaxValue));
            best.Enqueue(new(p, similarity, score, p.Position(position), up, gain, down, loss, missing), priority);
            if (best.Count > limit) best.Dequeue();
        }
        var result = new Match[best.Count];
        for (int i = result.Length - 1; i >= 0; i--) result[i] = best.Dequeue();
        return result;
    }
}
