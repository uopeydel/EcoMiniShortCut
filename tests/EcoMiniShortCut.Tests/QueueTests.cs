namespace EcoMiniShortCut.Tests;

/// <summary>เวลาปลอม: เดินเฉพาะตอน Sleep</summary>
sealed class FakeClock(DateTime start) : IClock
{
    public DateTime Now { get; private set; } = start;
    public void Sleep(int ms) => Now = Now.AddMilliseconds(ms);
}

/// <summary>
/// เกมปลอม: ร่ายสำเร็จ = สถานะ 3 + แถบร่าย CastMs (เวลาที่ผ่านเพิ่มตามเวลา) แล้วสถานะ 5 อีก 300 ms แล้วว่าง;
/// สกิลที่ติดคูลดาวน์ = client ส่งแล้วเซิร์ฟปฏิเสธ (สถานะ 3 อีก 80 ms แล้ว 0)
/// </summary>
sealed class FakeGame(IClock clock, string name, int castMs = 1000) : IGameClient
{
    public readonly List<(int Skill, DateTime At)> Casts = [];
    public readonly Dictionary<int, DateTime> CooldownUntil = [];
    DateTime start = DateTime.MinValue;
    bool refused;
    int lastCastMs;

    public GameState? ReadState() => new()
    {
        ProcessId = 1, Name = name, OwnId = 1, Map = 1, CellX = 10, CellY = 10,
        Skills = new() { [3368] = 5, [3159] = 5, [3075] = 5 }, Units = [], SkillState = 0, AimMode = 0, WalkCast = 0,
    };

    public CastState? ReadCast()
    {
        double t = (clock.Now - start).TotalMilliseconds;
        // ปฏิเสธ = แถบร่ายไม่ถูกแตะ (ค่าเดิมของครั้งก่อน)
        if (refused) return new CastState(t < 80 ? 3 : 0, 0, 0, lastCastMs, lastCastMs);
        if (t < castMs) return new CastState(3, 0, 0, castMs, (int)t);
        if (t < castMs + 300) return new CastState(5, 0, 0, castMs, castMs);
        return new CastState(0, 0, 0, lastCastMs, lastCastMs);
    }

    public readonly List<(int Key, DateTime At)> Keys = [];
    public CastResult PressKey(int n) { Keys.Add((n, clock.Now)); return new(true, "ok"); }
    public CastResult Walk(int x, int y) => new(true, "ok");
    public WalkGrid? ReadGrid(uint map) => null;
    public uint PlayerClicks() => 0;

    public CastResult Cast(int skill, int level, CastTarget target)
    {
        start = clock.Now;
        refused = CooldownUntil.TryGetValue(skill, out var until) && clock.Now < until;
        if (!refused) { Casts.Add((skill, clock.Now)); lastCastMs = castMs; }
        return new(true, "ok");
    }
}

public class QueueTests
{
    static readonly DateTime T0 = new(2026, 10, 26, 12, 0, 0);

    static SkillTable Table() => SkillTable.Parse(LogicTests.FakeSsp(
        (3368, "Cardinal", 5, TargetKind.Self, 0x842, true),
        (3159, "Zen", 5, TargetKind.Self, 0x42, true),
        (3075, "Holy Weapon", 5, TargetKind.Actor, 0x62, true)));

    static RowState Row(string ch, int skill, int secs) => new(new RowSetting { Character = ch, Skill = skill, Seconds = secs, On = true });

    static void RunUntil(ClientQueue q, FakeClock clock, DateTime end)
    {
        while (clock.Now < end)
            if (!q.Step()) clock.Sleep(100);
    }

    [Fact]
    public void SameScreenSecondSkillWaitsForFirstAndCountsFromItsOwnCast()
    {
        // ตัวอย่างของผู้ใช้: สองสกิล ทุก 7 วินาที ถึงเวลาพร้อมกันที่วินาทีที่ 7
        var clock = new FakeClock(T0);
        var game = new FakeGame(clock, "Astisalia", castMs: 700);
        var a = Row("Astisalia", 3368, 7);
        var b = Row("Astisalia", 3159, 7);
        a.Next = a.QueueKey = b.Next = b.QueueKey = T0.AddSeconds(7);
        var q = new ClientQueue(game, () => [a, b], Table(), clock);
        RunUntil(q, clock, T0.AddSeconds(16));

        var sec = game.Casts.Select(c => (c.Skill, Math.Round((c.At - T0).TotalSeconds, 1))).ToList();
        // สกิลแรกวินาทีที่ 7, ร่ายเสร็จ (0.7 + 0.3 วิ) แล้วสกิลสองที่ ~8; รอบต่อไป 14 และ ~15
        Assert.Equal(4, sec.Count);
        Assert.Equal((3368, 7.0), sec[0]);
        Assert.Equal(3159, sec[1].Skill);
        Assert.InRange(sec[1].Item2, 8.0, 8.1);
        Assert.Equal((3368, 14.0), sec[2]);
        Assert.Equal(3159, sec[3].Skill);
        Assert.InRange(sec[3].Item2, 15.0, 15.1);
        // ไม่มีการร่ายทับกัน: แต่ละครั้งเริ่มหลังครั้งก่อนเสร็จ (1 วินาที)
        for (int i = 1; i < game.Casts.Count; i++) Assert.True((game.Casts[i].At - game.Casts[i - 1].At).TotalMilliseconds >= 1000);
        Assert.StartsWith("✓ ", b.Status);
    }

    [Fact]
    public void FailedSkillGoesToBackOfQueueAndRetries()
    {
        var clock = new FakeClock(T0);
        var game = new FakeGame(clock, "Necy", castMs: 500);
        game.CooldownUntil[3368] = T0.AddSeconds(3); // สกิลแรกติดคูลดาวน์ 3 วินาที
        var a = Row("Necy", 3368, 30);
        var b = Row("Necy", 3159, 30);
        var q = new ClientQueue(game, () => [a, b], Table(), clock);

        Assert.True(q.Step()); // a: เกมไม่รับ -> ต่อคิว
        Assert.StartsWith("✗ ลองใหม่ 12:00:02", a.Status);
        Assert.Empty(game.Casts);
        RunUntil(q, clock, T0.AddSeconds(12));

        // b ไม่ต้องรอ a; a ลองใหม่ (เว้น 2 แล้ว 4 วินาที) จนผ่านหลังคูลดาวน์หมด
        Assert.Equal(3159, game.Casts[0].Skill);
        Assert.True(game.Casts[0].At < T0.AddSeconds(1));
        var aCast = Assert.Single(game.Casts, c => c.Skill == 3368);
        Assert.InRange(aCast.At, T0.AddSeconds(3), T0.AddSeconds(8));
        Assert.Equal(0, a.Fails);
        Assert.Equal(aCast.At.AddSeconds(30), a.Next);
    }

    [Fact]
    public void WaitsWhilePlayerIsCasting()
    {
        var clock = new FakeClock(T0);
        var game = new FakeGame(clock, "Eracia", castMs: 2000);
        game.Cast(1, 1, CastTarget.Self); // ผู้เล่นกดสกิลเอง (ร่าย 2 + 0.3 วิ)
        game.Casts.Clear();
        var a = Row("Eracia", 3368, 60);
        var q = new ClientQueue(game, () => [a], Table(), clock);
        Assert.True(q.Step());
        Assert.StartsWith("รอคิว", a.Status);
        RunUntil(q, clock, T0.AddSeconds(5));
        var c = Assert.Single(game.Casts);
        Assert.InRange(c.At, T0.AddMilliseconds(2300), T0.AddMilliseconds(2400));
    }

    [Fact]
    public void FunctionKeyRowPressesEverySeconds()
    {
        // ผู้ใช้ 2026-10-28: ยาที่ F1 ทุก 20 วินาที
        var clock = new FakeClock(T0);
        var game = new FakeGame(clock, "Necy");
        var f1 = new RowState(new RowSetting { Character = "Necy", Skill = -1, Seconds = 20, On = true });
        Assert.True(f1.Setting.IsKey);
        Assert.Equal(1, f1.Setting.Key);
        var q = new ClientQueue(game, () => [f1], Table(), clock);
        RunUntil(q, clock, T0.AddSeconds(45));
        Assert.Equal([0.0, 20.0, 40.0], game.Keys.Select(k => Math.Round((k.At - T0).TotalSeconds, 1)));
        Assert.All(game.Keys, k => Assert.Equal(1, k.Key));
        Assert.Empty(game.Casts);
        Assert.StartsWith("✓ F1", f1.Status);
    }

    [Fact]
    public void OtherCharactersRowsAreNotTaken()
    {
        var clock = new FakeClock(T0);
        var game = new FakeGame(clock, "Necy");
        var other = Row("Eracia", 3368, 7);
        var q = new ClientQueue(game, () => [other], Table(), clock);
        Assert.False(q.Step());
        Assert.Empty(game.Casts);
    }

    [Fact]
    public void ScreensRunInParallel()
    {
        // 3 จอ สกิลเดียวกันถึงเวลาพร้อมกัน = ร่ายพร้อมกัน (thread ละจอ, เวลาจริง)
        var clock = SystemClock.Instance;
        var names = new[] { "Astisalia", "Eracia", "Necy" };
        var games = names.Select(n => new FakeGame(clock, n, castMs: 400)).ToArray();
        var rows = names.Select(n => Row(n, 3368, 60)).ToArray();
        var threads = games.Select(g => new Thread(() =>
        {
            var q = new ClientQueue(g, () => rows, Table(), clock);
            var end = DateTime.Now.AddMilliseconds(900);
            while (DateTime.Now < end) if (!q.Step()) Thread.Sleep(10);
        })).ToArray();
        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join();
        var at = games.Select(g => Assert.Single(g.Casts).At).ToArray();
        Assert.True((at.Max() - at.Min()).TotalMilliseconds < 200, "casts should start together");
    }

    [Fact]
    public void JudgeSuccessAndFailure()
    {
        var idle = new CastState(0, 0, 0, 1000, 1000);
        // แถบร่ายเริ่มใหม่ (เวลาที่ผ่านเปลี่ยน)
        var j = new CastJudge(idle);
        Assert.Equal(CastOutcome.Pending, j.Feed(new CastState(3, 0, 0, 1000, 1000), 0));
        Assert.Equal(CastOutcome.Success, j.Feed(new CastState(3, 0, 0, 1000, 16), 40));
        // ร่ายทันที (ไม่มีแถบร่าย) = เห็นสถานะ 5
        j = new CastJudge(idle);
        Assert.Equal(CastOutcome.Pending, j.Feed(new CastState(3, 0, 0, 1000, 1000), 0));
        Assert.Equal(CastOutcome.Success, j.Feed(new CastState(5, 0, 0, 1000, 1000), 300));
        // เซิร์ฟปฏิเสธ = กลับเป็น 0
        j = new CastJudge(idle);
        Assert.Equal(CastOutcome.Pending, j.Feed(new CastState(3, 0, 0, 1000, 1000), 0));
        Assert.Equal(CastOutcome.Failed, j.Feed(new CastState(0, 0, 0, 1000, 1000), 100));
        // client ไม่ยอมกดเลย
        Assert.Equal(CastOutcome.Failed, new CastJudge(idle).Feed(idle, 0));
        // เดินเข้าระยะนานเกิน 3 วินาที = ถือว่ารับ
        j = new CastJudge(idle);
        Assert.Equal(CastOutcome.Success, j.Feed(new CastState(0, 0, 4, 1000, 1000), CastJudge.Timeout));
    }
}
