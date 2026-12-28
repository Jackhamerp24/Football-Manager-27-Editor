using System.Diagnostics;
using System.Text.Json;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Staff;

// Deliberately Tools-only. Never serialize process pointers, raw memory, or personal names.
internal static class StaffQa
{
    internal record State(string Post, int? Wage, int? Type, bool? Rolling, DateOnly? Started,
        DateOnly? Expires, DateOnly? Born, int CA, int PA, string Attributes, string Personality, string? Roles);
    internal record Frame(DateTimeOffset At, Dictionary<int, State> People, string[] Issues);
    internal record Trace(string Build, DateOnly Day, string[] Steps, List<Frame> Frames, string? Failure = null);
    internal record Report(string[] Problems, string[] Changes);
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    static Dictionary<int, string> Targets(string step)
    {
        var result = new Dictionary<int, string>();
        foreach (var part in step.Split(','))
        {
            if (part.Split('=') is not [var id, var post] || !int.TryParse(id, out int uid) || uid <= 0 ||
                (post != "free" && (post.Split('/') is not [var club, var squad, var job] ||
                    !int.TryParse(club, out int c) || c <= 0 || !int.TryParse(squad, out int s) || s < 0 ||
                    !byte.TryParse(job, out _))) || !result.TryAdd(uid, post))
                throw new ArgumentException($"Invalid target {part}. Use UID=clubId/squadIndex/job or UID=free.");
        }
        return result;
    }

    internal static Report Evaluate(Trace run, Trace? reference = null)
    {
        var errors = new List<string>();
        var changes = new List<string>();
        if (run.Failure != null) errors.Add(run.Failure);
        if (run.Steps.Length == 0 || run.Frames.Count != run.Steps.Length + 1)
            errors.Add($"Incomplete scenario. Expected {run.Steps.Length + 1} frames, found {run.Frames.Count}.");
        if (reference != null)
        {
            if (Evaluate(reference).Problems.Length > 0) errors.Add("Reference did not pass.");
            if (reference.Day != run.Day || !reference.Steps.SequenceEqual(run.Steps))
                errors.Add("Reference date or steps differ.");
        }
        for (int i = 0; i < run.Frames.Count; i++)
        {
            var frame = run.Frames[i];
            errors.AddRange(frame.Issues.Select(x => $"{i} {x}"));
            foreach (var (id, state) in frame.People)
            {
                if (state.Post == "free")
                {
                    if (state.Wage != null || state.Started != null || state.Expires != null || state.Type != null || state.Rolling != null)
                        errors.Add($"{i} {id} free agent retains contract fields.");
                }
                else if (state.Wage == null || state.Type == null || state.Started == null ||
                         state.Rolling == null || state.Rolling == false && (state.Expires == null || state.Expires < state.Started))
                    errors.Add($"{i} {id} incomplete or inverted contract.");
            }
            var initial = run.Frames[0].People;
            if (initial.Count == 0 || !initial.Keys.ToHashSet().SetEquals(frame.People.Keys))
                errors.Add($"{i} Missing or changed participants.");
            if (reference != null && i < reference.Frames.Count)
                Compare(reference.Frames[i].People, frame.People, $"Reference step {i}", errors);
            if (i == 0 || i > run.Steps.Length) continue;
            var previous = run.Frames[i - 1].People;
            string step = run.Steps[i - 1];
            if (previous.OrderBy(x => x.Key).SequenceEqual(frame.People.OrderBy(x => x.Key)))
                errors.Add($"{i} No observed change.");
            if (step == "undo")
            {
                if (i < 2) errors.Add("Undo requires an earlier action.");
                else Compare(run.Frames[i - 2].People, frame.People, $"Undo step {i}", errors);
            }
            else
            {
                var targets = Targets(step);
                foreach (var (id, post) in targets)
                {
                    if (frame.People.GetValueOrDefault(id)?.Post != post)
                        errors.Add($"{i} {id} expected {post}, observed {frame.People.GetValueOrDefault(id)?.Post ?? "missing"}.");
                    if (previous.GetValueOrDefault(id)?.Post == post) errors.Add($"{i} {id} already held {post}.");
                }
                foreach (var (id, now) in frame.People)
                {
                    if (!previous.TryGetValue(id, out var old)) continue;
                    var expected = targets.ContainsKey(id) ? old with { Post = now.Post, Wage = now.Wage,
                        Started = now.Started, Expires = now.Expires, Rolling = now.Rolling, Type = now.Type } : old;
                    Diff(expected, now, $"Unexpected {i} {id}", errors);
                }
            }
            Compare(previous, frame.People, $"Step {i}", changes);
        }
        return new(errors.ToArray(), changes.ToArray());
    }

    static void Compare(Dictionary<int, State> a, Dictionary<int, State> b, string label, List<string> output)
    {
        foreach (int id in a.Keys.Union(b.Keys))
            if (a.TryGetValue(id, out var old) && b.TryGetValue(id, out var now))
                Diff(old, now, $"{label} {id}", output);
            else output.Add($"{label} participant {id} differs.");
    }

    static void Diff(State old, State now, string label, List<string> output)
    {
        if (old == now) return;
        var after = JsonSerializer.SerializeToElement(now);
        foreach (var field in JsonSerializer.SerializeToElement(old).EnumerateObject())
        {
            var value = after.GetProperty(field.Name);
            if (field.Name == nameof(State.Roles) && old.Roles is { } a && now.Roles is { } b &&
                a.Length == b.Length && a.Length == 2 * Enum.GetValues<StaffRole>().Length)
            {
                var before = Convert.FromHexString(a);
                var next = Convert.FromHexString(b);
                for (int i = 0; i < before.Length; i++)
                    if (before[i] != next[i]) output.Add($"{label} Roles.{(StaffRole)i} {before[i]} -> {next[i]}");
                continue;
            }
            if (!JsonElement.DeepEquals(field.Value, value))
                output.Add($"{label} {field.Name} {field.Value.GetRawText()} -> {value.GetRawText()}");
        }
    }

    // Ephemeral addresses only for this attachment. A replacement is valid, a departed holder is not.
    internal sealed class Posts
    {
        readonly Dictionary<ulong, (int Id, ulong Staff)> seen = new();

        internal IEnumerable<string> Check(Dictionary<ulong, (int Id, ulong Staff)> current, Func<ulong, ulong> read)
        {
            foreach (var (slot, former) in seen)
                if (!current.ContainsKey(slot) && read(slot) == former.Staff)
                    yield return $"{former.Id} remains in a previous post.";
            foreach (var (slot, holder) in current)
            {
                if (read(slot) != holder.Staff) yield return $"{holder.Id} inconsistent post holder.";
                seen[slot] = holder;
            }
        }
    }

    static Frame Capture(GameSession game, StaffRecord[] people, DateOnly date, Posts posts)
    {
        game.LoadState.EnsureWritable(); // Read-only session. This checks the save counter and player list.
        var current = new Dictionary<ulong, (int, ulong)>();
        var states = new Dictionary<int, State>();
        var issues = new List<string>();
        var memory = game.Memory;
        var profile = game.Profile;
        var offsets = profile.Staff!;
        var moves = new StaffMoveService(memory, profile, game.ModuleBase);
        foreach (var original in people)
        {
            var p = game.Staff.ReloadSame(original) ?? throw new InvalidDataException($"Lost staff identity {original.Id}.");
            var contract = game.StaffContracts.Read(p);
            ulong ptr = memory.ReadUInt64(p.Address + (ulong)offsets.Job);
            string post = "free";
            if (ptr != 0 || p.JobCode != null || p.TeamAddress != 0 || p.Club != null)
            {
                post = "unknown";
                if (contract == null || ptr != contract.Address || ptr == 0 ||
                    memory.ReadUInt64(ptr + (ulong)offsets.JobPerson) != p.Address + (ulong)offsets.JobPersonAnchor ||
                    memory.ReadUInt64(ptr + (ulong)offsets.JobTeam) != p.TeamAddress)
                    issues.Add($"{p.Id} missing contract or owner/team mismatch.");
                if (contract?.Started > contract?.Expires && !contract.Rolling)
                    issues.Add($"{p.Id} inverted contract dates.");
                if (p.Club is { } club && profile.Club?.Id is int id && p.JobCode is short job)
                {
                    int clubId = BitConverter.ToInt32(memory.Read(club.Address + (ulong)id, 4));
                    var squad = moves.Squads(new(club.Address, clubId, club.Name, club.ShortName, 0, []))
                        .SingleOrDefault(x => x.Address == p.TeamAddress);
                    if (squad != null && clubId > 0) post = $"{clubId}/{squad.Index}/{job}";
                    ulong slot = job switch
                    {
                        16 when offsets.Allowances is { } a => p.TeamAddress + (ulong)a.TeamManager,
                        10 when offsets.ClubFootballDirector is int d => club.Address + (ulong)d,
                        _ => 0
                    };
                    if (job is 16 or 10 && (slot == 0 || !current.TryAdd(slot, (p.Id, p.StaffAddress))))
                        issues.Add($"{p.Id} unavailable or inconsistent post holder.");
                }
                if (post == "unknown") issues.Add($"{p.Id} could not resolve club, squad and job.");
            }
            states.Add(p.Id, new(post, contract?.Wage, contract?.Type, contract?.Rolling,
                contract?.Started, contract?.Expires, p.DateOfBirth, p.CurrentAbility, p.PotentialAbility,
                Convert.ToHexString(p.Attributes), Convert.ToHexString(p.Personality),
                p.Roles == null ? null : Convert.ToHexString(p.Roles)));
        }
        issues.AddRange(posts.Check(current, addr => memory.ReadUInt64(addr)));
        game.LoadState.EnsureWritable();
        if (game.ReadGameDate() != date) throw new InvalidDataException("Game date changed during the scenario.");
        return new(DateTimeOffset.UtcNow, states, issues.ToArray());
    }

    internal static bool Same(Frame x, Frame y) => x.Issues.SequenceEqual(y.Issues) &&
        x.People.OrderBy(p => p.Key).SequenceEqual(y.People.OrderBy(p => p.Key));

    static Trace Watch(string dir, int seconds, int[] ids, string[] steps, string offsets)
    {
        if (seconds is < 1 or > 1800 || ids.Length is < 1 or > 32 || steps.Length is < 1 or > 100 ||
            ids.Distinct().Count() != ids.Length || ids.Any(id => id <= 0))
            throw new ArgumentException("Use 1-1800 seconds, 1-32 distinct positive staff IDs and 1-100 steps.");
        for (int i = 0; i < steps.Length; i++)
        {
            if (steps[i] == "undo")
            {
                if (i == 0 || steps[i-1] == "undo") throw new ArgumentException("Undo must immediately follow an action.");
            }
            else if (Targets(steps[i]).Keys.Except(ids).Any()) throw new ArgumentException("Target outside watch list.");
        }
        using var game = GameSession.Attach(GameSession.LoadProfiles(offsets), false);
        var date = game.ReadGameDate() ?? throw new InvalidDataException("Load a save first.");
        var people = game.Staff.LoadAll().Where(x => ids.Contains(x.Id)).OrderBy(x => x.Id).ToArray();
        if (!people.Select(x => x.Id).SequenceEqual(ids.Order())) throw new InvalidDataException("Missing or duplicate staff ID.");
        if (Directory.Exists(dir)) throw new IOException("Choose a new directory for each QA run.");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "trace.json");
        using (File.Open(path, FileMode.CreateNew, FileAccess.Write)) { }
        var run = new Trace(game.Profile.Build, date, steps, []);
        void Save()
        {
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(run, Json));
            File.Move(path + ".tmp", path, true);
        }
        try
        {
            var clock = Stopwatch.StartNew();
            var posts = new Posts();
            Frame? candidate = null;
            while (clock.Elapsed.TotalSeconds < seconds && run.Frames.Count <= steps.Length)
            {
                var frame = Capture(game, people, date, posts);
                if (candidate != null && Same(candidate, frame) &&
                    (run.Frames.Count == 0 || !Same(run.Frames[^1], frame)))
                {
                    run.Frames.Add(frame);
                    Save();
                    Console.WriteLine($"Frame {run.Frames.Count - 1} " +
                        string.Join(", ", frame.People.Select(x => $"{x.Key}={x.Value.Post}")));
                    if (frame.Issues.Length != 0) break;
                }
                candidate = frame;
                Thread.Sleep(350);
            }
            if (run.Frames.LastOrDefault()?.Issues.Length > 0)
                run = run with { Failure = "Stopped on an inconsistent frame. See the recorded issues." };
            else if (run.Frames.Count <= steps.Length)
                run = run with { Failure = $"Timed out after {seconds}s awaiting stable frame {run.Frames.Count}." };
        }
        catch (Exception ex) { run = run with { Failure = $"Capture stopped ({ex.GetType().Name}). Check the session and staff IDs." }; }
        Save();
        return run;
    }

    public static int Run(string[] args, string offsets)
    {
        static Trace Read(string path) => JsonSerializer.Deserialize<Trace>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Empty QA trace.");
        try
        {
            Report report;
            if (args is ["watch", var dir, var seconds, var ids, .. var steps])
            {
                report = Evaluate(Watch(dir, int.Parse(seconds), ids.Split(',').Select(int.Parse).ToArray(), steps, offsets));
                File.WriteAllText(Path.Combine(dir, "report.json"), JsonSerializer.Serialize(report, Json));
            }
            else if (args is ["history", var trace, var evidence])
            {
                var input = JsonSerializer.Deserialize<StaffHistoryQa.Evidence>(File.ReadAllText(evidence))
                    ?? throw new InvalidDataException("Empty history evidence.");
                report = StaffHistoryQa.Evaluate(Read(trace), input);
                if (report.Problems.Any(x => x.StartsWith("Incomplete history", StringComparison.Ordinal)))
                {
                    Console.Error.WriteLine("Career history INCONCLUSIVE. " + report.Problems[0]);
                    return 3;
                }
            }
            else if (args is ["replay", var path]) report = Evaluate(Read(path));
            else if (args is ["compare", var reference, var actual]) report = Evaluate(Read(actual), Read(reference));
            else throw new ArgumentException("qa watch <new-directory> <seconds> <uid,control,...> <uid=clubId/squadIndex/job|uid=free|undo> ... | qa history <trace.json> <evidence.json> | qa replay <trace.json> | qa compare <reference.json> <actual.json>");
            foreach (string line in report.Changes) Console.WriteLine(line);
            foreach (string line in report.Problems) Console.Error.WriteLine(line);
            var scope = args[0] == "history" ? "Career history" : "Staff and contract fields (history excluded)";
            Console.WriteLine($"{scope} {(report.Problems.Length == 0 ? "PASS" : "FAIL")}");
            return report.Problems.Length == 0 ? 0 : 1;
        }
        catch (Exception ex) { Console.Error.WriteLine($"QA failed: {ex.Message}"); return 2; }
    }
}
