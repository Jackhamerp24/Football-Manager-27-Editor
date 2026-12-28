using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Players;

public sealed record DevelopmentPoint(DateOnly Day, int Ca, int Pa, int Rca, byte[] Ratings, string Club, bool Editor)
{
    public int? Value(PlayerAttribute field) => Ratings[(int)field] is >= 1 and <= 20 ? Ratings[(int)field] : null;

    public static DevelopmentPoint Read(PlayerRecord p, DateOnly day, bool edited)
    {
        var values = new byte[Enum.GetValues<PlayerAttribute>().Length];
        foreach (var field in Enum.GetValues<PlayerAttribute>())
            if (PlayerDna.Known(p,field)) values[(int)field] = (byte)p.Attribute(field);
        return new(day,p.CurrentAbility,p.PotentialAbility,RcaCalculator.Calculate(p),values,p.ClubName,edited);
    }
}

public sealed record TrackedPlayer(int Id, string Name, string Identity, DateOnly Born, DevelopmentPoint[] Points)
{
    public static string IdentityOf(PlayerRecord p) => string.IsNullOrWhiteSpace(p.FullName) ? p.DisplayName : p.FullName;
    public bool Matches(PlayerRecord p) => Id == p.Id && Born == p.DateOfBirth && Identity == IdentityOf(p);
    [JsonIgnore] public DevelopmentPoint Latest => Points[^1];

    // Use actual measurements only. A gap longer than one month around the requested start
    // is not evidence of a 3/6/12-month change. The chart can still show the shorter history.
    public DevelopmentPoint? Baseline(int months)
    {
        if (Points.Length < 2) return null;
        if (months == 0) return Points[0];
        var cutoff = Latest.Day.AddMonths(-months);
        var point = Points.LastOrDefault(p => p.Day <= cutoff);
        return point != null && point.Day >= cutoff.AddMonths(-1) ? point : null;
    }

    public TrackedPlayer Add(DevelopmentPoint point)
    {
        if (point.Day < Latest.Day) throw new InvalidOperationException("Earlier save");
        var sameDay = point.Day == Latest.Day;
        if (sameDay && Latest.Editor) point = point with { Editor = true };
        if (sameDay && point.Ca == Latest.Ca && point.Pa == Latest.Pa && point.Rca == Latest.Rca &&
            point.Club == Latest.Club && point.Editor == Latest.Editor && point.Ratings.SequenceEqual(Latest.Ratings)) return this;
        // Preserve the initial observation even when a player is edited on the first day.
        DevelopmentPoint[] next = sameDay && Points.Length > 1 ? [.. Points[..^1],point] : [.. Points,point];
        if (next.Length > 120)
        {
            // Retain a monthly history before dropping the oldest months.
            next = next.GroupBy(p => (p.Day.Year,p.Day.Month)).Select(g =>
                g.Last() with { Editor = g.Any(p => p.Editor) }).TakeLast(120).ToArray();
        }
        return this with { Points = next };
    }
}

public sealed record DevelopmentBook(string Career, string Name, DateOnly Day, TrackedPlayer[] Players)
{
    public const int Limit = 200;
    public bool Due(DateOnly day) => day.Year != Day.Year || day.Month != Day.Month;

    public DevelopmentBook Capture(DateOnly day, IEnumerable<PlayerRecord> records, IReadOnlySet<int> edits,
        bool allowNew = false)
    {
        if (day < Day) throw new InvalidOperationException("Earlier save");
        var byId = Players.ToDictionary(p => p.Id);
        foreach (var p in records)
        {
            if (p.Id is not > 0 || p.DateOfBirth == null || string.IsNullOrWhiteSpace(p.DisplayName) ||
                p.CurrentAbility is < 1 or > 200 || p.PotentialAbility is < 1 or > 200) continue;
            int id = p.Id.Value;
            if (byId.TryGetValue(id,out var old))
            {
                if (old.Matches(p)) byId[id] = old.Add(DevelopmentPoint.Read(p,day,edits.Contains(id)));
            }
            else if (allowNew)
            {
                if (byId.Count >= Limit) throw new InvalidOperationException("Watchlist full");
                byId.Add(id,new(id,p.DisplayName,TrackedPlayer.IdentityOf(p),p.DateOfBirth.Value,
                    [DevelopmentPoint.Read(p,day,false)]));
            }
        }
        return this with { Day = day, Players = byId.Values.ToArray() };
    }
}

[JsonSerializable(typeof(DevelopmentBook))]
internal partial class DevelopmentJson : JsonSerializerContext;

public sealed class DevelopmentStore
{
    readonly string directory;
    public string Career { get; }

    public DevelopmentStore(string root, IEnumerable<StaffRecord> humans)
    {
        var managers = humans.OrderBy(s => s.Id).ToArray();
        if (managers.Length == 0 || managers.Any(s => s.Id <= 0) || managers.DistinctBy(s => s.Id).Count() != managers.Length)
            throw new InvalidOperationException("Unknown managers");
        // Manager identity narrows the choices. The user still selects a named timeline
        // on every load, since two branches may have exactly the same managers.
        string key = string.Join("|",managers.Select(s => $"{s.Id}:{s.DateOfBirth?.DayNumber}:{s.FullName ?? s.DisplayName}"));
        Career = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        directory = Path.Combine(root,Career);
    }

    public static bool Valid(string name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 36 &&
        name.Trim() == name && !name.Any(char.IsControl);

    string FileFor(string name)
    {
        if (!Valid(name)) throw new ArgumentException(nameof(name));
        return Path.Combine(directory,Convert.ToHexString(Encoding.UTF8.GetBytes(name))+".json");
    }

    public IEnumerable<string> Names()
    {
        if (!Directory.Exists(directory)) yield break;
        foreach (string file in Directory.EnumerateFiles(directory,"*.json"))
        {
            string name;
            try { name = Encoding.UTF8.GetString(Convert.FromHexString(Path.GetFileNameWithoutExtension(file))); }
            catch (FormatException) { continue; }
            if (Valid(name)) yield return name;
        }
    }

    public DevelopmentBook Load(string name)
    {
        using var stream = File.OpenRead(FileFor(name));
        if (stream.Length > 16_000_000) throw new InvalidDataException();
        var book = JsonSerializer.Deserialize(stream,DevelopmentJson.Default.DevelopmentBook);
        int count = Enum.GetValues<PlayerAttribute>().Length;
        if (book == null || book.Career != Career || book.Name != name || book.Day.Year < 2 ||
            book.Players is not { Length: <= DevelopmentBook.Limit } ||
            book.Players.Any(p => p == null || p.Id <= 0 || string.IsNullOrWhiteSpace(p.Name) ||
                p.Points is not { Length: > 0 and <= 120 } ||
                p.Points.Any(v => v == null || v.Day.Year < 2 || v.Day > book.Day || v.Ratings?.Length != count) ||
                !p.Points.Select(v => v.Day).SequenceEqual(p.Points.Select(v => v.Day).Order())) ||
            book.Players.DistinctBy(p => p.Id).Count() != book.Players.Length) throw new InvalidDataException();
        return book;
    }

    public void Save(DevelopmentBook book, bool create = false)
    {
        if (book.Career != Career) throw new InvalidDataException();
        Directory.CreateDirectory(directory);
        var path = FileFor(book.Name);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temp))
            {
                JsonSerializer.Serialize(stream,book,DevelopmentJson.Default.DevelopmentBook);
                if (stream.Length > 16_000_000) throw new InvalidDataException();
            }
            File.Move(temp,path,!create);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
