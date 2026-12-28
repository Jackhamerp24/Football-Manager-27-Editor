using Fm27Editor.Core.Players;
using P = Fm27Editor.Core.Players.PlayerPosition;

namespace Fm27Editor.Core.Clubs;

public sealed record PlanSlot(P Position, int Line, int Column, int Width, RoleDefinition Role);
public enum PlanAction { Sign, Sell, Injured }
public sealed record PlanChange(PlayerRecord Player, PlanAction Action, long? Fee = null, long? WeeklyWage = null);
public sealed record PlanTotals(double? XI, int Filled, int Covered, long? WeeklyWage, long? Budget);

/// <summary>One in-memory scenario. No session, writer, or references to editable drafts.</summary>
public sealed class SquadPlan
{
    static readonly Dictionary<string,P[][]> Shapes = new()
    {
        ["4-2-3-1"] = [[P.Striker], [P.AttackingMidLeft,P.AttackingMidCentral,P.AttackingMidRight],
            [P.DefensiveMidfielder,P.DefensiveMidfielder], BackFour(), [P.Goalkeeper]],
        ["4-3-3"] = [[P.Striker], [P.AttackingMidLeft,P.AttackingMidRight],
            [P.MidfielderCentral,P.MidfielderCentral], [P.DefensiveMidfielder], BackFour(), [P.Goalkeeper]],
        ["4-4-2"] = [[P.Striker,P.Striker], [P.MidfielderLeft,P.MidfielderCentral,P.MidfielderCentral,P.MidfielderRight],
            BackFour(), [P.Goalkeeper]],
        ["4-1-2-1-2"] = [[P.Striker,P.Striker], [P.AttackingMidCentral], [P.MidfielderCentral,P.MidfielderCentral],
            [P.DefensiveMidfielder], BackFour(), [P.Goalkeeper]],
        ["3-4-2-1"] = [[P.Striker], [P.AttackingMidCentral,P.AttackingMidCentral],
            [P.WingBackLeft,P.MidfielderCentral,P.MidfielderCentral,P.WingBackRight], BackThree(), [P.Goalkeeper]],
        ["3-5-2"] = [[P.Striker,P.Striker], [P.MidfielderCentral,P.MidfielderCentral],
            [P.WingBackLeft,P.DefensiveMidfielder,P.WingBackRight], BackThree(), [P.Goalkeeper]],
        ["5-3-2"] = [[P.Striker,P.Striker], [P.MidfielderCentral,P.MidfielderCentral,P.MidfielderCentral],
            [P.DefenderLeft,P.DefenderCentral,P.DefenderCentral,P.DefenderCentral,P.DefenderRight], [P.Goalkeeper]]
    };
    static P[] BackFour() => [P.DefenderLeft,P.DefenderCentral,P.DefenderCentral,P.DefenderRight];
    static P[] BackThree() => [P.DefenderCentral,P.DefenderCentral,P.DefenderCentral];
    public static IReadOnlyList<string> Formations { get; } = Shapes.Keys.ToArray();
    static readonly Dictionary<P,RoleDefinition[]> Options = Enum.GetValues<P>().ToDictionary(p => p, p =>
    {
        string[] codes = p switch
        {
            P.Goalkeeper => ["GK","SK"],
            P.DefenderCentral => ["CD","BPD","NCB","WCB","L"],
            P.DefenderLeft or P.DefenderRight => ["FB","WB","IWB","CWB","NFB"],
            P.WingBackLeft or P.WingBackRight => ["WB","IWB","CWB"],
            P.DefensiveMidfielder => ["DM","DLP","BWM","VOL","A","HB","RGA","RPM"],
            P.MidfielderCentral => ["CM","BBM","MEZ","AP","DLP","BWM","CAR","RPM"],
            P.MidfielderLeft or P.MidfielderRight => ["WM","W","IW","WP","DW"],
            P.AttackingMidLeft or P.AttackingMidRight => ["W","IF","IW","AP","WTM","RMD","T"],
            P.AttackingMidCentral => ["AM","AP","SS","EG","T"],
            _ => ["AF","CF","PF","DLF","TM","P","FN","T"]
        };
        return codes.SelectMany(code => RoleScores.All.Where(r => r.Code.StartsWith(code + " ", StringComparison.Ordinal))).ToArray();
    });
    public static IReadOnlyList<RoleDefinition> Roles(P position) => Options[position];

    readonly PlayerRecord[] original;
    readonly long? budget;
    readonly Dictionary<ulong,PlanChange> changes = [];
    readonly PlanSlot[] slots = new PlanSlot[11];
    readonly PlayerRecord?[] starters = new PlayerRecord?[11];
    readonly Dictionary<(PlayerRecord,RoleDefinition),double?> scores = [];
    public IReadOnlyList<PlanSlot> Slots => slots;
    public IReadOnlyList<PlayerRecord?> Starters => starters;
    public IReadOnlyList<PlayerRecord?> Cover { get; private set; } = [];
    public IReadOnlyList<PlayerRecord?> BaselineXI { get; private set; } = [];
    public IReadOnlyList<PlayerRecord> Available { get; private set; } = [];
    public IReadOnlyCollection<PlanChange> Changes => changes.Values;
    public PlanTotals Baseline { get; private set; } = null!;
    public PlanTotals Totals { get; private set; } = null!;
    public string Formation { get; private set; } = "";
    public bool Manual { get; private set; }
    public SquadPlan(IEnumerable<PlayerRecord> players, long? remainingBudget)
    {
        original = players.DistinctBy(p => p.Address).DistinctBy(p => (p.Id is > 0, p.Id is > 0 ? (ulong)p.Id.Value : p.Address)).ToArray();
        budget = remainingBudget;
        Reset();
    }
    public void Reset()
    {
        changes.Clear();
        scores.Clear();
        Available = original;
        SetFormation(Formations[0]);
    }
    public void SetFormation(string formation)
    {
        var lines = Shapes[formation];
        Formation = formation;
        int slot = 0;
        for (int i = 0; i < lines.Length; i++)
            for (int j = 0; j < lines[i].Length; j++)
            {
                var p = lines[i][j];
                slots[slot++] = new(p, i, j, lines[i].Length, Options[p][0]);
            }
        Rebaseline();
        BestXI();
    }
    public void SetRole(int i, RoleDefinition role)
    {
        if (!Options[slots[i].Position].Contains(role)) throw new ArgumentException(nameof(role));
        slots[i] = slots[i] with { Role = role };
        Rebaseline();
        if (Manual) UpdateCover(); else BestXI();
    }
    public double? Fit(int index, PlayerRecord p)
    {
        var slot = slots[index];
        int familiarity = p.Position(slot.Position);
        if (familiarity is < 10 or > 20 || PlayerDna.Keeper(p) != (slot.Position == P.Goalkeeper)) return null;
        var role = slot.Role;
        if (!scores.TryGetValue((p,role), out double? value))
        {
            value = role.Primary.All(a => PlayerDna.Known(p,a)) && role.Secondary.All(a => PlayerDna.Known(p,a))
                ? RoleScores.Evaluate(role,p) : null;
            scores[(p,role)] = value;
        }
        return value * (0.6 + familiarity * 0.02);
    }
    public bool CanAdd(PlayerRecord p) =>
        (original.Length == 0 || p.Gender == original[0].Gender) &&
        !original.Concat(changes.Values.Select(c => c.Player)).Any(q => q.Address == p.Address || p.Id is > 0 && p.Id == q.Id);
    public void Simulate(PlanChange change)
    {
        if (!Enum.IsDefined(change.Action) || change.Fee is < 0 || change.WeeklyWage is < 0 ||
            (change.Action == PlanAction.Sign ? !CanAdd(change.Player) : !original.Contains(change.Player)))
            throw new ArgumentException(nameof(change));
        changes[change.Player.Address] = change;
        RefreshPlayers();
    }
    public void Revert(PlayerRecord p)
    {
        changes.Remove(p.Address);
        foreach (var key in scores.Keys.Where(k => k.Item1 == p).ToArray()) scores.Remove(key);
        RefreshPlayers();
    }
    void RefreshPlayers()
    {
        Available = original.Where(p => !changes.ContainsKey(p.Address))
            .Concat(changes.Values.Where(c => c.Action == PlanAction.Sign).Select(c => c.Player)).ToArray();
        if (!Manual) { BestXI(); return; }
        for (int i = 0; i < starters.Length; i++)
            if (starters[i] is { } p && !Available.Contains(p)) starters[i] = null;
        UpdateCover();
    }
    public bool Assign(int i, PlayerRecord? player)
    {
        if (player != null && (!Available.Contains(player) || Fit(i,player) == null)) return false;
        int from = player == null ? -1 : Array.IndexOf(starters, player);
        if (from == i) return true;
        if (from >= 0) starters[from] = starters[i] is { } old && Fit(from, old) != null ? old : null;
        starters[i] = player;
        Manual = true;
        UpdateCover();
        return true;
    }
    public void BestXI()
    {
        Manual = false;
        Optimize(Available).CopyTo(starters,0);
        UpdateCover();
    }
    void Rebaseline()
    {
        BaselineXI = Optimize(original);
        var cover = Optimize(original.Except(BaselineXI.OfType<PlayerRecord>()).ToArray());
        Baseline = Summary(BaselineXI,cover,baseline:true);
    }
    void UpdateCover()
    {
        Cover = Optimize(Available.Except(starters.OfType<PlayerRecord>()).ToArray());
        Totals = Summary(starters,Cover,baseline:false);
    }
    PlanTotals Summary(IReadOnlyList<PlayerRecord?> xi, IReadOnlyList<PlayerRecord?> cover, bool baseline)
    {
        long? wages = 0, funds = budget;
        foreach (var p in original)
            if (baseline || !changes.TryGetValue(p.Address,out var c) || c.Action != PlanAction.Sell)
                wages += Wage(p);
        if (!baseline) foreach (var change in changes.Values)
        {
            if (change.Action == PlanAction.Sell) funds += change.Fee;
            if (change.Action == PlanAction.Sign) { wages += change.WeeklyWage; funds -= change.Fee; }
        }
        var filled = xi.Select((p,i) => p == null ? null : Fit(i,p)).OfType<double>().ToArray();
        return new(filled.Length == 11 ? filled.Average() : null, filled.Length, cover.Count(p => p != null), wages, funds);
    }
    public long? PlannedWage(PlayerRecord p) => changes.TryGetValue(p.Address, out var c) && c.Action == PlanAction.Sign
        ? c.WeeklyWage : Wage(p);
    public static long? Wage(PlayerRecord p) => p.Contract?.Wage is >= 0 and var wage ? wage : null;

    PlayerRecord?[] Optimize(IReadOnlyList<PlayerRecord> pool)
    {
        var weights = new double[slots.Length,pool.Count];
        for (int i = 0; i < slots.Length; i++)
            for (int j = 0; j < pool.Count; j++)
                if (Fit(i,pool[j]) is double fit) weights[i,j] = 1200 + fit;
        return Assignment(weights).Select(j => j < 0 ? null : pool[j]).ToArray();
    }

    // Rectangular Hungarian assignment. One dummy column per slot allows an incomplete XI.
    // The fill bonus exceeds any possible difference in total fit across eleven players.
    internal static int[] Assignment(double[,] weights)
    {
        int n = weights.GetLength(0), count = weights.GetLength(1), m = count + n;
        var u = new double[n+1];
        var v = new double[m+1];
        var owner = new int[m+1];
        var prev = new int[m+1];
        var gap = new double[m+1];
        var seen = new bool[m+1];
        for (int row = 1; row <= n; row++)
        {
            owner[0] = row;
            Array.Fill(gap,double.PositiveInfinity);
            Array.Clear(seen);
            int j = 0;
            do
            {
                seen[j] = true;
                int i = owner[j], next = 0;
                double step = double.PositiveInfinity;
                for (int k = 1; k <= m; k++)
                {
                    if (seen[k]) continue;
                    double cost = -(k <= count ? weights[i-1,k-1] : 0) - u[i] - v[k];
                    if (cost < gap[k]) { gap[k] = cost; prev[k] = j; }
                    if (gap[k] < step) { step = gap[k]; next = k; }
                }
                for (int k = 0; k <= m; k++)
                    if (seen[k]) { u[owner[k]] += step; v[k] -= step; }
                    else gap[k] -= step;
                j = next;
            } while (owner[j] != 0);
            do
            {
                int previous = prev[j];
                owner[j] = owner[previous];
                j = previous;
            } while (j != 0);
        }
        var result = Enumerable.Repeat(-1,n).ToArray();
        for (int j = 1; j <= count; j++)
            if (owner[j] > 0 && weights[owner[j]-1,j-1] > 0) result[owner[j]-1] = j-1;
        return result;
    }
}
