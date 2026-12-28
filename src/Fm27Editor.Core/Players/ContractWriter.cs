using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Offsets;

namespace Fm27Editor.Core.Players;

/// <summary>Agreed playing time as FM stores it: the index of the value in this list.</summary>
public enum PlayingTime : byte
{
    Unset, Star, ImportantPlayer, RegularStarter, SquadPlayer, ImpactSub, SquadPlayer2, FringePlayer, FringePlayer2,
    EmergencyBackup, BreakthroughProspect, FutureProspect, HotProspect, Youngster, BTeamRegular,
    // Goalkeeper roles, codes 15-19 in FMRTE 27's dropdown order (FMRTE shows "Cup Goalkeeper" for both 16 and 19).
    FirstChoiceGoalkeeper, CupGoalkeeper, DomesticCupGoalkeeper, ContinentalCupGoalkeeper, CupGoalkeeper2,
}

public enum ContractType : short { PartTime = 0, FullTime = 1, Amateur = 2, Youth = 3, NonContract = 6 }

/// <summary>
/// One bonus or clause: int32 value (-1 when unused), int16 parameter (-1, games or years), int16 type.
/// Types seen: 11 one-year extension after league games, 13 wage after reaching club league games,
/// 22 optional extension by club, 32 appearance fee, 34 clean sheet bonus, 38 unused substitute fee, 39 assist bonus.
/// </summary>
public sealed record ContractTerm(int Index, int Value, short Parameter, short Type);

/// <summary>Snapshot of every contract field the profile knows; null where the profile has no offset.</summary>
public sealed record ContractDetails(
    ulong Address, int Wage, DateOnly? Expires, DateOnly? Signed, DateOnly? Started, DateOnly? JoinedClub,
    ContractType? Type, int? LoyaltyBonus, int? SquadNumber, PlayingTime? PlayingTime, PlayingTime? PreviousPlayingTime,
    PlayingTime? FuturePlayingTime,
    int? FuturePlayingTimeYear, int? Happiness, int? PlayingTimeHappiness, bool? LoanListed, IReadOnlyList<ContractTerm> Terms)
{
    /// <summary>The whole status byte (transfer and loan listing); null when the profile has no offset.</summary>
    public byte? StatusFlags { get; init; }
    public TransferListing? Transfer => StatusFlags is { } f ? ContractStatusFlags.Transfer(f) : null;
    public LoanListing? Loan => StatusFlags is { } f ? ContractStatusFlags.Loan(f) : null;
    /// <summary>On Rolling Contract; null when the profile has no offset.</summary>
    public bool? OnRollingContract { get; init; }
}

/// <summary>
/// Reads and writes the player's current contract. Same guards as <see cref="PlayerWriter"/>: the contract
/// object must still be the player's and carry the contract vtable, the field must still hold the snapshot
/// value, and the write is read back.
/// With <paramref name="futureContract"/> it works on that contract instead: the contract of a future transfer (FMRTE's
/// Future Contract tab), which has the same layout; it must still be one the player is offered.
/// </summary>
public sealed class ContractWriter(IProcessMemory memory, OffsetProfile profile, ulong moduleBase, ulong futureContract = 0)
{
    const int DayMask = 0x1FF, MaxClauses = 64;
    ContractOffsets C => profile.Contract ?? throw new InvalidOperationException("Profile has no contract offsets");

    public ContractDetails? Read(PlayerRecord player)
    {
        if (futureContract == 0 && player.Contract is null) return null;
        var info = Require(player);
        ulong a = info.Address;
        var c = C;
        short I16(int o) => BitConverter.ToInt16(memory.Read(a + (ulong)o, 2));
        int I32(int o) => BitConverter.ToInt32(memory.Read(a + (ulong)o, 4));
        byte U8(int o) => memory.Read(a + (ulong)o, 1)[0];
        DateOnly? Date(int? o) => o is { } x ? ToDate(I16(x) & DayMask, I16(x + 2)) : null;
        DateOnly? PlayerDate(int? o) => o is { } x && memory.Read(PlayerFieldAddress(player, x), 4) is var r
            ? ToDate(BitConverter.ToInt16(r) & DayMask, BitConverter.ToInt16(r, 2)) : null;
        return new ContractDetails(
            a, info.Wage, Date(c.ExpiryDate), Date(c.JoinedDate), Date(c.Started), PlayerDate(c.PlayerJoinedClub),
            c.Type is { } t ? (ContractType)U8(t) : null,
            c.LoyaltyBonus is { } l ? I32(l) : null,
            c.SquadNumber is { } n ? (sbyte)U8(n) : null,
            c.PlayingTime is { } p ? (PlayingTime)U8(p) : null,
            c.PreviousPlayingTime is { } pp ? (PlayingTime)U8(pp) : null,
            c.FuturePlayingTime is { } fp ? (PlayingTime)U8(fp) : null,
            c.FuturePlayingTimeYear is { } fy ? I16(fy) : null,
            // Signed bytes: FMRTE shows Bruno Fernandes -20 / 33 (raw 0xEC / 0x21), Mauro Icardi playing time -35.
            c.Happiness is { } h ? (sbyte)U8(h) : null,
            c.PlayingTimeHappiness is { } ph ? (sbyte)U8(ph) : null,
            c.LoanStatusOffset is { } lo && c.LoanStatusMask is { } mask ? (U8(lo) & mask) != 0 : null,
            ReadTerms(a))
        {
            StatusFlags = c.LoanStatusOffset is { } so ? U8(so) : null,
            OnRollingContract = c.RollingContractOffset is { } ro && c.RollingContractMask is { } rm ? (U8(ro) & rm) != 0 : null,
        };
    }

    IReadOnlyList<ContractTerm> ReadTerms(ulong contract)
    {
        if (C.Clauses is not { } o) return [];
        ulong begin = memory.ReadUInt64(contract + (ulong)o), end = memory.ReadUInt64(contract + (ulong)o + 8);
        if (begin == 0 || end < begin || (end - begin) % 8 != 0 || (end - begin) / 8 > MaxClauses) return [];
        var raw = memory.Read(begin, (int)(end - begin));
        return Enumerable.Range(0, raw.Length / 8)
            .Select(i => new ContractTerm(i, BitConverter.ToInt32(raw, i * 8), BitConverter.ToInt16(raw, i * 8 + 4), BitConverter.ToInt16(raw, i * 8 + 6)))
            .ToList();
    }

    /// <summary>Returns null when the clause vector cannot be trusted; an empty list means a valid empty vector.</summary>
    public IReadOnlyList<ContractTerm>? ReadTermsForSearch(PlayerRecord player)
    {
        if (C.Clauses is not { } o) return null;
        ulong address = Require(player).Address + (ulong)o;
        ulong begin = memory.ReadUInt64(address), end = memory.ReadUInt64(address + 8), capacity = memory.ReadUInt64(address + 16);
        if (begin == 0) return end == 0 && capacity == 0 ? [] : null;
        if (end < begin || capacity < end || (end - begin) % 8 != 0 || (capacity - begin) % 8 != 0 || (end - begin) / 8 > MaxClauses) return null;
        if (end == begin) return [];
        var raw = memory.Read(begin, checked((int)(end - begin)));
        return Enumerable.Range(0, raw.Length / 8)
            .Select(i => new ContractTerm(i, BitConverter.ToInt32(raw, i * 8), BitConverter.ToInt16(raw, i * 8 + 4), BitConverter.ToInt16(raw, i * 8 + 6))).ToList();
    }

    internal Action<IProcessMemory> CurrentGuard(PlayerRecord player, bool moving = false)
    {
        var identity = new PlayerWriter(memory, profile, moduleBase).UndoGuard(player);
        ulong slot = PlayerFieldAddress(player, C.PlayerContract);
        ulong contract = player.Contract?.Address ?? throw new StaleObjectException("The player has no contract");
        ulong vtable = moduleBase + C.ContractVtableRva;
        var context = ContractContext(contract, moving, player.ContractTeamAddress);
        return source =>
        {
            identity(source);
            context(source);
            if (source.ReadUInt64(slot) != contract || source.ReadUInt64(contract) != vtable)
                throw new StaleObjectException("The player's contract changed since it was read");
        };
    }

    // FM can recycle the same contract allocation. Bind Undo to its employment context.
    Action<IProcessMemory> ContractContext(ulong contract, bool moving = false, ulong? expectedTeam = null)
    {
        var team = contract + (ulong)C.Team;
        var employer = expectedTeam ?? memory.ReadUInt64(team);
        ulong job = C.Job is int role ? contract + (ulong)role : 0;
        byte position = job == 0 ? (byte)0 : memory.Read(job, 1)[0];
        ulong owner = C.Owner is int offset ? contract + (ulong)offset : 0;
        ulong person = owner == 0 ? 0 : memory.ReadUInt64(owner);
        return source =>
        {
            if ((!moving && source.ReadUInt64(team) != employer) || (owner != 0 && source.ReadUInt64(owner) != person) ||
                (job != 0 && source.Read(job, 1)[0] != position))
                throw new StaleObjectException("The contract owner or team changed");
        };
    }

    Action<IProcessMemory> Guard(PlayerRecord player)
    {
        if (futureContract == 0) return CurrentGuard(player);
        var context = ContractContext(futureContract);
        return source =>
        {
            context(source);
            new ContractWriter(source, profile, moduleBase, futureContract).Require(player);
        };
    }

    void ApplyFields(PlayerRecord player, Action<ContractWriter> prepare)
    {
        MemoryWriteBatch.RunGuarded(memory, Guard(player), staged =>
            prepare(new ContractWriter(staged, profile, moduleBase, futureContract)));
    }

    // Overloads on PlayerRecord: the snapshot comes from the player read (wage, expiry) or a fresh read.
    public void SetWage(PlayerRecord player, int weekly)
    {
        RequireRange(weekly, 0, 10_000_000, "Wage");
        var contract = Require(player);
        using var scope = History.ChangeContext.Describe("Wage");
        ApplyFields(player, staged => staged.Write(contract.Address + (ulong)C.Wage, BitConverter.GetBytes(contract.Wage), BitConverter.GetBytes(weekly)));
    }

    public void SetExpiry(PlayerRecord player, DateOnly date)
    {
        var details = Read(player) ?? throw new StaleObjectException($"0x{player.Address:X} has no contract");
        if (player.Contract!.Expires is { } snap && details.Expires != snap) throw new StaleObjectException("Expiry changed since it was read");
        SetExpiry(player, details, date);
    }

    public void SetPlayingTime(PlayerRecord player, PlayingTime value)
    {
        var details = Read(player) ?? throw new StaleObjectException($"0x{player.Address:X} has no contract");
        SetPlayingTime(player, details, value);
    }

    public PlayingTime? ReadPlayingTime(PlayerRecord player) => player.Contract is null ? null : Read(player)?.PlayingTime;

    // Setters against a ContractDetails snapshot.
    // Contract dates: int16 day of year in the low 9 bits (the bits above are flags, kept as they are) + int16 year.
    public void SetExpiry(PlayerRecord player, ContractDetails s, DateOnly date) => WriteDate(player, At(player, s, C.ExpiryDate), s.Expires, date);

    /// <summary>
    /// Moves the expiry date by whole years (−1 / +1 Year). Re-reads the contract, so it is safe to call per player for
    /// "Apply to all". 29 February moves to 28 February in a non-leap year.
    /// </summary>
    /// <summary>
    /// Renew for N years: the expiry becomes <paramref name="gameDate"/> + N years (the user's rule: count from the game
    /// date, not from the current expiry). Re-reads the contract like <see cref="ShiftExpiry"/>.
    /// </summary>
    public void RenewForYears(PlayerRecord player, int years, DateOnly gameDate)
    {
        RequireRange(years, 1, 20, "Years");
        var details = Read(player) ?? throw new StaleObjectException($"0x{player.Address:X} has no contract");
        SetExpiry(player, details, gameDate.AddYears(years));
    }

    /// <summary>Make it Expire: the expiry becomes <paramref name="gameDate"/> (the user's rule: on the game date).</summary>
    public void MakeExpire(PlayerRecord player, DateOnly gameDate)
    {
        var details = Read(player) ?? throw new StaleObjectException($"0x{player.Address:X} has no contract");
        SetExpiry(player, details, gameDate);
    }

    public void ShiftExpiry(PlayerRecord player, int years)
    {
        if (years == 0) return;
        var details = Read(player) ?? throw new StaleObjectException($"0x{player.Address:X} has no contract");
        var current = details.Expires ?? throw new InvalidOperationException("The contract has no expiry date to move");
        SetExpiry(player, details, current.AddYears(years));
    }
    public void SetSigned(PlayerRecord player, ContractDetails s, DateOnly date) => WriteDate(player, At(player, s, C.JoinedDate), s.Signed, date);
    public void SetStarted(PlayerRecord player, ContractDetails s, DateOnly date) => WriteDate(player, At(player, s, C.Started), s.Started, date);
    /// <summary>Joined Club lives in the player object, not the contract; the player vtable is checked first.</summary>
    public void SetJoinedClub(PlayerRecord player, ContractDetails s, DateOnly date)
    {
        Require(player, s);
        if (!profile.PlayerVtableRvas.Contains(player.VtableRva) || memory.ReadUInt64(player.Address) != moduleBase + player.VtableRva)
            throw new StaleObjectException($"0x{player.Address:X} is no longer a player object");
        int joinedClub = C.PlayerJoinedClub ?? throw new InvalidOperationException("Profile has no joined club offset");
        WriteDate(player, PlayerFieldAddress(player, joinedClub), s.JoinedClub, date);
    }

    /// <summary><paramref name="expected"/> null means the field held "no date" when it was read.</summary>
    void WriteDate(PlayerRecord player, ulong address, DateOnly? expected, DateOnly date, [System.Runtime.CompilerServices.CallerMemberName] string? who = null)
    {
        using var _ = Fm27Editor.Core.History.ChangeContext.DescribeMember(who);
        RequireRange(date.Year, 1901, 2300, "Year");
        var current = memory.Read(address, 4);
        short raw = BitConverter.ToInt16(current);
        if (ToDate(raw & DayMask, BitConverter.ToInt16(current, 2)) != expected)
            throw new StaleObjectException($"Date at 0x{address:X} changed since it was read");
        short day = (short)((raw & ~DayMask) | date.DayOfYear);
        WriteField(player, address, current, [.. BitConverter.GetBytes(day), .. BitConverter.GetBytes((short)date.Year)]);
    }

    public void SetType(PlayerRecord player, ContractDetails s, ContractType type) =>
        WriteField(player, At(player, s, C.Type), [(byte)Need(s.Type, "type")], [(byte)type]);

    public void SetLoyaltyBonus(PlayerRecord player, ContractDetails s, int weekly)
    {
        RequireRange(weekly, 0, 10_000_000, "Loyalty bonus");
        WriteField(player, At(player, s, C.LoyaltyBonus), BitConverter.GetBytes(Need(s.LoyaltyBonus, "loyalty bonus")), BitConverter.GetBytes(weekly));
    }

    /// <summary>-1 clears the number.</summary>
    public void SetSquadNumber(PlayerRecord player, ContractDetails s, int number)
    {
        RequireRange(number, -1, 99, "Squad number");
        WriteField(player, At(player, s, C.SquadNumber), [(byte)(sbyte)Need(s.SquadNumber, "squad number")], [(byte)(sbyte)number]);
    }

    public void SetPlayingTime(PlayerRecord player, ContractDetails s, PlayingTime value) =>
        WriteField(player, At(player, s, C.PlayingTime), [(byte)Need(s.PlayingTime, "playing time")], [(byte)value]);

    public void SetPreviousPlayingTime(PlayerRecord player, ContractDetails s, PlayingTime value) =>
        WriteField(player, At(player, s, C.PreviousPlayingTime), [(byte)Need(s.PreviousPlayingTime, "previous playing time")], [(byte)value]);

    /// <summary>Sets or clears the loan-listed flag, preserving the other bits in its byte.</summary>
    public void SetLoanListed(PlayerRecord player, ContractDetails s, bool listed)
    {
        if (C.LoanStatusOffset is not { } offset || C.LoanStatusMask is not { } mask)
            throw new InvalidOperationException("Profile has no loan status offset");
        if (s.LoanListed is null) throw new InvalidOperationException("Profile has no loan status offset");
        ulong address = At(player, s, offset);
        byte current = memory.Read(address, 1)[0];
        if (((current & mask) != 0) != s.LoanListed.Value)
            throw new StaleObjectException($"Value at 0x{address:X} changed since it was read");
        byte wanted = (byte)(listed ? current | mask : current & ~mask);
        if (wanted != current) WriteField(player, address, [current], [wanted]);
    }

    /// <summary>Sets Transfer Status, keeping every other bit of the status byte. Refuses when the byte changed since it was read.</summary>
    public void SetTransferListing(PlayerRecord player, ContractDetails s, TransferListing value) =>
        SetStatusByte(player, s, f => ContractStatusFlags.WithTransfer(f, value));

    /// <summary>Sets Loan Status, keeping every other bit of the status byte.</summary>
    public void SetLoanListing(PlayerRecord player, ContractDetails s, LoanListing value) =>
        SetStatusByte(player, s, f => ContractStatusFlags.WithLoan(f, value));

    void SetStatusByte(PlayerRecord player, ContractDetails s, Func<byte, byte> change)
    {
        if (C.LoanStatusOffset is not { } offset || s.StatusFlags is not { } read)
            throw new InvalidOperationException("Profile has no contract status offset");
        byte wanted = change(read);
        if (wanted != read) WriteField(player, At(player, s, offset), [read], [wanted]);
    }

    /// <summary>Ticks or clears On Rolling Contract, keeping the other bits of its byte.</summary>
    public void SetRollingContract(PlayerRecord player, ContractDetails s, bool rolling)
    {
        if (C.RollingContractOffset is not { } offset || C.RollingContractMask is not { } mask || s.OnRollingContract is not { } was)
            throw new InvalidOperationException("Profile has no rolling contract offset");
        ulong address = At(player, s, offset);
        byte current = memory.Read(address, 1)[0];
        if (((current & mask) != 0) != was) throw new StaleObjectException($"Value at 0x{address:X} changed since it was read");
        byte wanted = (byte)(rolling ? current | mask : current & ~mask);
        if (wanted != current) WriteField(player, address, [current], [wanted]);
    }

    public void SetFuturePlayingTime(PlayerRecord player, ContractDetails s, PlayingTime value, int year)
    {
        RequireRange(year, 1900, 2300, "Year");
        ApplyFields(player, staged =>
        {
            staged.Write(staged.At(player, s, C.FuturePlayingTime), [(byte)Need(s.FuturePlayingTime, "future playing time")], [(byte)value]);
            staged.Write(staged.At(player, s, C.FuturePlayingTimeYear), BitConverter.GetBytes((short)Need(s.FuturePlayingTimeYear, "future year")), BitConverter.GetBytes((short)year));
        });
    }

    public void SetHappiness(PlayerRecord player, ContractDetails s, int value)
    {
        RequireRange(value, -100, 100, "Happiness");
        WriteField(player, At(player, s, C.Happiness), [(byte)(sbyte)Need(s.Happiness, "happiness")], [(byte)(sbyte)value]);
    }

    public void SetPlayingTimeHappiness(PlayerRecord player, ContractDetails s, int value)
    {
        RequireRange(value, -100, 100, "Playing time happiness");
        WriteField(player, At(player, s, C.PlayingTimeHappiness), [(byte)(sbyte)Need(s.PlayingTimeHappiness, "playing time happiness")], [(byte)(sbyte)value]);
    }

    // Guard the stable part of the vector even when adding or removing a row changes its length.
    void ApplyTerms(PlayerRecord player, ContractDetails s, Action<ContractWriter> prepare, bool adding = false, bool removing = false)
    {
        Require(player, s);
        var (vector, begin, end, cap) = TermVector(s);
        // An append that reallocates replaces the entire header, already checked by the journal.
        if (adding && end == cap)
        {
            ApplyFields(player, prepare);
            return;
        }
        var owner = Guard(player);
        MemoryWriteBatch.RunGuarded(memory, source =>
        {
            owner(source);
            if (source.ReadUInt64(vector) != begin || source.ReadUInt64(vector + 16) != cap ||
                (!adding && !removing && source.ReadUInt64(vector + 8) != end))
                throw new StaleObjectException("Bonuses and clauses changed since they were read");
        }, staged => prepare(new ContractWriter(staged, profile, moduleBase, futureContract)));
    }

    public void SetTerm(PlayerRecord player, ContractDetails s, int index, int value, short parameter) =>
        ApplyTerms(player, s, staged => staged.SetTermCore(player, s, index, value, parameter));

    void SetTermCore(PlayerRecord player, ContractDetails s, int index, int value, short parameter)
    {
        Require(player, s);
        if (index < 0 || index >= s.Terms.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var old = s.Terms[index];
        ContractTermRules.Validate(old.Type, value, parameter);
        if (!ContractTermRules.HasValue(old.Type) && old.Value is -1 or 0)
            value = old.Value;
        var (_, begin, end, _) = TermVector(s);
        if ((end - begin) / 8 != (ulong)s.Terms.Count)
            throw new StaleObjectException("Bonuses and clauses changed since they were read");
        Write(begin + (ulong)index * 8,
            [.. BitConverter.GetBytes(old.Value), .. BitConverter.GetBytes(old.Parameter), .. BitConverter.GetBytes(old.Type)],
            [.. BitConverter.GetBytes(value), .. BitConverter.GetBytes(parameter), .. BitConverter.GetBytes(old.Type)]);
    }

    /// <summary>
    /// Appends a bonus or clause. Fills the vector in place when it has room; otherwise copies it into a
    /// buffer from <paramref name="allocate"/> (outside the game's allocator, as for transfers) with double capacity.
    /// </summary>
    public void AddTerm(PlayerRecord player, ContractDetails s, short type, int value, short parameter, Func<int, ulong>? allocate) =>
        ApplyTerms(player, s, staged => staged.AddTermCore(player, s, type, value, parameter, allocate), adding: true);

    void AddTermCore(PlayerRecord player, ContractDetails s, short type, int value, short parameter, Func<int, ulong>? allocate)
    {
        ContractTermRules.Validate(type, value, parameter);
        Require(player, s);
        var (vector, begin, end, cap) = TermVector(s);
        if (s.Terms.Count >= MaxClauses) throw new InvalidOperationException("The contract clause list is full");
        if ((end - begin) / 8 != (ulong)s.Terms.Count || !ReadTerms(s.Address).SequenceEqual(s.Terms)) throw new StaleObjectException("Bonuses and clauses changed since they were read");
        if (type is 8 or 9 && s.Terms.Any(t => t.Type is 8 or 9))
            throw new InvalidOperationException("Remove the existing sell-on clause before adding another");
        if (s.Terms.Any(t => t.Type == type && TypeIsUnique(type))) throw new InvalidOperationException($"The contract already has clause {type}");
        byte[] entry = [.. BitConverter.GetBytes(value), .. BitConverter.GetBytes(parameter), .. BitConverter.GetBytes(type)];
        var pointers = memory.Read(vector, 24);
        if (end < cap)
        {
            Write(end, memory.Read(end, 8), entry);
            Write(vector + 8, pointers[8..16], BitConverter.GetBytes(end + 8));
            return;
        }
        if (allocate is null) throw new InvalidOperationException("The clause list is full; an allocator is needed");
        int count = s.Terms.Count, capacity = Math.Max(4, count * 2);
        ulong buffer = allocate(capacity * 8);
        byte[] items = count > 0 ? [.. memory.Read(begin, count * 8), .. entry] : entry;
        Write(buffer, memory.Read(buffer, items.Length), items);
        Write(vector, pointers, [.. BitConverter.GetBytes(buffer), .. BitConverter.GetBytes(buffer + (ulong)items.Length), .. BitConverter.GetBytes(buffer + (ulong)capacity * 8)]);
    }

    /// <summary>Removes one bonus or clause: later entries move up, the end pointer moves back.</summary>
    public void RemoveTerm(PlayerRecord player, ContractDetails s, int index) =>
        ApplyTerms(player, s, staged => staged.RemoveTermCore(player, s, index), removing: true);

    void RemoveTermCore(PlayerRecord player, ContractDetails s, int index)
    {
        Require(player, s);
        if (index < 0 || index >= s.Terms.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var (vector, begin, end, _) = TermVector(s);
        if ((end - begin) / 8 != (ulong)s.Terms.Count) throw new StaleObjectException("Bonuses and clauses changed since they were read");
        var all = memory.Read(begin, (int)(end - begin));
        var expected = s.Terms.SelectMany(t => (byte[])[.. BitConverter.GetBytes(t.Value), .. BitConverter.GetBytes(t.Parameter), .. BitConverter.GetBytes(t.Type)]).ToArray();
        if (!all.AsSpan().SequenceEqual(expected)) throw new StaleObjectException("Bonuses and clauses changed since they were read");
        if (index < s.Terms.Count - 1)
            Write(begin + (ulong)index * 8, all[(index * 8)..], all[((index + 1) * 8)..]);
        Write(vector + 8, BitConverter.GetBytes(end), BitConverter.GetBytes(end - 8));
    }

    /// <summary>Clause types that can only appear once in a contract (the game keys option clauses by type).</summary>
    static bool TypeIsUnique(short type) => type is not 13;

    (ulong vector, ulong begin, ulong end, ulong cap) TermVector(ContractDetails s)
    {
        ulong vector = s.Address + (ulong)(C.Clauses ?? throw new InvalidOperationException("Profile has no clause offset"));
        var p = memory.Read(vector, 24);
        ulong begin = BitConverter.ToUInt64(p), end = BitConverter.ToUInt64(p, 8), cap = BitConverter.ToUInt64(p, 16);
        if ((begin == 0 && cap != 0) || end < begin || cap < end || (end - begin) % 8 != 0 ||
            (cap - begin) % 8 != 0 || (end - begin) / 8 > MaxClauses)
            throw new StaleObjectException("Invalid contract clause list");
        return (vector, begin, end, cap);
    }

    ulong At(PlayerRecord player, ContractDetails s, int? offset)
    {
        Require(player, s);
        return s.Address + (ulong)(offset ?? throw new InvalidOperationException("Profile has no offset for this contract field"));
    }

    static T Need<T>(T? value, string field) where T : struct =>
        value ?? throw new InvalidOperationException($"Profile has no offset for {field}");

    void Require(PlayerRecord player, ContractDetails s)
    {
        if (Require(player).Address != s.Address) throw new StaleObjectException("The player's contract changed since it was read");
    }

    ulong PlayerFieldAddress(PlayerRecord player, int offset) =>
        checked(player.Address + (ulong)profile.PlayerOffset(player.VtableRva, offset));

    ContractInfo Require(PlayerRecord player)
    {
        if (profile.Fields.Id is { } idOffset && player.Id is > 0 &&
            (memory.ReadUInt64(player.Address) != moduleBase + player.VtableRva ||
             !profile.PlayerVtableRvas.Contains(player.VtableRva) ||
             BitConverter.ToInt32(memory.Read(PlayerFieldAddress(player, idOffset), 4)) != player.Id))
            throw new StaleObjectException("Player identity changed since it was read");
        if (futureContract != 0)
        {
            if (memory.ReadUInt64(futureContract) != moduleBase + C.ContractVtableRva)
                throw new StaleObjectException($"0x{futureContract:X} is no longer a contract object");
            if (!new FutureTransferReader(memory, profile, moduleBase).OfferContracts(player).Values.Any(c => c.Address == futureContract))
                throw new StaleObjectException("The future contract is no longer offered to the player");
            return new ContractInfo(futureContract, BitConverter.ToInt32(memory.Read(futureContract + (ulong)C.Wage, 4)), null, null, player.Club);
        }
        var contract = player.Contract ?? throw new StaleObjectException($"0x{player.Address:X} has no contract");
        if (memory.ReadUInt64(PlayerFieldAddress(player, C.PlayerContract)) != contract.Address)
            throw new StaleObjectException("The player's contract changed since it was read");
        if (memory.ReadUInt64(contract.Address) != moduleBase + C.ContractVtableRva)
            throw new StaleObjectException($"0x{contract.Address:X} is no longer a contract object");
        return contract;
    }

    /// <summary>1 January 1900 is how FM stores "no date".</summary>
    static DateOnly? ToDate(int day, short year)
    {
        if (year <= 1900 || year > 2300 || day < 1 || day > 366) return null;
        var d = new DateOnly(year, 1, 1).AddDays(day - 1);
        return d.Year == year ? d : null;
    }


    static void RequireRange(int value, int min, int max, string field)
    {
        if (value < min || value > max) throw new ArgumentOutOfRangeException(field, value, $"{field} must be {min}-{max}");
    }

    void WriteField(PlayerRecord player, ulong address, byte[] expected, byte[] value,
        [System.Runtime.CompilerServices.CallerMemberName] string? who = null)
    {
        using var label = History.ChangeContext.DescribeMember(who);
        ApplyFields(player, staged => staged.Write(address, expected, value, who));
    }

    void Write(ulong address, byte[] expected, byte[] value, [System.Runtime.CompilerServices.CallerMemberName] string? who = null)
    {
        using var _ = Fm27Editor.Core.History.ChangeContext.DescribeMember(who);
        if (!memory.Read(address, expected.Length).AsSpan().SequenceEqual(expected))
            throw new StaleObjectException($"Value at 0x{address:X} changed since it was read");
        if (!memory.TryWrite(address, value))
            throw new MemoryAccessException($"Write at 0x{address:X} failed");
        if (!memory.Read(address, value.Length).AsSpan().SequenceEqual(value))
            throw new MemoryAccessException($"Write at 0x{address:X} did not stick");
    }
}
