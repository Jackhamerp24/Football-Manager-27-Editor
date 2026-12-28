using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Transfer;

namespace Fm27Editor.Core.Tests;

public sealed class LoanedTransferTests
{
    const ulong Module = 0x7FF000000000, Player = 0x10000000, Contract = 0x20000000,
        Holder = 0x21000000, Loan = 0x22000000, ParentClub = 0x30000000, BorrowClub = 0x31000000,
        BuyerClub = 0x32000000, ParentTeam = 0x40000000, BorrowTeam = 0x41000000, BuyerTeam = 0x42000000,
        ParentSquad = 0x50000000, BorrowSquad = 0x51000000, BuyerSquad = 0x52000000,
        ParentFinance = 0x60000000, BuyerFinance = 0x61000000, BorrowFinance = 0x62000000, Other = 0x70000000, Root = 0x72000000;

    // Steam IGE capture of Mark Shelton's actual loan contract before the transfer, 14/11/2026.
    const string SheltonLoan = "F8DC98F0FA7F0000C84B1E5EEF01000020C28854EF01000020C28854EF010000CA080000000001000000000000000000000000000000000000000000FFFFFFFFFFFFFFFFC21AEA079700EB07C21AEA0701006C070300030000000A3DF61D0000040000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFFFF0000008C0C0000000000008C0C00000000000006010000200000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFFAE080000AE080000CA0800000000000000000000FFFFFFFF000420000004000001006C0701006C07A4031DFE00070E0EFFFF0000";

    // Steam IGE capture of Coulibaly's loan immediately before a future transfer, 15/11/2026.
    const string CoulibalyLoan = "F8DC98F0FA7F0000A8BE265EEF010000C88A8854EF010000C88A8854EF0100003B170000000001000000000000000000000000000000000000000000FFFFFFFFFFFFFFFFC21AEA07B500EB07C21AEA0701006C07030003000000145C141C0000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFFFF0000008C0C0000000000008C0C00000000000002000000200000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF00000000FFFFFFFF3B170000A8050000FFFFFFFFFFFFFFFF000000000010000001006C0701006C0722041CFE00100110FFFF0000";

    sealed class World
    {
        public readonly FakeMemory Memory = new();
        public readonly OffsetProfile Profile;
        public readonly PlayerRecord Record;
        public readonly ClubEntry Parent, Buyer;
        public readonly TransferService Service;

        ulong nextAllocation = 0x80000000;
        public World(string profileFile, string loanSnapshot = SheltonLoan)
        {
            Profile = OffsetProfile.LoadFile(Path.Combine(AppContext.BaseDirectory, "offsets", profileFile));
            var player = Memory.Map(Player, 0x700);
            Put(player, 0, Module + Profile.PlayerVtableRvas[0]);
            BitConverter.GetBytes(215501).CopyTo(player, Profile.Fields.Id!.Value);
            Put(player, Profile.Team!.PlayerTeam, BorrowTeam); Put(player, Profile.Team.PlayerTeam + 8, BorrowTeam);
            Put(player, Profile.Contract!.PlayerContract, Contract); Put(player, Profile.FutureTransfers!.CurrentLoanHolder!.Value, Holder);
            var contract = Memory.Map(Contract, 0x100);
            Put(contract, 0, Module + Profile.Contract!.ContractVtableRva);
            Put(contract, 8, Player + (ulong)Profile.Relations!.PlayerPerson); Put(contract, 0x10, ParentTeam); Put(contract, 0x18, ParentTeam);
            BitConverter.GetBytes(3000).CopyTo(contract, 0x20);
            Put(Memory.Map(Holder, 0x20), 0, Loan);
            var loan = Memory.Map(Loan, 0x100);
            Convert.FromHexString(loanSnapshot).CopyTo(loan, 0);
            Put(loan, 0, Module + Profile.FutureTransfers!.LoanContractVtable);
            Put(loan, 8, Player + (ulong)Profile.Relations!.PlayerPerson); Put(loan, 0x10, BorrowTeam); Put(loan, 0x18, BorrowTeam);
            MakeClub(ParentClub, ParentFinance); MakeClub(BuyerClub, BuyerFinance); MakeClub(BorrowClub, BorrowFinance);
            MakeTeam(ParentTeam, ParentClub, ParentSquad, [Player, Other]);
            MakeTeam(BorrowTeam, BorrowClub, BorrowSquad, [Other, Player, Other + 8]);
            MakeTeam(BuyerTeam, BuyerClub, BuyerSquad, [Other + 16]);
            var parentTeam = new TeamEntry(ParentTeam, ParentClub, ParentSquad, 2, 4, true);
            var buyerTeam = new TeamEntry(BuyerTeam, BuyerClub, BuyerSquad, 1, 4, true);
            Parent = new(ParentClub, 1, "Parent", null, ParentFinance, [parentTeam]);
            Buyer = new(BuyerClub, 2, "Buyer", null, BuyerFinance, [buyerTeam]);
            Put(Memory.Map(Module + Profile.Proposals!.ListRootRva, 8), 0, Root);
            Memory.Map(Root, 0x800);
            Record = new PlayerRecord { Address = LoanedTransferTests.Player, VtableRva = Profile.PlayerVtableRvas[0],
                Id = 215501, CurrentAbility = 1, PotentialAbility = 1, HomeReputation = 1, CurrentReputation = 1,
                WorldReputation = 1, Height = 180, RawAttributes = [], AttributeScale = 5, Positions = [], Personality = [],
                Contract = new ContractInfo(Contract, 3000, null, null, null) };
            Service = new(Memory, Profile, Module);
        }

        static void Put(byte[] bytes, int offset, ulong value) => BitConverter.GetBytes(value).CopyTo(bytes, offset);
        void MakeClub(ulong address, ulong finance)
        {
            var club = Memory.Map(address, 0x300);
            Put(club, 0, Module + Profile.Club!.ClubVtableRva); Put(club, 0x150, finance);
            if (finance == 0) return;
            var data = Memory.Map(finance, 0x900);
            Put(data, 0, Module + Profile.Club.Finance!.VtableRva!.Value);
            BitConverter.GetBytes(100000000).CopyTo(data, 0xC);
            BitConverter.GetBytes(20000000).CopyTo(data, 0x7C4);
            BitConverter.GetBytes(1000000).CopyTo(data, 0x810);
        }
        void MakeTeam(ulong address, ulong club, ulong squad, ulong[] members)
        {
            var team = Memory.Map(address, 0x100);
            Put(team, 0, Module + Profile.Team!.VtableRva); Put(team, 0x30, club);
            Put(team, 0x38, squad); Put(team, 0x40, squad + (ulong)members.Length * 8); Put(team, 0x48, squad + 32);
            var data = Memory.Map(squad, 32);
            for (int i = 0; i < members.Length; i++) Put(data, i * 8, members[i]);
        }
        public ulong Q(ulong address) => Memory.ReadUInt64(address);
        public void PlayForBorrowerReserves(bool duplicate)
        {
            const ulong list = 0x74000000;
            var teams = Memory.Map(list, 16);
            Put(teams, 0, BorrowTeam);
            Put(teams, 8, ReserveTeam);
            Assert.True(Memory.TryWrite(BorrowClub + 0x18,
                [.. BitConverter.GetBytes(list), .. BitConverter.GetBytes(list + 16), .. BitConverter.GetBytes(list + 16)]));
            if (!duplicate) Assert.True(Memory.TryWrite(BorrowSquad + 8, BitConverter.GetBytes(Other + 32)));
            Assert.True(Memory.TryWrite(Player + (ulong)Profile.Team!.PlayerTeam, BitConverter.GetBytes(ReserveTeam)));
            MakeTeam(ReserveTeam, BorrowClub, ReserveSquad, [Player, Other]);
        }
        public void MoveParentEntryToReserves()
        {
            Assert.True(Memory.TryWrite(ParentSquad, BitConverter.GetBytes(Other + 32)));
            const ulong list = 0x73000000;
            var teams = Memory.Map(list, 16);
            Put(teams, 0, ParentTeam);
            Put(teams, 8, ReserveTeam);
            Assert.True(Memory.TryWrite(ParentClub + 0x18,
                [.. BitConverter.GetBytes(list), .. BitConverter.GetBytes(list + 16), .. BitConverter.GetBytes(list + 16)]));
            MakeTeam(ReserveTeam, ParentClub, ReserveSquad, [Player, Other]);
        }
        public TransferPlan ReserveContractPurchase()
        {
            var borrower = new ClubEntry(BorrowClub, 3, "Borrower", null, BorrowFinance,
                [new TeamEntry(BorrowTeam, BorrowClub, BorrowSquad, 3, 4, true)]);
            var seller = Parent with { Teams = [.. Parent.Teams, new TeamEntry(ReserveTeam, ParentClub, ReserveSquad, 2, 4, false)] };
            return Service.Plan(Record, [seller, borrower], borrower, 0);
        }
        public TransferPlan Purchase()
        {
            var borrower = new ClubEntry(BorrowClub, 3, "Borrower", null, BorrowFinance,
                [new TeamEntry(BorrowTeam, BorrowClub, BorrowSquad, 3, 4, true)]);
            return Service.Plan(Record, [Parent, borrower], borrower, 0);
        }
        public TransferPlan Plan() => Service.Plan(Record, [Parent, Buyer], Buyer, 51284922);
        public ulong Allocate(int length) { ulong address = nextAllocation; nextAllocation += 0x1000; Memory.Map(address, length); return address; }
    }

    [Theory]
    [InlineData("27.0.1+2503222-steam.json")]
    [InlineData("27.0.1+2494687-gamepass.json")]
    public void Moving_a_loan_without_purchase_clauses_removes_both_old_squad_entries(string profile)
    {
        var w = new World(profile);
        var plan = w.Plan();
        w.Service.Apply(plan);
        // IGE's Shelton move removed him from both old squads, appended him to the destination and cleared the holder.
        Assert.Equal(ParentSquad + 8, w.Q(ParentTeam + 0x40)); Assert.Equal(Other, w.Q(ParentSquad));
        Assert.Equal(BorrowSquad + 16, w.Q(BorrowTeam + 0x40)); Assert.Equal(Other + 8, w.Q(BorrowSquad + 8));
        Assert.Equal(BuyerSquad + 16, w.Q(BuyerTeam + 0x40)); Assert.Equal(Player, w.Q(BuyerSquad + 8));
        Assert.Equal(0UL, w.Q(Player + 0x338)); Assert.Equal(BuyerTeam, w.Q(Player + 0x130));
        Assert.Equal(BorrowTeam, w.Q(Player + 0x138)); Assert.Equal(BuyerTeam, w.Q(Contract + 0x10));
    }

    [Fact]
    public void Changed_loan_terms_refuse_the_entire_move_before_any_write()
    {
        var w = new World("27.0.1+2494687-gamepass.json");
        var plan = w.Plan();
        Assert.True(w.Memory.TryWrite(Loan + 0xCC, BitConverter.GetBytes(1234)));
        int writes = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => w.Service.Apply(plan));
        Assert.Equal(writes, w.Memory.Writes); Assert.Equal(Holder, w.Q(Player + 0x338));
        Assert.Equal(ParentTeam, w.Q(Contract + 0x10));
    }

    [Fact]
    public void Changed_parent_squad_refuses_the_entire_move_before_any_write()
    {
        var w = new World("27.0.1+2503222-steam.json");
        var plan = w.Plan();
        Assert.True(w.Memory.TryWrite(ParentSquad + 8, BitConverter.GetBytes(Other + 40)));
        int writes = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => w.Service.Apply(plan));
        Assert.Equal(writes, w.Memory.Writes); Assert.Equal(Holder, w.Q(Player + 0x338));
        Assert.Equal(ParentTeam, w.Q(Contract + 0x10));
    }

    const ulong ReserveTeam = 0x43000000, ReserveSquad = 0x53000000;

    [Theory]
    [InlineData("27.2.1+2536568-steam.json")]
    [InlineData("27.2.1+2536568-gamepass.json")]
    public void Reserve_player_with_parent_contract_moves_only_while_both_teams_belong_to_seller(string file)
    {
        var w = new World(file);
        w.MoveParentEntryToReserves();
        void Put(ulong at, ulong value) => Assert.True(w.Memory.TryWrite(at, BitConverter.GetBytes(value)));
        Put(BorrowSquad + 8, Other + 32);
        Put(Player + (ulong)w.Profile.FutureTransfers!.CurrentLoanHolder!.Value, 0);
        Put(Player + (ulong)w.Profile.Team!.PlayerTeam, ReserveTeam);
        Put(Contract + 0x18, ReserveTeam);
        var plan = w.Plan();
        Put(ReserveTeam + 0x30, BorrowClub);
        int before = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => w.Service.Apply(plan));
        Assert.Equal(before, w.Memory.Writes);
        Put(ReserveTeam + 0x30, ParentClub);
        w.Service.Apply(plan);
        Assert.Equal(Other, w.Q(ReserveSquad));
        Assert.Equal(Player, w.Q(BuyerSquad + 8));
        Assert.Equal(BuyerTeam, w.Q(Contract + 0x10));
        Assert.Equal(BuyerTeam, w.Q(Contract + 0x18));
    }

    [Theory]
    [InlineData("27.2.1+2536568-gamepass.json")]
    [InlineData("27.2.1+2536568-steam.json")]
    [InlineData("27.2.1+2536568-mac.json")]
    [InlineData("27.2.1+2536568-touch-mac.json")]
    public void Borrower_reserves_require_unique_membership(string profile)
    {
        var w = new World(profile);
        w.PlayForBorrowerReserves(false);
        w.Service.Apply(w.Plan());
        Assert.Equal(ReserveSquad + 8, w.Q(ReserveTeam + 0x40));
        Assert.Equal(Other, w.Q(ReserveSquad));
        Assert.Equal(BorrowSquad + 24, w.Q(BorrowTeam + 0x40));
        Assert.Equal(BuyerTeam, w.Q(Player + (ulong)w.Profile.Team!.PlayerTeam));
        var ambiguous = new World(profile);
        ambiguous.PlayForBorrowerReserves(true);
        Assert.Throws<StaleObjectException>(() => ambiguous.Plan());
    }

    [Fact]
    public void Empty_parent_senior_squad_does_not_hide_reserve_entry()
    {
        var w = new World("27.2.1+2536568-steam.json");
        w.MoveParentEntryToReserves();
        Assert.True(w.Memory.TryWrite(ParentTeam + 0x38, new byte[24]));
        w.Service.Apply(w.Plan());
        Assert.Equal(ReserveSquad + 8, w.Q(ReserveTeam + 0x40));
    }

    [Theory]
    [InlineData("27.2.1+2536568-gamepass.json")]
    [InlineData("27.2.1+2536568-steam.json")]
    [InlineData("27.2.1+2536568-mac.json")]
    [InlineData("27.2.1+2536568-touch-mac.json")]
    public void Immediate_transfer_removes_the_verified_reserve_entry_only(string profile)
    {
        var w = new World(profile);
        w.MoveParentEntryToReserves();
        var plan = w.Plan();
        w.Service.Apply(plan);
        Assert.Equal(ParentSquad + 16, w.Q(ParentTeam + 0x40));
        Assert.Equal(ReserveSquad + 8, w.Q(ReserveTeam + 0x40));
        Assert.Equal(Other, w.Q(ReserveSquad));
        Assert.Equal(BorrowSquad + 16, w.Q(BorrowTeam + 0x40));
        Assert.Equal(BuyerTeam, w.Q(Contract + 0x10));
    }

    [Fact]
    public void Reserve_reassignment_before_apply_rejects_the_entire_transfer()
    {
        var w = new World("27.2.1+2536568-gamepass.json");
        w.MoveParentEntryToReserves();
        var plan = w.Plan();
        Assert.True(w.Memory.TryWrite(ReserveTeam + 0x30, BitConverter.GetBytes(BuyerClub)));
        int writes = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => w.Service.Apply(plan));
        Assert.Equal(writes, w.Memory.Writes);
    }

    [Fact]
    public void Loan_absent_from_parent_squad_is_refused_without_writing()
    {
        var w = new World("27.0.1+2503222-steam.json");
        Assert.True(w.Memory.TryWrite(ParentSquad, BitConverter.GetBytes(Other + 32)));
        int writes = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => w.Plan());
        Assert.Equal(writes, w.Memory.Writes);
    }

    [Fact]
    public void Changed_destination_squad_refuses_the_entire_move_before_any_write()
    {
        var w = new World("27.0.1+2494687-gamepass.json");
        var plan = w.Plan();
        Assert.True(w.Memory.TryWrite(BuyerSquad, BitConverter.GetBytes(Other + 48)));
        int writes = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => w.Service.Apply(plan));
        Assert.Equal(writes, w.Memory.Writes); Assert.Equal(Holder, w.Q(Player + 0x338));
        Assert.Equal(ParentTeam, w.Q(Contract + 0x10));
    }

    [Theory]
    [InlineData("27.0.1+2503222-steam.json", -1)]
    [InlineData("27.0.1+2503222-steam.json", 22)]
    [InlineData("27.0.1+2494687-gamepass.json", -1)]
    [InlineData("27.0.1+2494687-gamepass.json", 22)]
    public void Immediate_move_with_unconfirmed_purchase_does_not_charge_borrowing_club(string profile, int marker)
    {
        var w = new World(profile);
        Assert.True(w.Memory.TryWrite(Loan + 0xC0, BitConverter.GetBytes(23623378)));
        Assert.True(w.Memory.TryWrite(Loan + 0xC4, BitConverter.GetBytes(marker)));
        byte[] borrowerBefore = w.Memory.Read(BorrowFinance, 0x900);
        var plan = w.Plan();
        w.Service.Apply(plan);
        Assert.Equal(borrowerBefore, w.Memory.Read(BorrowFinance, 0x900));
        Assert.Equal(48715078, BitConverter.ToInt32(w.Memory.Read(BuyerFinance + 0xC, 4)));
        Assert.Equal(151284922, BitConverter.ToInt32(w.Memory.Read(ParentFinance + 0xC, 4)));
        Assert.Equal(0UL, w.Q(Player + 0x338));
        Assert.Equal(BuyerTeam, w.Q(Player + 0x130));
        Assert.Equal(ParentSquad + 8, w.Q(ParentTeam + 0x40));
        Assert.Equal(BorrowSquad + 16, w.Q(BorrowTeam + 0x40));
        Assert.Equal(BuyerSquad + 16, w.Q(BuyerTeam + 0x40));
    }

    [Fact]
    public void Unreadable_loan_terms_are_refused_without_writing()
    {
        var w = new World("27.0.1+2494687-gamepass.json");
        Assert.True(w.Memory.TryWrite(Loan + 0x68, BitConverter.GetBytes(0x12340000UL)));
        int writes = w.Memory.Writes;
        Assert.Throws<InvalidOperationException>(() => w.Plan());
        Assert.Equal(writes, w.Memory.Writes);
    }

    [Theory]
    [InlineData("27.0.1+2503222-steam.json")]
    [InlineData("27.0.1+2494687-gamepass.json")]
    public void Future_transfer_recalls_verified_loan_and_creates_the_dated_offer(string profile)
    {
        var w = new World(profile, CoulibalyLoan);
        var creator = new FutureTransferCreator(w.Memory, w.Profile, Module);
        var plan = creator.Prepare(w.Record, BuyerTeam, 128061376, new(2026, 12, 15), new(2026, 12, 17));
        int writes = w.Memory.Writes;
        Assert.Equal(Holder, w.Q(Player + 0x338));
        int id = creator.Apply(plan, w.Allocate);

        // IGE's Coulibaly transfer recalled him immediately, left him in the parent squad and made a dated offer.
        Assert.True(w.Memory.Writes > writes);
        Assert.Equal(0UL, w.Q(Player + 0x338)); Assert.Equal(ParentTeam, w.Q(Player + 0x130));
        Assert.Equal(BorrowTeam, w.Q(Player + 0x138)); Assert.Equal(Contract, w.Q(Player + 0x330));
        Assert.Equal(ParentSquad + 16, w.Q(ParentTeam + 0x40));
        Assert.Equal(BorrowSquad + 16, w.Q(BorrowTeam + 0x40));
        Assert.Equal(Other + 8, w.Q(BorrowSquad + 8));
        var proposals = new TransferProposalReader(w.Memory, w.Profile, Module).Read(w.Record);
        var future = Assert.Single(new FutureTransferReader(w.Memory, w.Profile, Module).Read(w.Record, proposals));
        Assert.Equal(id, future.Offer.Id); Assert.Equal(128061376, future.Offer.Value);
        Assert.Equal(19, future.Offer.Status); Assert.Equal(new DateOnly(2026, 12, 17), future.Date);
    }

    [Fact]
    public void Future_transfer_rechecks_the_loan_before_writing_anything()
    {
        var w = new World("27.0.1+2503222-steam.json", CoulibalyLoan);
        var creator = new FutureTransferCreator(w.Memory, w.Profile, Module);
        var plan = creator.Prepare(w.Record, BuyerTeam, 128061376, new(2026, 12, 15), new(2026, 12, 17));
        Assert.True(w.Memory.TryWrite(Loan + 0xCC, BitConverter.GetBytes(1234)));
        int writes = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => creator.Apply(plan, w.Allocate));
        Assert.Equal(writes, w.Memory.Writes); Assert.Equal(Holder, w.Q(Player + 0x338));
        Assert.Equal(BorrowTeam, w.Q(Player + 0x130));
    }

    [Fact]
    public void Failed_future_offer_rolls_back_the_loan_recall()
    {
        var w = new World("27.0.1+2494687-gamepass.json", CoulibalyLoan);
        var memory = new FailOnceAt(w.Memory, Root + 0x7D4);
        var creator = new FutureTransferCreator(memory, w.Profile, Module);
        var plan = creator.Prepare(w.Record, BuyerTeam, 128061376, new(2026, 12, 15), new(2026, 12, 17));
        Assert.Throws<MemoryAccessException>(() => creator.Apply(plan, w.Allocate));
        Assert.Equal(Holder, w.Q(Player + 0x338)); Assert.Equal(BorrowTeam, w.Q(Player + 0x130));
        Assert.Equal(BorrowSquad + 24, w.Q(BorrowTeam + 0x40)); Assert.Equal(Player, w.Q(BorrowSquad + 8));
        Assert.Equal(0UL, w.Q(Player + 0x320)); Assert.Equal(0UL, w.Q(Root + 8));
    }

    [Theory]
    [InlineData("27.0.1+2503222-steam.json", -1)]
    [InlineData("27.0.1+2503222-steam.json", 22)]
    [InlineData("27.0.1+2494687-gamepass.json", -1)]
    [InlineData("27.0.1+2494687-gamepass.json", 22)]
    public void Future_move_with_unconfirmed_purchase_does_not_charge_borrowing_club(string profile, int marker)
    {
        var w = new World(profile, CoulibalyLoan);
        Assert.True(w.Memory.TryWrite(Loan + 0xC0, BitConverter.GetBytes(23623378)));
        Assert.True(w.Memory.TryWrite(Loan + 0xC4, BitConverter.GetBytes(marker)));
        byte[] borrowerBefore = w.Memory.Read(BorrowFinance, 0x900);
        var creator = new FutureTransferCreator(w.Memory, w.Profile, Module);
        var plan = creator.Prepare(w.Record, BuyerTeam, 128061376, new(2026, 12, 15), new(2026, 12, 17));
        creator.Apply(plan, w.Allocate);
        Assert.Equal(borrowerBefore, w.Memory.Read(BorrowFinance, 0x900));
        Assert.Equal(0UL, w.Q(Player + 0x338));
        Assert.Equal(ParentTeam, w.Q(Player + 0x130));
        var offers = new TransferProposalReader(w.Memory, w.Profile, Module).Read(w.Record);
        var future = Assert.Single(new FutureTransferReader(w.Memory, w.Profile, Module).Read(w.Record, offers));
        Assert.Equal(128061376, future.Offer.Value);
        Assert.Equal(new DateOnly(2026, 12, 17), future.Date);
    }

    [Fact]
    public void Future_purchase_by_the_borrower_recalls_immediately_like_IGE()
    {
        var w = new World("27.0.1+2503222-steam.json", CoulibalyLoan);
        int writes = w.Memory.Writes;
        var creator = new FutureTransferCreator(w.Memory, w.Profile, Module);
        var plan = creator.Prepare(w.Record, BorrowTeam, 1000000, new(2026, 12, 15), new(2027, 1, 1));
        Assert.Equal(writes, w.Memory.Writes);
        creator.Apply(plan, w.Allocate);
        Assert.Equal(ParentTeam, w.Q(Player + 0x130));
        Assert.Equal(0UL, w.Q(Player + 0x338));
        Assert.Equal(BorrowSquad + 16, w.Q(BorrowTeam + 0x40));
        var proposals = new TransferProposalReader(w.Memory, w.Profile, Module).Read(w.Record);
        var future = Assert.Single(new FutureTransferReader(w.Memory, w.Profile, Module).Read(w.Record, proposals));
        Assert.Equal(new DateOnly(2027, 1, 1), future.Date);
        Assert.Equal(1000000, future.Offer.Value);
    }

    [Theory]
    [InlineData("27.2.1+2536568-steam.json")]
    [InlineData("27.2.1+2536568-gamepass.json")]
    public void Purchase_keeps_the_same_borrower_slot_and_moves_payroll_once(string profile)
    {
        var w = new World(profile);
        var squad = w.Memory.Read(BorrowSquad, 32);
        var plan = w.Purchase();
        Assert.False(plan.NeedsAllocation);
        Assert.Equal(3, plan.DestinationCountAfter);
        w.Service.Apply(plan);
        Assert.Equal(squad, w.Memory.Read(BorrowSquad, 32));
        Assert.Equal(BorrowSquad + 24, w.Q(BorrowTeam + 0x40));
        Assert.Equal(ParentSquad + 8, w.Q(ParentTeam + 0x40));
        Assert.Equal(Other, w.Q(ParentSquad));
        Assert.Equal(0UL, w.Q(Player + 0x338));
        Assert.Equal(BorrowTeam, w.Q(Player + 0x130));
        Assert.Equal(BorrowTeam, w.Q(Contract + 0x10));
        Assert.Equal(BorrowTeam, w.Q(Contract + 0x18));
        Assert.Equal(1003000, BitConverter.ToInt32(w.Memory.Read(BorrowFinance + 0x810, 4)));
        Assert.Equal(997000, BitConverter.ToInt32(w.Memory.Read(ParentFinance + 0x810, 4)));
    }

    [Fact]
    public void Future_purchase_returns_to_the_existing_parent_reserve_slot()
    {
        var w = new World("27.2.1+2536568-gamepass.json");
        w.MoveParentEntryToReserves();
        var creator = new FutureTransferCreator(w.Memory, w.Profile, Module);
        var plan = creator.Prepare(w.Record, BorrowTeam, 1000000, new(2026, 12, 15), new(2027, 1, 1));
        Assert.True(plan.EndsLoanNow);
        Assert.Equal(ParentTeam, plan.Seller);
        var reserve = w.Memory.Read(ReserveSquad, 16);
        creator.Apply(plan, w.Allocate);
        Assert.Equal(ReserveTeam, w.Q(Player + 0x130));
        Assert.Equal(reserve, w.Memory.Read(ReserveSquad, 16));
        Assert.Equal(ParentSquad + 16, w.Q(ParentTeam + 0x40));
        Assert.Equal(BorrowSquad + 16, w.Q(BorrowTeam + 0x40));
    }

    [Fact]
    public void Future_purchase_refuses_a_changed_parent_club_before_recall()
    {
        var w = new World("27.2.1+2536568-steam.json");
        var creator = new FutureTransferCreator(w.Memory, w.Profile, Module);
        var plan = creator.Prepare(w.Record, BorrowTeam, 0, new(2026, 12, 15), new(2027, 1, 1));
        Assert.True(w.Memory.TryWrite(ParentTeam + (ulong)w.Profile.Contract!.TeamClub, BitConverter.GetBytes(BuyerClub)));
        int writes = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => creator.Apply(plan, w.Allocate));
        Assert.Equal(writes, w.Memory.Writes);
    }

    [Fact]
    public void Parent_playing_pointer_does_not_duplicate_a_verified_borrower_slot()
    {
        var w = new World("27.2.1+2536568-steam.json");
        Assert.True(w.Memory.TryWrite(Player + 0x130, BitConverter.GetBytes(ParentTeam)));
        w.Service.Apply(w.Purchase());
        Assert.Equal(BorrowTeam, w.Q(Player + 0x130));
        Assert.Equal(BorrowSquad + 24, w.Q(BorrowTeam + 0x40));
        Assert.Equal(ParentSquad + 8, w.Q(ParentTeam + 0x40));
    }

    [Fact]
    public void Reserve_contract_with_one_senior_entry_removes_only_that_entry()
    {
        var w = new World("27.2.1+2536568-steam.json");
        w.MoveParentEntryToReserves();
        Assert.True(w.Memory.TryWrite(Contract + 0x10, BitConverter.GetBytes(ReserveTeam)));
        Assert.True(w.Memory.TryWrite(ParentSquad, BitConverter.GetBytes(Player)));
        Assert.Throws<StaleObjectException>(() => w.ReserveContractPurchase());
        Assert.True(w.Memory.TryWrite(ReserveSquad, BitConverter.GetBytes(Other + 32)));
        w.Service.Apply(w.ReserveContractPurchase());
        Assert.Equal(ParentSquad + 8, w.Q(ParentTeam + 0x40));
        Assert.Equal(ReserveSquad + 16, w.Q(ReserveTeam + 0x40));
    }

    [Fact]
    public void Loan_terms_holder_is_guarded_and_never_copied_or_rewritten()
    {
        var w = new World("27.2.1+2536568-steam.json");
        const ulong terms = 0x71001000, list = 0x71002000;
        var header = w.Memory.Map(terms, 48);
        const ulong first = 0x71003000;
        w.Memory.Map(first, 12);
        BitConverter.GetBytes(first).CopyTo(header, 0);
        BitConverter.GetBytes(first + 12).CopyTo(header, 8);
        BitConverter.GetBytes(first + 12).CopyTo(header, 16);
        BitConverter.GetBytes(list).CopyTo(header, 24);
        BitConverter.GetBytes(list + 8).CopyTo(header, 32);
        BitConverter.GetBytes(list + 8).CopyTo(header, 40);
        w.Memory.Map(list, 8);
        Assert.True(w.Memory.TryWrite(Loan + 0x68, BitConverter.GetBytes(terms)));
        var plan = w.Purchase();
        Assert.True(w.Memory.TryWrite(list, BitConverter.GetBytes(Other)));
        int writes = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => w.Service.Apply(plan));
        Assert.Equal(writes, w.Memory.Writes);
        w.Service.Apply(w.Purchase());
        Assert.Equal(terms, w.Q(Loan + 0x68));
        Assert.Equal(Other, w.Q(list));
    }

    [Theory]
    [InlineData(25, -1)]
    [InlineData(100, -1)]
    [InlineData(254, 3000000)]
    [InlineData(255, -1)]
    public void Future_purchase_with_terms_rechecks_price_before_recall(int trigger, int buyback)
    {
        var w = new World("27.2.1+2536568-steam.json");
        Assert.True(w.Memory.TryWrite(Loan + 0xC0, BitConverter.GetBytes(18000000)));
        Assert.True(w.Memory.TryWrite(Loan + 0xC8, BitConverter.GetBytes(buyback)));
        Assert.True(w.Memory.TryWrite(Loan + 0xF7, [(byte)trigger]));
        var creator = new FutureTransferCreator(w.Memory, w.Profile, Module);
        var plan = creator.Prepare(w.Record, BorrowTeam, 0, new(2026, 12, 15), new(2027, 1, 1));
        Assert.True(w.Memory.TryWrite(Loan + 0xC0, BitConverter.GetBytes(100)));
        int writes = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => creator.Apply(plan, w.Allocate));
        Assert.Equal(writes, w.Memory.Writes);
        Assert.Equal(Holder, w.Q(Player + 0x338));
    }

    [Fact]
    public void Loan_purchase_ends_the_old_terms_without_exercising_them()
    {
        var w = new World("27.2.1+2536568-steam.json");
        Assert.True(w.Memory.TryWrite(Loan + 0xC0, BitConverter.GetBytes(-1)));
        Assert.True(w.Memory.TryWrite(Loan + 0xF7, [255]));
        Assert.Equal(3, w.Purchase().DestinationCountAfter);
        Assert.True(w.Memory.TryWrite(Loan + 0xC0, BitConverter.GetBytes(20000000)));
        Assert.Equal(3, w.Purchase().DestinationCountAfter);
        Assert.True(w.Memory.TryWrite(Loan + 0xF7, [17]));
        Assert.Equal(3, w.Purchase().DestinationCountAfter);
        Assert.True(w.Memory.TryWrite(Loan + 0xF7, [179]));
        Assert.Throws<InvalidOperationException>(() => w.Purchase());
    }

    [Theory]
    [InlineData("27.2.1+2536568-steam.json")]
    [InlineData("27.2.1+2536568-gamepass.json")]
    public void Borrower_buying_a_reserve_promotes_once_and_rejects_duplicates(string profile)
    {
        var w = new World(profile);
        w.PlayForBorrowerReserves(false);
        var plan = w.Purchase();
        Assert.Equal(4, plan.DestinationCountAfter);
        w.Service.Apply(plan);
        Assert.Equal(ReserveSquad + 8, w.Q(ReserveTeam + 0x40));
        Assert.Equal(Other, w.Q(ReserveSquad));
        Assert.Equal(BorrowSquad + 32, w.Q(BorrowTeam + 0x40));
        Assert.Equal(Player, w.Q(BorrowSquad + 24));
        Assert.Equal(BorrowTeam, w.Q(Player + 0x130));
        Assert.Equal(ParentSquad + 8, w.Q(ParentTeam + 0x40));
        var duplicate = new World(profile);
        duplicate.PlayForBorrowerReserves(true);
        int before = duplicate.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => duplicate.Purchase());
        Assert.Equal(before, duplicate.Memory.Writes);
    }

    [Fact]
    public void Verified_parent_reserve_contract_can_be_bought_without_touching_the_senior_squad()
    {
        var w = new World("27.2.1+2536568-gamepass.json");
        w.MoveParentEntryToReserves();
        Assert.True(w.Memory.TryWrite(Contract + 0x10, BitConverter.GetBytes(ReserveTeam)));
        var senior = w.Memory.Read(ParentSquad, 32);
        var plan = w.ReserveContractPurchase();
        Assert.True(w.Memory.TryWrite(ReserveTeam + 0x30, BitConverter.GetBytes(BuyerClub)));
        int count = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => w.Service.Apply(plan));
        Assert.Equal(count, w.Memory.Writes);
        Assert.True(w.Memory.TryWrite(ReserveTeam + 0x30, BitConverter.GetBytes(ParentClub)));
        w.Service.Apply(plan);
        Assert.Equal(senior, w.Memory.Read(ParentSquad, 32));
        Assert.Equal(Other, w.Q(ReserveSquad));
        Assert.Equal(ReserveSquad + 8, w.Q(ReserveTeam + 0x40));
        Assert.Equal(BorrowTeam, w.Q(Contract + 0x10));
        Assert.Equal(BorrowTeam, w.Q(Contract + 0x18));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(8)]
    public void Separate_reserve_club_requires_a_direct_unchanged_affiliation(byte type)
    {
        var w = new World("27.2.1+2536568-steam.json");
        w.MoveParentEntryToReserves();
        const ulong affiliate = 0x76000000, links = 0x76001000, link = 0x76002000;
        void Put(ulong at, ulong value) => Assert.True(w.Memory.TryWrite(at, BitConverter.GetBytes(value)));
        void Vector(ulong at, ulong item)
        {
            Put(at,item);
            Put(at+8,item+8);
            Put(at+16,item+8);
        }
        w.Memory.Map(affiliate, 0x300);
        Put(affiliate, Module + w.Profile.Club!.ClubVtableRva);
        Vector(ParentClub + 0x18, 0x73000000);
        Vector(affiliate + 0x18, 0x73000008);
        Put(ReserveTeam + 0x30, affiliate);
        w.Memory.Map(links, 8);
        w.Memory.Map(link, 0x38);
        Vector(ParentClub + 0x118, links);
        Put(links, link);
        Put(link, ParentClub);
        Put(link + 8, affiliate);
        Assert.Throws<StaleObjectException>(() => w.Purchase());
        Assert.True(w.Memory.TryWrite(link + 0x30, [type]));
        var plan = w.Purchase();
        Put(link, BuyerClub);
        int before = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => w.Service.Apply(plan));
        Assert.Equal(before, w.Memory.Writes);
        Put(link, ParentClub);
        w.Service.Apply(plan);
        Assert.Equal(ReserveSquad + 8, w.Q(ReserveTeam + 0x40));
        Assert.Equal(Other, w.Q(ReserveSquad));
        Assert.Equal(ParentSquad + 16, w.Q(ParentTeam + 0x40));
        Assert.Equal(Player, w.Q(BorrowSquad + 8));
    }

    [Fact]
    public void Free_purchase_preserves_a_negative_budget_and_checks_the_reviewed_wage()
    {
        var w = new World("27.2.1+2536568-steam.json");
        Assert.True(w.Memory.TryWrite(BorrowFinance + 0x7C4, BitConverter.GetBytes(-25000)));
        var plan = w.Purchase();
        Assert.True(w.Memory.TryWrite(Contract + 0x20, BitConverter.GetBytes(3001)));
        int before = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => w.Service.Apply(plan));
        Assert.Equal(before, w.Memory.Writes);
        Assert.True(w.Memory.TryWrite(Contract + 0x20, BitConverter.GetBytes(3000)));
        w.Service.Apply(plan);
        Assert.Equal(-25000, BitConverter.ToInt32(w.Memory.Read(BorrowFinance + 0x7C4, 4)));
    }

    [Fact]
    public void Purchase_refuses_duplicate_or_stale_borrower_before_writing()
    {
        var w = new World("27.2.1+2536568-steam.json");
        var plan = w.Purchase();
        Assert.True(w.Memory.TryWrite(BorrowSquad, BitConverter.GetBytes(Player)));
        int writes = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => w.Service.Apply(plan));
        Assert.Throws<StaleObjectException>(() => w.Purchase());
        Assert.Equal(writes, w.Memory.Writes);
    }

    [Fact]
    public void Failed_purchase_restores_loan_membership_payroll_and_contract()
    {
        var w = new World("27.2.1+2536568-steam.json");
        var memory = new FailOnceAt(w.Memory, Contract + 0x18);
        var service = new TransferService(memory, w.Profile, Module);
        var regions = new (ulong at, int size)[] { (Player,0x700), (ParentSquad,32), (BorrowSquad,32),
            (ParentTeam,0x100), (BorrowTeam,0x100), (ParentFinance,0x900), (BorrowFinance,0x900), (Contract,0x100) };
        byte[] Snapshot() => regions.SelectMany(r => w.Memory.Read(r.at, r.size)).ToArray();
        var before = Snapshot();
        Assert.Throws<MemoryAccessException>(() => service.Apply(w.Purchase()));
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData("27.2.1+2536568-steam.json")]
    [InlineData("27.2.1+2536568-gamepass.json")]
    public void Immediate_purchase_supersedes_a_dated_move_in_one_undo_group(string profile)
    {
        var w = new World(profile, CoulibalyLoan);
        var memory = w.Memory;
        var beforeTeam = memory.Read(BorrowTeam, 0x100);
        var beforeSquad = memory.Read(BorrowSquad, 32);
        var creator = new FutureTransferCreator(memory, w.Profile, Module);
        int id = creator.Apply(creator.Prepare(w.Record, BuyerTeam, 20000000, new(2026,12,15), new(2027,1,1)), w.Allocate);
        // Recreate the concurrent live loan and scheduled transfer observed in FM.
        Assert.True(memory.TryWrite(BorrowTeam, beforeTeam));
        Assert.True(memory.TryWrite(BorrowSquad, beforeSquad));
        Assert.True(memory.TryWrite(Player + 0x338, BitConverter.GetBytes(Holder)));
        Assert.True(memory.TryWrite(Player + 0x130, BitConverter.GetBytes(BorrowTeam)));
        var plan = w.Purchase();
        Assert.Equal(id, plan.ReplacedTransfer?.Offer.Id);
        var journal = new Fm27Editor.Core.History.ChangeJournal();
        var observed = new Observed(memory, journal);
        ulong Allocate(int length)
        {
            ulong at = w.Allocate(length);
            journal.NoteAllocation(at, length);
            return at;
        }
        var reader = new FutureTransferReader(memory, w.Profile, Module);
        var offers = new TransferProposalReader(memory, w.Profile, Module);
        using (journal.Begin("Player", "Loan", "Purchase"))
            new TransferService(observed, w.Profile, Module).ApplyWithRecord(plan, new(2026,12,15), Allocate);
        Assert.Empty(reader.Read(w.Record, offers.Read(w.Record)));
        Assert.Contains(offers.Read(w.Record), x => x.Id == id && x.Status == 16);
        Assert.Contains(offers.Read(w.Record), x => x.Id != id && x.Status == 20);
        Assert.DoesNotContain(id, reader.OfferContracts(w.Record).Keys);
        Assert.Equal(0UL, w.Q(Player + 0x338));
        Assert.Empty(journal.Undo(Assert.Single(journal.Groups), memory).Errors);
        Assert.Equal(Holder, w.Q(Player + 0x338));
        Assert.Equal(ParentTeam, w.Q(Contract + 0x10));
        Assert.Equal(beforeSquad, memory.Read(BorrowSquad, 32));
        Assert.Equal(19, Assert.Single(reader.Read(w.Record, offers.Read(w.Record))).Offer.Status);
        Assert.Contains(id, reader.OfferContracts(w.Record).Keys);
    }

    sealed class FailOnceAt(FakeMemory inner, ulong address) : IProcessMemory
    {
        bool failed;
        public bool TryRead(ulong at, Span<byte> buffer) => inner.TryRead(at, buffer);
        public bool TryWrite(ulong at, ReadOnlySpan<byte> bytes)
        {
            if (!failed && at == address) { failed = true; return false; }
            return inner.TryWrite(at, bytes);
        }
    }
}
