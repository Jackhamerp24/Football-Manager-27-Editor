namespace Fm27Editor.Core.Players;

public sealed record WonderkidChange(PlayerAttribute Attribute, int Before, int After, double Weight);
public sealed record WonderkidPlan(int BeforeRca, int Rca, int Ability, int Potential, IReadOnlyList<WonderkidChange> Changes);

/// <summary>Allocate whole display points against the same raw-byte RCA budget as the player page.</summary>
public static class Wonderkid
{
    public static WonderkidPlan Create(byte[] attributes, byte[] positions, int ca, int pa,
        PlayerPosition position, int target, int potential, RoleDefinition? role = null)
    {
        if (target is < 1 or > 200 || potential is < 1 or > 200 || ca is < 1 or > 200 || pa is < 1 or > 200)
            throw new ArgumentOutOfRangeException(nameof(target));
        if (positions[(int)position] is < 2 or > 20) throw new ArgumentOutOfRangeException(nameof(position));
        if (role != null && (position == PlayerPosition.Goalkeeper) != (role.Group == RoleGroup.Goalkeeper))
            throw new ArgumentException("Incompatible role.", nameof(role));

        var raw = (byte[])attributes.Clone();
        var order = RcaCalculator.AttributeOrder;
        var weights = RcaCalculator.PositionWeights(position);
        int before = RcaCalculator.Calculate(raw, positions), score = before;
        int budget = Math.Max(target, Math.Max(ca, before));
        // Schedule successive points by weighted progress. Skills near 20 cost more
        // turns, so a specialist keeps room for improvement in supporting skills.
        var queue = new PriorityQueue<(int Index, double Rate), (double Time, int Index)>();
        for (int i = 0; i < order.Length; i++)
        {
            var a = order[i];
            if (raw[(int)a] is 0 or > 100 || weights[i] <= 0) continue;
            double bonus = role?.Primary.Contains(a) == true ? 3 : role?.Secondary.Contains(a) == true ? 1.5 : 0;
            double rate = 1 + weights[i] * 0.35 + bonus;
            queue.Enqueue((i, rate), (Cost(raw[(int)a]) / rate, i));
        }

        while (score < budget && queue.TryDequeue(out var item, out var step))
        {
            int index = (int)order[item.Index];
            byte old = raw[index];
            int next = AttributeScaling.ToDisplay(old, 5) + 1;
            if (next > 20) continue;
            raw[index] = AttributeScaling.ToRaw(next, 5);
            int candidate = RcaCalculator.Calculate(raw, positions);
            if (candidate < score || candidate > budget)
            {
                raw[index] = old;
                continue;
            }
            score = candidate;
            if (next < 20)
                queue.Enqueue(item, (step.Time + Cost(raw[index]) / item.Rate, item.Index));
        }

        var changes = new List<WonderkidChange>();
        for (int i = 0; i < order.Length; i++)
        {
            int index = (int)order[i];
            if (raw[index] != attributes[index])
                changes.Add(new(order[i], AttributeScaling.ToDisplay(attributes[index], 5),
                    AttributeScaling.ToDisplay(raw[index], 5), weights[i]));
        }
        int ability = Math.Max(ca, score);
        return new(before, score, ability, Math.Max(ability, Math.Max(pa, potential)), changes);
    }

    static double Cost(byte raw) => 1 + Math.Max(0, raw - 70) / 15.0;
}
