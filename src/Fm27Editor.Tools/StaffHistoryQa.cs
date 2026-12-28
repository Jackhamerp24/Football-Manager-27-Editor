using System.Text.Json;

// Independent, normalized observations in chronological order. The same post
// can appear twice on one day. Preserve order and multiplicity throughout.
internal static class StaffHistoryQa
{
    internal record Spell(string Post, DateOnly Start, DateOnly? End);
    internal record Evidence(int StaffId, Spell[][] Frames);

    internal static StaffQa.Report Evaluate(StaffQa.Trace trace, Evidence evidence)
    {
        var errors = new List<string>();
        var changes = new List<string>();
        int id = evidence.StaffId;
        if (trace.Failure != null || trace.Steps.Length == 0 || trace.Frames.Count != trace.Steps.Length + 1 ||
            evidence.Frames == null || evidence.Frames.Any(x => x == null) ||
            evidence.Frames.Length != trace.Frames.Count || trace.Frames.Any(x => x.Issues.Length != 0 || !x.People.ContainsKey(id)))
            return new(["Incomplete history evidence or inconsistent employment capture."], []);

        for (int i = 0; i < evidence.Frames.Length; i++)
        {
            var rows = evidence.Frames[i];
            string post = trace.Frames[i].People[id].Post;
            if (rows.Zip(rows.Skip(1)).Any(pair => pair.First.End > pair.Second.Start))
                errors.Add($"{i} {id} overlapping or out-of-order primary jobs.");
            if (rows.Any(x => string.IsNullOrWhiteSpace(x.Post) || x.Post == "free" || x.Start == default || x.Start > trace.Day ||
                              x.End < x.Start || x.End > trace.Day))
                errors.Add($"{i} {id} invalid history dates or post.");
            var open = rows.Where(x => x.End == null).ToArray();
            if (post == "free" ? open.Length != 0 : open.Length != 1 || open[0].Post != post || rows[^1].End != null)
                errors.Add($"{i} {id} contract says {post}, open history shows {string.Join(", ", open.Select(x => x.Post).DefaultIfEmpty("none"))}.");
            if (i == 0) continue;
            var expected = evidence.Frames[i - 1].ToList();
            var old = trace.Frames[i - 1].People[id].Post;
            if (trace.Steps[i - 1] == "undo" && i >= 2)
                expected = evidence.Frames[i - 2].ToList();
            else if (old != post)
            {
                if (old != "free" && expected.Count > 0)
                    expected[^1] = expected[^1] with { End = trace.Day };
                if (post != "free") expected.Add(new(post, trace.Day, null));
            }
            if (!expected.SequenceEqual(rows))
                errors.Add($"{i} {id} expected {JsonSerializer.Serialize(expected)}, observed {JsonSerializer.Serialize(rows)}.");
            changes.Add($"Step {i} {id} history rows {evidence.Frames[i-1].Length} -> {rows.Length}, open {open.Length}.");
        }
        return new(errors.ToArray(), changes.ToArray());
    }
}
