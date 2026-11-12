using System.Buffers.Binary;

namespace EcoMiniShortCut.Tests;

/// <summary>
/// เกมปลอมที่เดินได้: ตัวละครเดินเส้นตรงไปช่องที่สั่ง 4 ช่อง / วินาที (ตามเวลาของ FakeClock), มอนยืนนิ่ง,
/// ผู้เล่นคลิก = เพิ่ม Clicks แล้วตัวละครเดินไปที่ PlayerTo
/// </summary>
sealed class WalkGame(IClock clock, WalkGrid grid, (int X, int Y) start, params Unit[] monsters) : IGameClient
{
    public const double Speed = 4;
    public double X = start.X, Y = start.Y;
    public (int X, int Y)? To;
    public uint Map = grid.Map, Clicks;
    public readonly List<((int X, int Y) Cell, (int X, int Y) From, DateTime At)> Walks = [];
    public List<Unit> Monsters = [.. monsters];
    DateTime last = clock.Now;

    void Move()
    {
        double dt = (clock.Now - last).TotalSeconds;
        last = clock.Now;
        if (To is not { } t) return;
        double dx = t.X - X, dy = t.Y - Y, d = Math.Max(Math.Abs(dx), Math.Abs(dy));
        double step = Speed * dt;
        if (d <= step) { (X, Y) = (t.X, t.Y); To = null; return; }
        X += dx / d * step;
        Y += dy / d * step;
    }

    (int X, int Y) Cell => ((int)Math.Round(X), (int)Math.Round(Y));

    public GameState? ReadState()
    {
        Move();
        return new()
        {
            ProcessId = 1, Name = "Walker", OwnId = 1, Map = Map, CellX = Cell.X, CellY = Cell.Y, OwnX = (float)(X * 100), OwnZ = (float)(-Y * 100), // เกม: 1/100 ช่อง, z กลับด้าน
            Skills = new() { [3084] = 5 }, Units = [], Monsters = Monsters, SkillState = 0, AimMode = 0, WalkCast = 0,
        };
    }

    public CastState? ReadCast() => new CastState(0, 0, 0, 0, 0);
    public CastResult Cast(int skill, int level, CastTarget target) => new(true, "ok");
    public CastResult PressKey(int n) => new(true, "ok");
    public WalkGrid? ReadGrid(uint map) => map == grid.Map ? grid : null;
    public uint PlayerClicks() => Clicks;

    public CastResult Walk(int x, int y)
    {
        Move();
        Walks.Add(((x, y), Cell, clock.Now));
        To = (x, y);
        return new(true, "ok");
    }

    /// <summary>ผู้เล่นคลิกปุ่ม / หน้าต่างในเกม (ไม่เดิน)</summary>
    public void PlayerClickUi() => Clicks++;

    /// <summary>ผู้เล่นคลิกเดินเอง</summary>
    public void PlayerWalk(int x, int y) { Move(); Clicks++; To = (x, y); }
}

public class WalkTests
{
    static readonly DateTime T0 = new(2026, 10, 28, 12, 0, 0);

    /// <summary>ตารางเปิดทั้งหมด ยกเว้นช่องใน closed; events = ช่องวาป</summary>
    static WalkGrid Open(int w, int h, IEnumerable<(int X, int Y)>? closed = null, IEnumerable<(int X, int Y)>? events = null)
    {
        var walk = Enumerable.Repeat(true, w * h).ToArray();
        var ev = new bool[w * h];
        foreach (var (x, y) in closed ?? []) walk[y * w + x] = false;
        foreach (var (x, y) in events ?? []) ev[y * w + x] = true;
        return new WalkGrid(7, w, h, walk, ev);
    }

    static Unit Mob(int id, int x, int y) => new(id, $"#{id}", false, 0, 0, x, y);

    [Fact]
    public void GridFromMemoryClosesObjectsMaskAndAroundWarps()
    {
        const int w = 6, h = 6;
        var rec = new byte[w * h * WalkGrid.RecordSize];
        var mask = new byte[256 * 256 * 4];
        for (int i = 0; i < w * h; i++)
        {
            var r = rec.AsSpan(i * WalkGrid.RecordSize, WalkGrid.RecordSize);
            BinaryPrimitives.WriteUInt32LittleEndian(r[0x0D..], 2); // .map เดินได้
            r[0x20] = 1;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan((5 * w + 5) * WalkGrid.RecordSize), 10_000_123); // วาปที่ (5,5)
        rec[(0 * w + 1) * WalkGrid.RecordSize + 0x20] = 0;                                            // วัตถุที่ (1,0)
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan((0 * w + 2) * WalkGrid.RecordSize + 0x0D), 0); // .map เดินไม่ได้ (2,0)
        BinaryPrimitives.WriteUInt32LittleEndian(mask.AsSpan((3 * 256 + 0) * 4), 1);                  // เซิร์ฟปิด (3,0)
        // record +0 byte ที่ 4 (.map byte 4) ไม่ใช่เลข event
        rec[(2 * w + 2) * WalkGrid.RecordSize + 3] = 0x55;

        var g = WalkGrid.FromMemory(7, w, h, rec, mask);
        Assert.Equal(1, g.Events);
        Assert.True(g.Walkable(0, 0));
        Assert.False(g.Walkable(1, 0));
        Assert.False(g.Walkable(2, 0));
        Assert.False(g.Walkable(3, 0));
        Assert.True(g.Walkable(2, 2));
        // ช่องวาปและรอบ ๆ 1 ช่อง = ห้ามเดิน
        Assert.False(g.Walkable(5, 5));
        Assert.False(g.Walkable(4, 4));
        Assert.True(g.Walkable(3, 3));
        Assert.False(g.Walkable(-1, 0));
    }

    [Fact]
    public void PathGoesAroundWallAndWarpWithClearLegs()
    {
        // กำแพง x = 5 (y 0-8) เปิดที่ y = 9; วาปที่ (5, 9) ปิดทางนั้นด้วย → ต้องอ้อมไม่ได้: ไม่มีทาง
        var wall = Enumerable.Range(0, 9).Select(y => (5, y)).ToList();
        var g = Open(12, 14, wall);
        var path = PathFinder.Find(g, (2, 2), (x, y) => (x, y) == (8, 2), (8, 2));
        Assert.NotNull(path);
        Assert.Equal((8, 2), path![^1]);
        Assert.DoesNotContain(path, c => !g.Walkable(c.X, c.Y) && c != (2, 2));
        Assert.Contains(path, c => c.Y >= 9);
        var leg = PathFinder.FirstLeg(g, path, Walker.Leg);
        Assert.True(PathFinder.Clear(g, (2, 2), leg));
        Assert.True(PathFinder.Cells((2, 2), leg) <= Walker.Leg);

        // วาปตรงช่องเปิดทางเดียว = ไม่มีทาง (ไม่เดินผ่านวาป)
        var blocked = Open(12, 10, wall, [(5, 9)]);
        Assert.Null(PathFinder.Find(blocked, (2, 2), (x, y) => (x, y) == (8, 2), (8, 2)));
    }

    [Fact]
    public void ReordersAtSevenTenthsWithoutStopping()
    {
        // ผู้ใช้: ปลายทาง 100 ช่อง สั่งไปช่อง 10, ตัวละครถึงช่อง 7 = สั่งต่อทันที
        var clock = new FakeClock(T0);
        var game = new WalkGame(clock, Open(120, 5), (0, 2), Mob(900, 100, 2));
        var w = new Walker(game, new TargetClaims(() => clock.Now), clock);
        for (int i = 0; i < 60; i++) { w.Tick(game.ReadState()!, 2); clock.Sleep(100); }

        Assert.True(game.Walks.Count >= 3);
        Assert.Equal((10, 2), game.Walks[0].Cell);
        for (int i = 1; i < game.Walks.Count; i++)
        {
            var (prev, cur) = (game.Walks[i - 1], game.Walks[i]);
            int len = PathFinder.Cells(prev.From, prev.Cell), done = PathFinder.Cells(prev.From, cur.From);
            Assert.InRange(done, (int)Math.Ceiling(len * Walker.ReorderAt), len - 1); // สั่งต่อก่อนถึงปลายช่วง
        }
        Assert.Contains("เดินไปหา #900", w.Status);
    }

    [Fact]
    public void StopsWhenMonsterInReach()
    {
        var clock = new FakeClock(T0);
        var game = new WalkGame(clock, Open(40, 5), (0, 2), Mob(900, 12, 2));
        var w = new Walker(game, new TargetClaims(() => clock.Now), clock);
        for (int i = 0; i < 60; i++) { w.Tick(game.ReadState()!, 3); clock.Sleep(100); }
        var st = game.ReadState()!;
        Assert.InRange(PathFinder.Cells((st.CellX, st.CellY), (12, 2)), 0, 3);
        // คำสั่งสุดท้าย = หยุดที่ช่องที่ยืน
        Assert.False(w.Walking);
        Assert.Equal(game.Walks[^1].From, game.Walks[^1].Cell);
        Assert.False(w.Tick(st, 3));
    }

    [Fact]
    public void PlayerClickTakesOverUntilStillForOneSecond()
    {
        var clock = new FakeClock(T0);
        var game = new WalkGame(clock, Open(120, 10), (0, 2), Mob(900, 100, 2));
        var w = new Walker(game, new TargetClaims(() => clock.Now), clock);
        w.Tick(game.ReadState()!, 2);
        int before = game.Walks.Count;
        Assert.Equal(1, before);

        // ผู้เล่นคลิกเดินไป (0, 8): 6 ช่อง = 1.5 วินาที แล้วยืนนิ่ง
        clock.Sleep(100);
        game.PlayerWalk(0, 8);
        var end = clock.Now.AddMilliseconds(1500 + Walker.YieldMs - 200);
        while (clock.Now < end) { w.Tick(game.ReadState()!, 2); clock.Sleep(100); } // ช่วงแรก = ดูผลคลิก (ไม่สั่ง), แล้วผู้เล่นคุม
        Assert.Equal(before, game.Walks.Count);
        Assert.Equal("ผู้เล่นคุมอยู่", w.Status);

        // ยืนนิ่งครบ 1 วินาทีหลังถึงที่ผู้เล่นสั่ง = กลับมาคุม
        for (int i = 0; i < 6; i++) { w.Tick(game.ReadState()!, 2); clock.Sleep(100); }
        Assert.True(game.Walks.Count > before);
        Assert.Equal((0, 8), game.Walks[before].From);
    }

    [Fact]
    public void UiClickDoesNotTakeOver()
    {
        // ผู้ใช้ 2026-10-28: นับแค่คลิกเดิน; คลิกปุ่ม / หน้าต่าง = ตัวละครเดินต่อตามทางของเรา
        var clock = new FakeClock(T0);
        var game = new WalkGame(clock, Open(120, 5), (0, 2), Mob(900, 100, 2));
        var w = new Walker(game, new TargetClaims(() => clock.Now), clock);
        for (int i = 0; i < 5; i++) { w.Tick(game.ReadState()!, 2); clock.Sleep(100); }
        game.PlayerClickUi();
        for (int i = 0; i < 30; i++) { w.Tick(game.ReadState()!, 2); clock.Sleep(100); }
        Assert.NotEqual("ผู้เล่นคุมอยู่", w.Status);
        Assert.True(game.Walks.Count >= 3);

        // ยืนนิ่ง (ไม่มีมอน) แล้วคลิก UI = ไม่สนหลัง 0.6 วินาที
        var idle = new WalkGame(clock, Open(20, 5), (0, 2));
        var w2 = new Walker(idle, new TargetClaims(() => clock.Now), clock);
        w2.Tick(idle.ReadState()!, 2);
        idle.PlayerClickUi();
        for (int i = 0; i < 8; i++) { w2.Tick(idle.ReadState()!, 2); clock.Sleep(100); }
        Assert.Equal("ไม่เห็นมอน", w2.Status);
    }

    [Fact]
    public void MapChangeStopsEveryRowOfTheCharacter()
    {
        var clock = new FakeClock(T0);
        var game = new WalkGame(clock, Open(120, 5), (0, 2), Mob(900, 100, 2));
        var table = SkillTable.Parse(LogicTests.FakeSsp((3084, "Curse", 5, TargetKind.Actor, 0x32, true)));
        var attack = new RowState(new RowSetting { Character = "Walker", Skill = 3084, Seconds = 5, On = true, Walk = true });
        var potion = new RowState(new RowSetting { Character = "Walker", Skill = -1, Seconds = 20, On = true });
        var stopped = new List<(string, string)>();
        var q = new ClientQueue(game, () => [attack, potion], table, clock, new TargetClaims(() => clock.Now), (n, why) =>
        {
            stopped.Add((n, why));
            attack.Setting.On = potion.Setting.On = false;
        });
        for (int i = 0; i < 20; i++) if (!q.Step()) clock.Sleep(100);
        Assert.NotEmpty(game.Walks);
        Assert.Empty(stopped);

        game.Map = 8; // เผลอเข้าวาป
        for (int i = 0; i < 5; i++) if (!q.Step()) clock.Sleep(100);
        var s = Assert.Single(stopped);
        Assert.Equal("Walker", s.Item1);
        Assert.StartsWith("หยุด: เปลี่ยนแผนที่", s.Item2);
    }

    [Fact]
    public void TwoGamesWalkToDifferentMonsters()
    {
        var clock = new FakeClock(T0);
        var claims = new TargetClaims(() => clock.Now);
        var grid = Open(60, 20);
        var a = new WalkGame(clock, grid, (0, 5), Mob(900, 40, 5), Mob(901, 40, 15));
        var b = new WalkGame(clock, grid, (0, 6), Mob(900, 40, 5), Mob(901, 40, 15));
        var wa = new Walker(a, claims, clock);
        var wb = new Walker(b, claims, clock);
        // pid ต่างกัน: เกมปลอมคืน pid 1 ทั้งคู่ จึงแก้ใน state
        var sa = a.ReadState()!;
        var sb = b.ReadState()!;
        wa.Tick(sa, 2);
        wb.Tick(new GameState
        {
            ProcessId = 2, Name = "B", OwnId = 2, Map = sb.Map, CellX = sb.CellX, CellY = sb.CellY, OwnX = sb.OwnX, OwnZ = sb.OwnZ,
            Skills = sb.Skills, Units = [], Monsters = sb.Monsters, SkillState = 0, AimMode = 0, WalkCast = 0,
        }, 2);
        Assert.Contains("#900", wa.Status);
        Assert.Contains("#901", wb.Status);
    }
}
