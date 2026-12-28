using static StaffQa;

namespace Fm27Editor.Core.Tests;

public class StaffQaTests
{
    static readonly DateOnly Today = new(2026, 12, 15);
    static readonly State Free = new("free", null, null, null, null, null, new(1986, 1, 1),
        142, 150, "12", "14", "0C0914010101010101010C01010101");
    static readonly State Coach = Free with { Post = "680/0/2", Wage = 1923, Type = 1, Started = Today,
        Rolling = false, Expires = new(2030, 6, 30) };
    static Frame Sample(State target, State? control = null) =>
        new(DateTimeOffset.UtcNow, new() { [1] = target, [2] = control ?? Free }, []);
    static Trace Hire() => new("fixture", Today, ["1=680/0/2"], [Sample(Free), Sample(Coach)]);

    [Fact]
    public void StableSamplesIgnoreCaptureTime()
    {
        var f = Sample(Free);
        Assert.True(Same(f, f with { At = f.At.AddMinutes(1) }));
        Assert.False(Same(f, Sample(Coach)));
        Assert.False(Same(f, f with { Issues = ["stale"] }));
    }

    [Fact]
    public void ComparesEquivalentFieldsAcrossBuilds()
    {
        Assert.Empty(Evaluate(Hire(), Hire() with { Build = "other" }).Problems);
        Assert.NotEmpty(Evaluate(Hire(), Hire() with { Day = Today.AddDays(1) }).Problems);
        Assert.NotEmpty(Evaluate(Hire(), Hire() with { Failure = "timeout" }).Problems);
    }

    [Fact]
    public void ComparisonIncludesContractAndInitialState()
    {
        var actual = Hire();
        actual.Frames[0] = Sample(Free with { CA = 141 });
        actual.Frames[1] = Sample(Coach with { Wage = 100 });
        var report = Evaluate(actual, Hire());
        Assert.Contains(report.Problems, x => x.Contains("Reference step 0 1 CA"));
        Assert.Contains(report.Problems, x => x.Contains("Reference step 1 1 Wage"));
    }

    [Fact]
    public void DetectsRoleRebalancingAndControlDrift()
    {
        var actual = Hire();
        actual.Frames[1] = Sample(Coach with { Roles = "0F0814010101010101010B01010101" }, Free with { PA = 144 });
        var report = Evaluate(actual);
        Assert.Contains(report.Problems, x => x.Contains("Roles.Manager 12 -> 15"));
        Assert.Contains(report.Problems, x => x.Contains("Roles.HeadOfYouthDevelopment 12 -> 11"));
        Assert.Contains(report.Problems, x => x.Contains("2 PA"));
    }

    [Fact]
    public void IncompleteAndMissingSamplesCannotPass()
    {
        var actual = Hire();
        actual.Frames.RemoveAt(1);
        Assert.NotEmpty(Evaluate(actual).Problems);
        actual.Frames.Add(Sample(Coach));
        actual.Frames[1].People.Remove(2);
        Assert.NotEmpty(Evaluate(actual).Problems);
    }

    [Fact]
    public void SimultaneousDismissalAndUndoMustRestoreBothPeople()
    {
        var trace = new Trace("fixture", Today, ["1=680/0/2,2=free", "undo"],
            [Sample(Free, Coach), Sample(Coach), Sample(Free, Coach)]);
        Assert.Empty(Evaluate(trace).Problems);
        trace.Frames[2] = Sample(Free, Coach with { Wage = 123 });
        Assert.Contains(Evaluate(trace).Problems, x => x.Contains("Undo step 2 2 Wage"));
    }

    [Fact]
    public void RejectsStaleOwnershipAndWrongSquad()
    {
        var actual = Hire();
        actual.Frames[1] = Sample(Coach with { Post = "680/1/2" }) with { Issues = ["contract owner"] };
        Assert.Equal(2, Evaluate(actual).Problems.Length);
    }

    [Fact]
    public void ContractPassCannotMaskMissingCareerRow()
    {
        Assert.Empty(Evaluate(Hire()).Problems);
        Assert.NotEmpty(StaffHistoryQa.Evaluate(Hire(), new(1, [[], []])).Problems);
        Assert.Empty(StaffHistoryQa.Evaluate(Hire(), new(1, [[], [new(Coach.Post, Today, null)]])).Problems);
    }

    [Fact]
    public void SameDayRehirePreservesClosedSpell()
    {
        var closed = new StaffHistoryQa.Spell(Coach.Post, Today, Today);
        var open = closed with { End = null };
        Assert.Empty(StaffHistoryQa.Evaluate(Hire(), new(1, [[closed], [closed, open]])).Problems);
        Assert.NotEmpty(StaffHistoryQa.Evaluate(Hire(), new(1, [[closed], [open]])).Problems);
        Assert.NotEmpty(StaffHistoryQa.Evaluate(Hire(), new(1, [[closed], [closed, open, open]])).Problems);
    }

    [Fact]
    public void MoveDismissalAndUndoKeepOlderHistory()
    {
        var manager = Coach with { Post = "602/0/16" };
        var run = new Trace("fixture", Today, ["1=602/0/16", "1=free", "undo"],
            [Sample(Coach), Sample(manager), Sample(Free), Sample(manager)]);
        var a = new StaffHistoryQa.Spell(Coach.Post, Today.AddDays(-100), null);
        var b = a with { End = Today };
        var c = new StaffHistoryQa.Spell(manager.Post, Today, null);
        Assert.Empty(StaffHistoryQa.Evaluate(run, new(1, [[a], [b,c], [b,c with { End = Today }], [b,c]])).Problems);
        Assert.NotEmpty(StaffHistoryQa.Evaluate(run, new(1, [[a], [a,c], [], [b,c]])).Problems);
    }

    [Fact]
    public void ReleasedPostMustStopPointingAtItsOldHolder()
    {
        var posts = new Posts();
        Assert.Empty(posts.Check(new() { [100] = (1, 50) }, _ => 50));
        Assert.Single(posts.Check(new(), _ => 50));
        Assert.Empty(posts.Check(new(), _ => 0));
        Assert.Empty(posts.Check(new() { [100] = (2, 75) }, _ => 75));
        Assert.Single(posts.Check(new() { [100] = (2, 75) }, _ => 50));
    }

    [Fact]
    public void RejectsIncompleteContractsAndOrphanWages()
    {
        var run = Hire();
        run.Frames[0] = Sample(Free with { Wage = 100 });
        run.Frames[1] = Sample(Coach with { Expires = null });
        Assert.Equal(2, Evaluate(run).Problems.Length);
    }

    [Fact]
    public void UnknownHistoryIsDifferentFromObservedEmptyHistory()
    {
        var missing = StaffHistoryQa.Evaluate(Hire(), new(1, [[], null!]));
        Assert.StartsWith("Incomplete history", Assert.Single(missing.Problems));
        Assert.Contains(StaffHistoryQa.Evaluate(Hire(), new(1, [[], []])).Problems,
            p => p.Contains("open history shows none"));
    }
}
