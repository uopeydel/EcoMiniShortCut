using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace EcoMiniShortCut.Tests;

public class LogicTests
{
    [Theory]
    // ค่าจากเกมจริง 2026-10-25 (ตรงกับตำแหน่งบนจอ): แผนที่ 17x25 และ 256x256
    [InlineData(100f, 0f, 17, 25, 9, 12)]
    [InlineData(-8450f, 9750f, 256, 256, 43, 30)]
    [InlineData(1760f, 3050f, 256, 256, 145, 97)]
    [InlineData(-435f, -765f, 17, 25, 4, 20)]
    public void CellFromPositionMatchesClient(float x, float z, int w, int h, int cx, int cy) =>
        Assert.Equal((cx, cy), Cells.FromPosition(x, z, w, h));

    static byte[] WHead(string inline, int len, int cap, uint ptr = 0)
    {
        var h = new byte[24];
        Encoding.Unicode.GetBytes(inline).CopyTo(h, 0);
        if (ptr != 0) BinaryPrimitives.WriteUInt32LittleEndian(h, ptr);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(0x10), len);
        BinaryPrimitives.WriteInt32LittleEndian(h.AsSpan(0x14), cap);
        return h;
    }

    [Fact]
    public void NameIsMsvcWString()
    {
        // ในตัว (ความจุ 7): ไบต์จริงจากเกม 2026-10-26
        Assert.Equal("Seofon", GameReader.WString(WHead("Seofon", 6, 7), (_, _) => throw new InvalidOperationException()));
        // ตัวชี้ (ความจุ 15): ข้อความอยู่ที่ 0x33100940
        var text = Encoding.Unicode.GetBytes("Astralist");
        Assert.Equal("Astralist", GameReader.WString(WHead("", 9, 15, 0x33100940), (p, n) => p == 0x33100940 && n == 18 ? text : throw new InvalidOperationException()));
        // ความยาวผิด / ตัวอักษรควบคุม = ไม่ใช่ชื่อ
        Assert.Equal("", GameReader.WString(WHead("abc", 0, 7), (_, _) => []));
        Assert.Equal("", GameReader.WString(WHead("abc", 40, 47), (_, _) => []));
        Assert.Equal("", GameReader.WString(WHead("ab\u0001", 3, 7), (_, _) => []));
    }

    [Fact]
    public void SkillsOnlyLearned()
    {
        var ids = new byte[9 * 100 * 2];
        var lv = new byte[9 * 100];
        BinaryPrimitives.WriteUInt16LittleEndian(ids.AsSpan(0), 3075); lv[0] = 5;
        BinaryPrimitives.WriteUInt16LittleEndian(ids.AsSpan(2), 3054); lv[1] = 0; // ยังไม่เรียน
        BinaryPrimitives.WriteUInt16LittleEndian(ids.AsSpan((6 * 100 + 3) * 2), 3368); lv[6 * 100 + 3] = 5;
        var d = GameReader.ParseSkills(ids, lv);
        Assert.Equal(new Dictionary<int, int> { [3075] = 5, [3368] = 5 }, d);
    }

    /// <summary>effect.ssp เล็ก ๆ: record ละเลเวล</summary>
    internal static byte[] FakeSsp(params (int Id, string Name, int Level, TargetKind Kind, int Flags, bool Active)[] recs)
    {
        const int slots = 0xC000, size = 728;
        var data = new byte[slots * 4 + recs.Length * size];
        for (int i = 0; i < recs.Length; i++)
        {
            int off = slots * 4 + i * size;
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i * 4), (uint)off);
            var r = data.AsSpan(off, size);
            BinaryPrimitives.WriteUInt16LittleEndian(r, (ushort)recs[i].Id);
            Encoding.Unicode.GetBytes(recs[i].Name).CopyTo(r[4..]);
            r[SkillTable.ActiveAt] = (byte)(recs[i].Active ? 1 : 0);
            r[0x286] = (byte)recs[i].Level;
            r[0x28E] = 6;
            r[0x28F] = (byte)recs[i].Kind;
            BinaryPrimitives.WriteUInt16LittleEndian(r[0x29A..], (ushort)recs[i].Flags);
        }
        return data;
    }

    static SkillTable Table() => SkillTable.Parse(FakeSsp(
        (101, "Increase Maximum MP", 5, TargetKind.Self, 0, false),
        (3368, "Cardinal", 5, TargetKind.Self, 0x842, true),
        (3075, "Holy Weapon", 1, TargetKind.Actor, 0x62, true),
        (3075, "Holy Weapon", 5, TargetKind.Actor, 0x62, true),
        (3434, "Gospel", 5, TargetKind.Ground, 0x62, true),
        (3001, "Fire Bolt", 5, TargetKind.Actor, 0x30, true),
        (3084, "Curse", 5, TargetKind.Actor, 0x32, true),
        (3046, "Poison Swamp", 5, TargetKind.Ground, 0x32, true),
        (2142, "Poison Mist", 5, TargetKind.Self, 0x814, true)), new Dictionary<string, string> { ["Cardinal"] = "Cardinal", ["Gospel"] = "ゴスペル" });

    [Fact]
    public void BuffsAreActiveNonAttackSelfOrSupport()
    {
        var t = Table();
        Assert.False(t.Get(101)!.At(5)!.IsBuff);   // ติดตัว
        Assert.True(t.Get(3368)!.At(5)!.IsBuff);   // ใช้กับตัวเอง
        Assert.True(t.Get(3075)!.At(5)!.IsBuff);   // สกิลช่วยเลือกเป้า
        Assert.True(t.Get(3434)!.At(5)!.IsBuff);   // สกิลช่วยวางพื้น
        Assert.False(t.Get(3001)!.At(5)!.IsBuff);  // โจมตี
        Assert.Equal(2, t.Get(3075)!.Levels.Count);
        Assert.Equal(1, t.Get(3075)!.At(3)!.Level); // เลเวลที่ไม่มี record = ใกล้สุดที่ต่ำกว่า
        Assert.Equal("Cardinal", t.Get(3368)!.Display); // ชื่อเหมือนกัน = ไม่ซ้ำวงเล็บ
        Assert.Equal("Gospel (ゴスペル)", t.Get(3434)!.Display);
    }

    static GameState State(bool busy = false, params Unit[] units) => new()
    {
        ProcessId = 1, Name = "Carldy", OwnId = 119, Map = 20104000, CellX = 10, CellY = 10,
        Skills = new() { [3368] = 5, [3075] = 5, [3434] = 5, [101] = 5 }, Units = [.. units],
        SkillState = busy ? 3 : 0, AimMode = 0, WalkCast = 0,
    };

    [Fact]
    public void PlanSelfSkillIgnoresTargetAndClampsLevel()
    {
        var p = Engine.Plan(State(), new RowSetting { Skill = 3368, Level = 9, Target = "Someone" }, Table(), out _);
        Assert.Equal((5, CastTarget.Self), p);
    }

    [Fact]
    public void PlanActorWithinFiveCellsOnly()
    {
        var near = new Unit(2692, "HelperI", false, 0, 0, 15, 13);
        var far = new Unit(2693, "HelperX", false, 0, 0, 16, 10);
        var t = Table();
        Assert.Equal((3, CastTarget.OnActor(2692)), Engine.Plan(State(false, near, far), new RowSetting { Skill = 3075, Level = 3, Target = "HelperI" }, t, out _));
        Assert.Null(Engine.Plan(State(false, near, far), new RowSetting { Skill = 3075, Target = "HelperX" }, t, out var why));
        Assert.Contains("ไกล", why);
        Assert.Null(Engine.Plan(State(false, near), new RowSetting { Skill = 3075, Target = "Nobody" }, t, out _));
        // ตัวเอง = เลขตัวเรา
        Assert.Equal((5, CastTarget.OnActor(119)), Engine.Plan(State(), new RowSetting { Skill = 3075, Target = Engine.SelfTarget }, t, out _));
    }

    [Fact]
    public void PlanGroundUsesTargetCell()
    {
        var partner = new Unit(20137, "Tiny10", true, 0, 0, 12, 7);
        Assert.Equal((5, CastTarget.OnCell(12, 7)), Engine.Plan(State(false, partner), new RowSetting { Skill = 3434, Target = "Tiny10" }, Table(), out _));
        Assert.Equal((5, CastTarget.OnCell(10, 10)), Engine.Plan(State(), new RowSetting { Skill = 3434 }, Table(), out _));
    }

    [Fact]
    public void PlanRefusesPassiveAndMissing()
    {
        Assert.Null(Engine.Plan(State(), new RowSetting { Skill = 101 }, Table(), out var why));
        Assert.Equal("ใช้สกิลนี้ไม่ได้ (ติดตัว)", why);
        Assert.Null(Engine.Plan(State(), new RowSetting { Skill = 3001 }, Table(), out why));
        Assert.Equal("ตัวละครนี้ไม่มีสกิลนี้", why);
    }

    static GameState Fighter(params Unit[] monsters) => new()
    {
        ProcessId = 1, Name = "Carldy", OwnId = 119, Map = 1, CellX = 10, CellY = 10,
        Skills = new() { [3084] = 5, [3046] = 5, [2142] = 5 }, Units = [], Monsters = [.. monsters],
        SkillState = 0, AimMode = 0, WalkCast = 0,
    };

    static Unit Mob(int id, int x, int y) => new(id, $"#{id}", false, 0, 0, x, y);

    [Fact]
    public void AttackAndCurseAreOffense()
    {
        var t = Table();
        Assert.True(t.Get(3001)!.At(5)!.IsOffense);
        Assert.True(t.Get(3084)!.At(5)!.IsOffense);  // คำสาป = ธงโจมตี
        Assert.True(t.Get(3084)!.At(5)!.IsUsable);
        Assert.False(t.Get(3075)!.At(5)!.IsOffense);
        Assert.False(t.Get(101)!.At(5)!.IsUsable);
    }

    [Fact]
    public void PlanAttackPicksNearestMonsterWithinFive()
    {
        var t = Table();
        var st = Fighter(Mob(500, 14, 10), Mob(501, 12, 11), Mob(502, 16, 10));
        // เป้า = ตัวใกล้สุด (ไม่สนชื่อเป้าที่ตั้งไว้)
        Assert.Equal((5, CastTarget.OnActor(501)), Engine.Plan(st, new RowSetting { Skill = 3084, Target = "HelperI" }, t, out _));
        // วางพื้น = ช่องของตัวใกล้สุด
        Assert.Equal((5, CastTarget.OnCell(12, 11)), Engine.Plan(st, new RowSetting { Skill = 3046 }, t, out _));
        // ออกเลย = ไม่ต้องมีเป้า
        Assert.Equal((5, CastTarget.Self), Engine.Plan(Fighter(), new RowSetting { Skill = 2142 }, t, out _));
        // ไกลเกิน 5 ช่อง = ข้าม (ไม่เดินเข้าไป)
        Assert.Null(Engine.Plan(Fighter(Mob(502, 16, 10)), new RowSetting { Skill = 3084 }, t, out var why));
        Assert.Equal("ข้าม: ไม่มีมอนใกล้", why);
        Assert.Null(Engine.Plan(Fighter(Mob(502, 16, 10)), new RowSetting { Skill = 3046 }, t, out _));
    }

    [Fact]
    public void AttackReachIsSkillRangeUpToFive()
    {
        Assert.Equal(1, Engine.AttackReach(new SkillLevel(1, TargetKind.Actor, 1, 0x34, 0, 0)));
        Assert.Equal(5, Engine.AttackReach(new SkillLevel(1, TargetKind.Actor, 8, 0x32, 0, 0)));
        Assert.Equal(1, Engine.AttackReach(new SkillLevel(1, TargetKind.Actor, 0, 0x32, 0, 0)));
        // ระยะสกิล 1 = มอนห่าง 2 ช่องไม่ยิง
        Assert.Null(Engine.NearestMonster(Fighter(Mob(500, 12, 10)), 1));
    }

    [Fact]
    public void NearestTieIsRandom()
    {
        var st = Fighter(Mob(500, 11, 10), Mob(501, 9, 10), Mob(502, 10, 13));
        var seen = new HashSet<int>();
        var rnd = new Random(1);
        for (int i = 0; i < 50; i++) seen.Add(Engine.NearestMonster(st, 5, rnd)!.Id);
        Assert.Equal([500, 501], seen.Order());
    }

    [Fact]
    public void SettingsRoundTrip()
    {
        var s = new Settings { Rows = [new RowSetting { Character = "Carldy", Skill = 3075, Level = 5, Target = "HelperI", Seconds = 90, On = true }] };
        var back = JsonSerializer.Deserialize(JsonSerializer.Serialize(s, SettingsJson.Default.Settings), SettingsJson.Default.Settings)!;
        var r = Assert.Single(back.Rows);
        Assert.Equal(("Carldy", 3075, 5, "HelperI", 90, true), (r.Character, r.Skill, r.Level, r.Target, r.Seconds, r.On));
    }

    [Fact]
    public void EnglishNamesEmbedded() => Assert.True(SkillTable.EnglishNames().Count > 500);

    /// <summary>effect.ssp จริงของเกม (ถ้ามีในเครื่อง): สกิลของ Carldy ที่เห็นในเกม 2026-10-25</summary>
    [Fact]
    public void RealSkillTable()
    {
        const string file = @"D:\necofullclient935rev1\Nekogame\Emil chronicle online\data\effect\effect.ssp";
        if (!File.Exists(file)) return;
        var t = SkillTable.Load(file);
        Assert.False(t.Get(101)!.At(5)!.IsBuff);
        Assert.Equal(TargetKind.Actor, t.Get(3075)!.At(5)!.Kind);
        Assert.True(t.Get(3075)!.At(5)!.IsBuff);
        Assert.Equal(TargetKind.Ground, t.Get(3434)!.At(5)!.Kind);
        Assert.Equal(TargetKind.Self, t.Get(3368)!.At(5)!.Kind);
    }
}
