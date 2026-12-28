using Avalonia.Controls;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using static Fm27Editor.App.Loc;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    DevelopmentSession? development;
    DevelopmentWindow? developmentWindow;

    void ShowDevelopment(IReadOnlyList<PlayerRecord>? add = null)
    {
        if (busy || backend.SaveChanged || backend.Data is not { } data)
        {
            status.Text = S("Load game first");
            return;
        }
        if (development == null)
        {
            try
            {
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Fm27Editor","Development");
                var store = new DevelopmentStore(root,data.HumanManagers);
                var game = data.Session;
                DateOnly? Day()
                {
                    if (backend.SaveChanged || backend.Data != data || busy) return null;
                    game.LoadState.Refresh();
                    return game.LoadState.SaveChanged ? null : game.ReadGameDate();
                }
                var offsets = game.Profile.Attributes.Values.Append(game.Profile.Fields.CurrentAbility)
                    .Append(game.Profile.Fields.PotentialAbility).Distinct().ToArray();
                development = new DevelopmentSession(store,data.Players,Day,game.Players.Reload,offsets);
                backend.RatingWrite += development.Observe;
                development.Failed += message => status.Text = message;
            }
            catch (Exception ex)
            {
                status.Text = T("Cannot identify this career. Reload the game data.","Không nhận diện được sự nghiệp. Hãy tải lại dữ liệu.") + " " + UserMessage.For(ex);
                return;
            }
        }
        if (developmentWindow == null)
        {
            var window = new DevelopmentWindow(development,p => { ShowDetailTab(p); Activate(); });
            developmentWindow = window;
            window.Closed += (_,_) => developmentWindow = null;
            window.Show(this);
        }
        if (developmentWindow.WindowState == WindowState.Minimized) developmentWindow.WindowState = WindowState.Normal;
        developmentWindow.Activate();
        if (add is { Count: > 0 }) developmentWindow.AddSelection(add);
    }

    void CloseDevelopment()
    {
        marketWindow?.Close();
        developmentWindow?.Close();
        if (development == null) return;
        backend.RatingWrite -= development.Observe;
        development.Stop();
        development = null;
    }
}

/// <summary>One explicitly selected timeline per load. Only watched addresses are refreshed.</summary>
internal sealed class DevelopmentSession(DevelopmentStore store, IReadOnlyList<PlayerRecord> pool,
    Func<DateOnly?> currentDay, Func<ulong,PlayerRecord?> read, int[] offsets)
{
    public IReadOnlyList<PlayerRecord> Pool => pool;
    public DevelopmentBook? Book { get; private set; }
    public bool Busy { get; private set; }
    public string Message { get; private set; } = "";
    public event Action? Changed;
    public event Action<string>? Failed;
    readonly object gate = new();
    Dictionary<ulong,int> fields = [];
    HashSet<int> edits = [];
    Dictionary<int,PlayerRecord> live = [];
    DateOnly? stable;
    bool stopped, paused;
    public string[] Names => store.Names().Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
    public PlayerRecord? Find(int id) => live.GetValueOrDefault(id);
    public void Stop() => stopped = true;

    public void Observe(ulong address,int length)
    {
        lock (gate)
        {
            if (fields.Count == 0) return;
            if (length <= 128)
            {
                for (int i = 0; i < length; i++)
                    if (fields.TryGetValue(address+(ulong)i,out int id)) edits.Add(id);
            }
            else
                foreach (var pair in fields)
                    if (pair.Key >= address && pair.Key-address < (ulong)length) edits.Add(pair.Value);
        }
    }

    public void Tick()
    {
        if (Book == null || Busy || paused || stopped || Book.Players.Length == 0) return;
        DateOnly? day;
        try { day = currentDay(); }
        catch { stable = null; return; }
        if (day == null || stable != day) { stable = day; return; }
        lock (gate)
            if (edits.Count == 0 && !Book.Due(day.Value) && day.Value >= Book.Day) return;
        _ = CaptureAsync(automatic:true);
    }

    public Task ActivateAsync(string name,bool create,IReadOnlyList<PlayerRecord>? add = null) =>
        Run(async day =>
        {
            var book = create ? new DevelopmentBook(store.Career,name,day,[]) : await Task.Run(() => store.Load(name));
            if (book.Day > day) throw Earlier(book.Day);
            await Capture(book,new(),day,add,create,true);
        });

    public Task CaptureAsync(IReadOnlyList<PlayerRecord>? add = null, bool automatic = false) =>
        Run(day => Book is { } book ? Capture(book,new(live),day,add,false,false) : Task.CompletedTask,automatic);

    public Task RemoveAsync(int id) => Run(async day =>
    {
        if (Book is not { } book) return;
        if (day < book.Day) throw Earlier(book.Day);
        var next = book with { Players = book.Players.Where(p => p.Id != id).ToArray() };
        var players = new Dictionary<int,PlayerRecord>(live);
        players.Remove(id);
        await Persist(next,players,false,false);
    });

    async Task Capture(DevelopmentBook book, Dictionary<int,PlayerRecord> matched, DateOnly day,
        IReadOnlyList<PlayerRecord>? add, bool create, bool switching)
    {
        if (day < book.Day) throw Earlier(book.Day);
        var tracked = book.Players.ToDictionary(p => p.Id);
        var wanted = new HashSet<int>(tracked.Keys);
        if (add != null)
            foreach (var p in add)
            {
                if (p.Id is > 0) wanted.Add(p.Id.Value);
                if (wanted.Count > DevelopmentBook.Limit)
                    throw new InvalidOperationException(T("Maximum 200 players. Use another list.","Tối đa 200 cầu thủ. Hãy dùng danh sách khác."));
            }
        if (matched.Count != wanted.Count)
        {
            var unresolved = wanted.Except(matched.Keys).ToHashSet();
            var duplicates = new HashSet<int>();
            foreach (var p in pool)
                if (p.Id is int id && unresolved.Contains(id) &&
                    (!tracked.TryGetValue(id,out var old) || old.Matches(p)) && !matched.TryAdd(id,p))
                    duplicates.Add(id);
            foreach (int id in duplicates) matched.Remove(id);
        }
        var fresh = new Dictionary<int,PlayerRecord>();
        HashSet<int> dirty;
        lock (gate) { dirty = edits; edits = []; }
        try
        {
            int batch = 0;
            foreach (var (id,previous) in matched)
            {
                if (stopped) return;
                if (batch % 16 == 0 && currentDay() != day)
                    throw new InvalidOperationException(T("Game changed. Reload first.","Game đã thay đổi. Hãy tải lại."));
                var p = read(previous.Address);
                if (p != null && !string.IsNullOrWhiteSpace(p.DisplayName) && p.Id == id && previous.DateOfBirth == p.DateOfBirth &&
                    TrackedPlayer.IdentityOf(previous) == TrackedPlayer.IdentityOf(p) &&
                    p.DateOfBirth != null && p.CurrentAbility is >= 1 and <= 200 && p.PotentialAbility is >= 1 and <= 200)
                {
                    p.GameDate = day;
                    fresh[id] = p;
                }
                if (++batch % 16 == 0) await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
            }
            if (stopped) return;
            var next = fresh.Count == 0 ? book : book.Capture(day,fresh.Values,dirty,add != null);
            int missing = next.Players.Count(p => !fresh.ContainsKey(p.Id));
            int skipped = add?.Count(p => p.Id == null || !fresh.ContainsKey(p.Id.Value)) ?? 0;
            if (missing + skipped > 0)
                Message = T($"{missing} unavailable, {skipped} skipped. Check player identity and ratings.",
                    $"{missing} chưa đọc được, bỏ qua {skipped}. Kiểm tra danh tính và chỉ số cầu thủ.");
            if (currentDay() != day) throw new InvalidOperationException(T("Game date changed. Refresh again.","Ngày trong game đã đổi. Hãy cập nhật lại."));
            await Persist(next,fresh,create,switching);
            if (fresh.Count == 0 && next.Players.Length > 0) paused = true;
        }
        catch
        {
            lock (gate) edits.UnionWith(dirty);
            throw;
        }

    }

    async Task Persist(DevelopmentBook next, Dictionary<int,PlayerRecord> fresh, bool create, bool switching)
    {
        if (stopped) return;
        await Task.Run(() => store.Save(next,create));
        if (stopped) return;
        Book = next;
        live = fresh;
        if (switching || fields.Count != live.Count*offsets.Length ||
            offsets.Length > 0 && live.Values.Any(p => !fields.ContainsKey(p.Address+(ulong)offsets[0])))
        {
            var index = new Dictionary<ulong,int>();
            foreach (var (id,p) in live)
                foreach (var offset in offsets) index[p.Address+(ulong)offset] = id;
            lock (gate)
            {
                fields = index;
                edits.RemoveWhere(id => !live.ContainsKey(id));
            }
        }
        paused = false;
    }

    static InvalidOperationException Earlier(DateOnly day) => new(T(
        $"This list already reaches {DateSetting.Format(day)}. Create a new list for this earlier save.",
        $"Danh sách đã có dữ liệu tới {DateSetting.Format(day)}. Hãy tạo danh sách mới cho bản lưu cũ hơn."));

    async Task Run(Func<DateOnly,Task> work, bool automatic = false)
    {
        if (Busy || stopped) return;
        Busy = true;
        Message = "";
        Changed?.Invoke();
        try
        {
            if (currentDay() is not { } day) throw new InvalidOperationException(S("Load game first"));
            await work(day);
        }
        catch (Exception ex)
        {
            if (automatic) paused = true;
            Message = ex is InvalidOperationException ? ex.Message :
                T("Cannot read or save the watchlist. Check local storage.","Không thể đọc hoặc lưu danh sách. Kiểm tra bộ nhớ cục bộ.");
            if (!stopped) Failed?.Invoke(Message);
        }
        finally { Busy = false; if (!stopped) Changed?.Invoke(); }
    }
}
