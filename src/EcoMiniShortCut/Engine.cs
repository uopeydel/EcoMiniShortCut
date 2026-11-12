using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EcoMiniShortCut;

/// <summary>แถวบัฟหนึ่งแถว (บันทึกลงไฟล์)</summary>
sealed class RowSetting
{
    /// <summary>ชื่อตัวละครที่กดสกิล</summary>
    public string Character { get; set; } = "";
    /// <summary>เลขสกิล; -1 ถึง -8 = กดปุ่ม F1-F8 ในเกม (ผู้ใช้ 2026-10-28: เช่นยาที่ F1 ทุก 20 วินาที)</summary>
    public int Skill { get; set; }
    /// <summary>สกิลโจมตี: ไม่มีมอนในระยะ = เดินไปหา</summary>
    public bool Walk { get; set; }

    public const int MaxKey = 8;
    [JsonIgnore] public bool IsKey => Skill is < 0 and >= -MaxKey;
    /// <summary>เลขปุ่ม F (1-8; ไม่ใช่แถวปุ่ม = 0)</summary>
    [JsonIgnore] public int Key => IsKey ? -Skill : 0;
    /// <summary>เลเวลที่จะใช้ (0 = เลเวลสูงสุดที่มี)</summary>
    public int Level { get; set; }
    /// <summary>ชื่อเป้า ("" = ตัวเอง)</summary>
    public string Target { get; set; } = "";
    public int Seconds { get; set; } = 60;
    public bool On { get; set; }
}

sealed class Settings
{
    public List<RowSetting> Rows { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
partial class SettingsJson : JsonSerializerContext;

/// <summary>สถานะการทำงานของแถว (ไม่บันทึก)</summary>
sealed class RowState(RowSetting setting)
{
    public RowSetting Setting { get; } = setting;
    /// <summary>ถึงเวลาใช้ครั้งต่อไป (ร่ายสำเร็จ = เวลาที่สั่งร่าย + วินาทีที่ตั้ง)</summary>
    public DateTime Next { get; set; } = DateTime.MinValue;
    /// <summary>ลำดับในคิว: เวลาที่เข้าคิว (ถึงเวลา = Next; ร่ายไม่สำเร็จ = เวลาที่ไม่สำเร็จ = ไปต่อท้ายคิว)</summary>
    public DateTime QueueKey { get; set; } = DateTime.MinValue;
    /// <summary>ไม่สำเร็จแล้วรอก่อนลองใหม่ถึงเวลานี้</summary>
    public DateTime NotBefore { get; set; } = DateTime.MinValue;
    /// <summary>ไม่สำเร็จติดกันกี่ครั้ง (ไว้เว้นระยะลองใหม่ให้ห่างขึ้น)</summary>
    public int Fails { get; set; }
    public string Status { get; set; } = "";

    public void Reset() { Next = QueueKey = NotBefore = DateTime.MinValue; Fails = 0; Status = ""; }
}

/// <summary>เวลา (แยกไว้ให้ test เลื่อนเวลาเองได้)</summary>
interface IClock
{
    DateTime Now { get; }
    void Sleep(int ms);
}

sealed class SystemClock : IClock
{
    public static SystemClock Instance { get; } = new();
    public DateTime Now => DateTime.Now;
    public void Sleep(int ms) => Thread.Sleep(ms);
}

/// <summary>เกมหนึ่งตัวในมุมของคิว (แยกไว้ให้ test ใช้เกมปลอมได้)</summary>
interface IGameClient : IWalkClient
{
    CastState? ReadCast();
    CastResult Cast(int skill, int level, CastTarget target);
    /// <summary>กดปุ่ม F (1-8)</summary>
    CastResult PressKey(int n);
}

/// <summary>ผลของการร่ายที่ดูจากหน่วยความจำหลังสั่ง</summary>
enum CastOutcome { Pending, Success, Failed }

/// <summary>
/// ตัดสินว่าเซิร์ฟรับการร่ายไหม จากสถานะที่อ่านซ้ำทุก ~20 ms หลังสั่ง (eco.exe):
/// - สำเร็จ: 0x1389 ผล 0 -> FUN_008BF1A0 ตั้งสถานะ 3 + แถบร่าย (FUN_009011A0: เวลาร่าย +0x124E8, เวลาที่ผ่าน +0x124EC เริ่มใหม่แล้วเพิ่มทุกเฟรม),
///   แล้วตอนท่าสกิลออก = สถานะ 5
/// - ไม่สำเร็จ (คูลดาวน์ / MP / ...): 0x1389 ผลติดลบ -> FUN_00868600 ตั้งสถานะกลับเป็น 0; หรือ client ไม่ยอมกดเลย (นั่ง / ขี่ / สถานะอื่น) = สถานะไม่เปลี่ยน
/// - ไม่รู้ผลใน 3 วินาทีแต่ยังไม่ว่าง = ถือว่าเกมรับ (กันร่ายซ้ำ)
/// </summary>
sealed class CastJudge(CastState before)
{
    public const int Timeout = 3000;
    int lastElapsed = before.CastElapsed;

    public CastOutcome Feed(CastState s, long ms)
    {
        if (s.State == 5) return CastOutcome.Success;
        if (s.State is 3 or 4 && s.CastMs > 0 && (s.CastMs != before.CastMs || s.CastElapsed != lastElapsed)) return CastOutcome.Success;
        lastElapsed = s.CastElapsed;
        if (!s.Busy) return CastOutcome.Failed;
        return ms >= Timeout ? CastOutcome.Success : CastOutcome.Pending;
    }
}

/// <summary>
/// คิวของเกมหนึ่งตัว (ผู้ใช้ 2026-10-26): แต่ละจอมี thread ของตัวเอง = จอต่างกันร่ายพร้อมกันได้.
/// ในจอเดียวกัน แถวที่ถึงเวลาเข้าคิวตามเวลา (เท่ากัน = ตามลำดับแถว): ตัวละครยังร่าย / เล็งอยู่ = รอ; ร่ายสำเร็จ = รอจนร่ายเสร็จแล้วค่อยตัวต่อไป,
/// นับรอบใหม่จากเวลาที่ร่ายจริง; ร่ายไม่สำเร็จ (คูลดาวน์ ฯลฯ) = ไปต่อท้ายคิว ลองใหม่ (เว้น 2, 4, 8 ... วินาที ไม่เกินรอบของแถว).
/// แถว F1-F8 = กดปุ่มนั้นในเกม (ผลดูไม่ได้: ถือว่าสำเร็จ). แถวโจมตีที่ติ๊ก "เดิน" = ไม่มีมอนในระยะก็เดินไปหา (Walker);
/// ระหว่างมีแถวเดินเปิดอยู่ แผนที่เปลี่ยน (เผลอเข้าวาป) = ปิดทุกแถวของตัวละครนั้นทันที (ผู้ใช้ 2026-10-28)
/// </summary>
sealed class ClientQueue
{
    /// <summary>ร่ายเสร็จช้าสุดเท่านี้ (ไม่ว่างเกินนี้ = เลิกรอ)</summary>
    public const int MaxCastWait = 60_000;
    public const int Poll = 20;
    /// <summary>แถวเดินที่ไม่มีมอนในระยะ = ลองใหม่เร็ว ๆ (กำลังเดินเข้าไป)</summary>
    public const int WalkRetryMs = 500;

    readonly IGameClient client;
    readonly Func<IReadOnlyList<RowState>> rows;
    readonly SkillTable skills;
    readonly IClock clock;
    readonly TargetClaims? claims;
    readonly Action<string, string>? stopCharacter;
    readonly Walker walker;
    uint walkMap;

    public ClientQueue(IGameClient client, Func<IReadOnlyList<RowState>> rows, SkillTable skills, IClock clock, TargetClaims? claims = null,
        Action<string, string>? stopCharacter = null)
    {
        (this.client, this.rows, this.skills, this.clock, this.claims, this.stopCharacter) = (client, rows, skills, clock, claims, stopCharacter);
        walker = new Walker(client, claims ?? TargetClaims.None, clock);
    }

    /// <summary>แถวที่ถึงคิวของตัวละครนี้ (null = ยังไม่มี)</summary>
    internal static RowState? PickNext(IReadOnlyList<RowState> rows, string character, DateTime now)
    {
        RowState? best = null;
        foreach (var r in rows)
        {
            if (!r.Setting.On || r.Setting.Character != character || r.Next > now || r.NotBefore > now) continue;
            if (best is null || r.QueueKey < best.QueueKey) best = r; // เท่ากัน = แถวบนก่อน
        }
        return best;
    }

    /// <summary>แถวโจมตีที่ติ๊กเดินของตัวละครนี้ + ระยะที่ต้องเข้าให้ถึง (น้อยสุดของทุกแถว = ทุกสกิลยิงถึง)</summary>
    (List<RowState> Rows, int Reach) WalkRows(IReadOnlyList<RowState> all, GameState st)
    {
        var list = new List<RowState>();
        int reach = int.MaxValue;
        foreach (var r in all)
        {
            if (!r.Setting.On || !r.Setting.Walk || r.Setting.Character != st.Name || r.Setting.IsKey) continue;
            int have = st.Skills.GetValueOrDefault(r.Setting.Skill);
            if (have <= 0) continue;
            var info = skills.Get(r.Setting.Skill)?.At(r.Setting.Level <= 0 ? have : Math.Min(r.Setting.Level, have));
            if (info is not { IsOffense: true }) continue;
            list.Add(r);
            reach = Math.Min(reach, info.Kind == TargetKind.Self ? 1 : Engine.AttackReach(info));
        }
        return (list, reach);
    }

    /// <summary>ทำหนึ่งขั้น (false = ไม่มีงาน ให้พักก่อน)</summary>
    public bool Step()
    {
        var now = clock.Now;
        var all = rows();
        bool due = all.Any(r => r.Setting.On && r.Next <= now && r.NotBefore <= now);
        bool anyWalk = all.Any(r => r.Setting.On && r.Setting.Walk);
        if (!due && !anyWalk) { walkMap = 0; return false; } // ไม่มีแถวไหนถึงเวลา: ไม่ต้องอ่านเกม
        var st = client.ReadState();
        if (st is null) return false;

        var (walkRows, reach) = WalkRows(all, st);
        if (walkRows.Count > 0)
        {
            // เผลอเข้าวาป / เปลี่ยนแผนที่ระหว่างเดิน = หยุดทุก action ของตัวละครนี้
            if (walkMap != 0 && walkMap != st.Map)
            {
                walkMap = 0;
                walker.Reset();
                stopCharacter?.Invoke(st.Name, $"หยุด: เปลี่ยนแผนที่ {clock.Now:HH:mm:ss}");
                return true;
            }
            walkMap = st.Map;
        }
        else { walkMap = 0; walker.Reset(); }

        var row = due ? PickNext(all, st.Name, clock.Now) : null;
        if (row is not null) return Run(row, st, walkRows.Contains(row), reach);

        if (walkRows.Count == 0) return false;
        walker.Tick(st, reach);
        if (walker.Status.Length > 0) foreach (var r in walkRows) r.Status = walker.Status;
        return false; // เดินอยู่: พักก่อนดูรอบต่อไป (~100 ms)
    }

    bool Run(RowState row, GameState st, bool walks, int reach)
    {
        var set = row.Setting;
        int secs = Math.Max(1, set.Seconds);

        // รอจนตัวละครว่าง (ร่าย / เล็ง / เดินไปร่ายอยู่ ทั้งของเราและที่ผู้เล่นกดเอง)
        var before = client.ReadCast();
        if (before is null) return false;
        if (before.Value.Busy)
        {
            row.Status = "รอคิว (ยังร่ายอยู่)";
            clock.Sleep(Poll);
            return true;
        }

        var start = clock.Now;
        if (set.IsKey)
        {
            // F1-F8: กดแล้วนับรอบใหม่; ของในช่องนั้นร่าย / ใช้ = รอจนเสร็จ
            var k = client.PressKey(set.Key);
            if (!k.Ok) { Failed(row, k.Text, secs); return true; }
            row.Next = row.QueueKey = start.AddSeconds(secs);
            row.Fails = 0;
            row.NotBefore = DateTime.MinValue;
            WaitIdle(300);
            row.Status = $"✓ F{set.Key} {start:HH:mm:ss} → {row.Next:HH:mm:ss}";
            return true;
        }

        var plan = Engine.Plan(st, set, skills, out string why, claims);
        if (plan is null)
        {
            if (!walks)
            {
                // ข้ามรอบนี้ (เป้าไม่อยู่ใกล้ / ไม่มีสกิล): นับรอบใหม่
                row.Next = row.QueueKey = clock.Now.AddSeconds(secs);
                row.Status = $"{why} {clock.Now:HH:mm:ss}";
                return true;
            }
            // แถวเดิน: เดินเข้าไปแล้วลองใหม่เร็ว ๆ
            row.Next = row.QueueKey = clock.Now.AddMilliseconds(WalkRetryMs);
            walker.Tick(st, reach);
            row.Status = walker.Status.Length > 0 ? walker.Status : why;
            return false;
        }

        var res = client.Cast(set.Skill, plan.Value.Level, plan.Value.Target);
        if (!res.Ok) { Failed(row, res.Text, secs); return true; }

        // ดูผลจากหน่วยความจำ
        var judge = new CastJudge(before.Value);
        var outcome = CastOutcome.Pending;
        long waited = 0;
        while (outcome == CastOutcome.Pending)
        {
            var c = client.ReadCast();
            if (c is null) { Failed(row, "ออกจากเกม", secs); return true; }
            outcome = judge.Feed(c.Value, waited);
            if (outcome != CastOutcome.Pending) break;
            clock.Sleep(Poll);
            waited += Poll;
        }
        if (outcome == CastOutcome.Failed) { Failed(row, "(คูลดาวน์/MP/นั่ง)", secs); return true; }

        // สำเร็จ: นับรอบใหม่จากเวลาที่ร่าย แล้วรอร่ายเสร็จก่อนแถวต่อไป
        row.Next = row.QueueKey = start.AddSeconds(secs);
        row.Fails = 0;
        row.NotBefore = DateTime.MinValue;
        row.Status = "กำลังร่าย";
        WaitIdle(0);
        row.Status = $"✓ {start:HH:mm:ss} → {row.Next:HH:mm:ss}";
        return true;
    }

    /// <summary>รอจนไม่ร่าย / เล็งแล้ว (first = รอก่อนเริ่มดูกี่ ms: ให้เกมรับปุ่มก่อน)</summary>
    void WaitIdle(int first)
    {
        if (first > 0) clock.Sleep(first);
        for (int t = 0; t < MaxCastWait; t += Poll)
        {
            var c = client.ReadCast();
            if (c is null || !c.Value.Busy) break;
            clock.Sleep(Poll);
        }
    }

    void Failed(RowState row, string why, int secs)
    {
        row.Fails++;
        int delay = Math.Min(secs, 2 << Math.Min(row.Fails - 1, 10));
        row.QueueKey = clock.Now;
        row.NotBefore = clock.Now.AddSeconds(delay);
        row.Status = $"✗ ลองใหม่ {row.NotBefore:HH:mm:ss} {why}";
    }
}

/// <summary>
/// เป้ามอนที่แต่ละจอเล็งอยู่ (ใช้ร่วมกันทุกจอ; ผู้ใช้ 2026-10-28): หลายจอยิงมอน = กระจายไปหลาย ๆ ตัว ไม่รุมตัวเดียว,
/// มีมอนตัวเดียว = ยิงตัวเดียวกันพร้อมกันได้. เลือก = ตัวที่จออื่นเล็งอยู่น้อยสุด; เท่ากัน = ตัวเดิมของจอนี้ก่อน (ไม่สลับไปมา) แล้วสุ่ม.
/// เลขมอนเหมือนกันทุกจอ (--dump 2026-10-26: 5 จอเห็นเลขเดียวกัน). การเล็งเก่ากว่า Expire = ไม่นับ
/// </summary>
sealed class TargetClaims(Func<DateTime>? now = null, Random? random = null)
{
    public static readonly TimeSpan Expire = TimeSpan.FromSeconds(30);
    /// <summary>ไม่แบ่งกับใคร (คำสั่ง --cast)</summary>
    public static TargetClaims None => new();

    readonly Func<DateTime> now = now ?? (() => DateTime.Now);
    readonly Random random = random ?? Random.Shared;
    readonly object gate = new();
    /// <summary>จอ (pid) -> (แผนที่, มอน, เวลาที่เล็ง)</summary>
    readonly Dictionary<int, (uint Map, int Monster, DateTime At)> claims = [];

    /// <summary>
    /// เลือกเป้าจาก candidates แล้วจดว่าจอนี้เล็งตัวนั้น (ไม่มี = null). nearestFirst = เท่ากันแล้วไม่ใช่ตัวเดิม เอาตัวแรกของ candidates
    /// (ผู้เรียกเรียงใกล้ไกลไว้: เดินหามอนตัวใกล้สุด) แทนสุ่ม
    /// </summary>
    public Unit? Pick(GameState st, IReadOnlyList<Unit> candidates, bool nearestFirst = false)
    {
        if (candidates.Count == 0) return null;
        lock (gate)
        {
            var t = now();
            var counts = new Dictionary<int, int>();
            foreach (var (pid, c) in claims)
                if (pid != st.ProcessId && c.Map == st.Map && t - c.At < Expire) counts[c.Monster] = counts.GetValueOrDefault(c.Monster) + 1;
            int mine = claims.TryGetValue(st.ProcessId, out var own) && own.Map == st.Map ? own.Monster : 0;
            int least = candidates.Min(u => counts.GetValueOrDefault(u.Id));
            var free = candidates.Where(u => counts.GetValueOrDefault(u.Id) == least).ToList();
            var pick = free.FirstOrDefault(u => u.Id == mine) ?? (nearestFirst ? free[0] : free[random.Next(free.Count)]);
            claims[st.ProcessId] = (st.Map, pick.Id, t);
            return pick;
        }
    }
}

/// <summary>เกมที่เปิดอยู่หนึ่งตัว + thread คิวของมัน</summary>
sealed class GameSession(GameMemory memory) : IGameClient, IDisposable
{
    public GameMemory Memory { get; } = memory;
    public GameState? State { get; set; }
    GameHook? hook;
    string? hookError;
    Thread? thread;
    volatile bool stop;

    /// <summary>ช่องสั่งงาน (ติดตั้งครั้งแรกที่ใช้; ไม่ได้ = null + เหตุผล)</summary>
    public GameHook? Hook(out string why)
    {
        why = hookError ?? "";
        if (hook is not null || hookError is not null) return hook;
        hook = GameHook.Attach(Memory, out why);
        if (hook is null) hookError = why;
        return hook;
    }

    public GameState? ReadState() => State = GameReader.Read(Memory);
    public CastState? ReadCast() => GameReader.ReadCast(Memory);
    public CastResult Cast(int skill, int level, CastTarget target) =>
        Hook(out string why) is { } h ? h.Cast(skill, level, target) : new(false, why);
    public CastResult PressKey(int n) => Hook(out string why) is { } h ? h.PressKey(n) : new(false, why);
    public CastResult Walk(int x, int y) => Hook(out string why) is { } h ? h.Walk(x, y) : new(false, why);
    public WalkGrid? ReadGrid(uint map) => WalkGrid.Read(Memory, map);
    public uint PlayerClicks() => Hook(out _)?.Clicks() ?? 0;

    public void Start(ClientQueue queue)
    {
        thread = new Thread(() =>
        {
            while (!stop)
            {
                try { if (!queue.Step()) Thread.Sleep(100); }
                catch (IOException) { Thread.Sleep(500); }
            }
            Memory.Dispose();
        }) { IsBackground = true, Name = $"queue {Memory.ProcessId}" };
        thread.Start();
    }

    public void Dispose()
    {
        stop = true;
        if (thread is null) Memory.Dispose();
        else thread.Join(3000);
    }
}

/// <summary>
/// ตัวทำงาน: หาเกมที่เปิดอยู่ (ทุก 3 วินาที) แล้วให้แต่ละเกมมีคิวของตัวเอง (ClientQueue).
/// เป้าต้องอยู่ในระยะ 5 ช่อง ไม่งั้นข้ามรอบนั้น (ผู้ใช้ 2026-10-25)
/// </summary>
sealed class Engine : IDisposable
{
    public const int NearCells = 5;
    public const string SelfTarget = "";

    readonly string gameFolder;
    readonly string settingsFile;
    readonly object gate = new();
    readonly Dictionary<int, GameSession> games = [];
    readonly List<RowState> rows = [];
    /// <summary>เป้ามอนของทุกจอ (กระจายเป้า)</summary>
    readonly TargetClaims claims = new();
    bool running;

    public SkillTable Skills { get; }

    public Engine(string gameFolder, SkillTable skills, string settingsFile)
    {
        this.gameFolder = Path.GetFullPath(gameFolder);
        Skills = skills;
        this.settingsFile = settingsFile;
        foreach (var r in LoadSettings(settingsFile).Rows) rows.Add(new RowState(r));
    }

    static Settings LoadSettings(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize(File.ReadAllText(file), SettingsJson.Default.Settings) ?? new() : new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        Settings s;
        lock (gate) s = new Settings { Rows = [.. rows.Select(r => r.Setting)] };
        try { File.WriteAllText(settingsFile, JsonSerializer.Serialize(s, SettingsJson.Default.Settings)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ---------------------------------------------------------------- rows (เรียกจากหน้าจอ)

    public int RowCount { get { lock (gate) return rows.Count; } }
    public RowState Row(int i) { lock (gate) return rows[i]; }
    IReadOnlyList<RowState> Rows() { lock (gate) return [.. rows]; }
    public void AddRow() { lock (gate) rows.Add(new RowState(new RowSetting())); Save(); }
    public void RemoveRow(int i) { lock (gate) if (i >= 0 && i < rows.Count) rows.RemoveAt(i); Save(); }

    /// <summary>แก้แถว: เปิดแถว / เปลี่ยนตัวละคร / สกิล = เริ่มใหม่ (ใช้ทันทีรอบถัดไป)</summary>
    public void Change(int i, Action<RowSetting> edit)
    {
        lock (gate)
        {
            if (i < 0 || i >= rows.Count) return;
            var s = rows[i].Setting;
            var (on, ch, sk) = (s.On, s.Character, s.Skill);
            edit(s);
            if ((s.On && !on) || s.Character != ch || s.Skill != sk) rows[i].Reset();
            if (!s.On) rows[i].Status = "";
        }
        Save();
    }

    /// <summary>ปิดทุกแถวของตัวละครนี้ (เผลอเปลี่ยนแผนที่ระหว่างเดิน; เรียกจาก thread คิว)</summary>
    void StopCharacter(string name, string why)
    {
        lock (gate)
            foreach (var r in rows.Where(r => r.Setting.Character == name && r.Setting.On))
            {
                r.Setting.On = false;
                r.Status = why;
            }
        Save();
    }

    // ---------------------------------------------------------------- games

    /// <summary>ตัวละครที่ออนอยู่</summary>
    public List<GameState> Online()
    {
        lock (gate) return [.. games.Values.Select(g => g.State).OfType<GameState>().OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public GameSession? Session(int pid) { lock (gate) return games.GetValueOrDefault(pid); }

    public GameState? Find(string name)
    {
        lock (gate) return games.Values.Select(g => g.State).OfType<GameState>().FirstOrDefault(s => s.Name == name);
    }

    /// <summary>หา eco.exe ในโฟลเดอร์เดียวกับโปรแกรมนี้ แล้วอ่านสถานะใหม่ (เกมปิด = หายจากรายการ; เปลี่ยนตัวละคร = ชื่อใหม่)</summary>
    public void Scan()
    {
        var alive = new HashSet<int>();
        foreach (var p in Process.GetProcessesByName("eco"))
            using (p) alive.Add(p.Id);
        List<GameSession> gone;
        List<(int Pid, GameSession? S)> todo;
        lock (gate)
        {
            gone = [.. games.Where(g => !alive.Contains(g.Key)).Select(g => g.Value)];
            foreach (var pid in games.Keys.Where(k => !alive.Contains(k)).ToList()) games.Remove(pid);
            todo = [.. alive.Select(pid => (pid, games.GetValueOrDefault(pid)))];
        }
        foreach (var g in gone) g.Dispose();
        foreach (var (pid, existing) in todo)
        {
            var s = existing;
            if (s is null)
            {
                var m = GameMemory.Open(pid);
                if (m is null) continue;
                // เฉพาะเกมในโฟลเดอร์เดียวกับโปรแกรมนี้
                if (!string.Equals(Path.GetDirectoryName(m.ExePath), gameFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) { m.Dispose(); continue; }
                s = new GameSession(m);
                bool start;
                lock (gate) { games[pid] = s; start = running; }
                if (start) s.Start(new ClientQueue(s, Rows, Skills, SystemClock.Instance, claims, StopCharacter));
            }
            var st = GameReader.Read(s.Memory);
            lock (gate) s.State = st;
        }
    }

    /// <summary>เริ่มคิวของทุกเกม (เกมที่เจอทีหลังเริ่มเองตอน Scan)</summary>
    public void Start()
    {
        List<GameSession> list;
        lock (gate) { running = true; list = [.. games.Values]; }
        foreach (var s in list) s.Start(new ClientQueue(s, Rows, Skills, SystemClock.Instance, claims, StopCharacter));
    }

    /// <summary>
    /// ตัดสินว่าจะร่ายอย่างไร (null = ข้าม, เหตุผลใน why): มีสกิล, เป็นบัฟ / โจมตี / คำสาป, เป้าอยู่ใน 5 ช่อง.
    /// เลือกเป้า = ใส่ยูนิต; วางพื้น = ช่องที่ยูนิตยืน; ใช้กับตัวเอง = กดเลย. (ว่างหรือไม่ = ClientQueue รอเอง)
    /// โจมตี / คำสาป (ผู้ใช้ 2026-10-26, 10-28): ไม่เดิน; เป้า = มอนในระยะสกิลที่จออื่นเล็งน้อยสุด (TargetClaims), วางพื้น = ช่องของมอนนั้น,
    /// ออกเลย = กดเลย. ไม่มีมอนในระยะ = ข้ามรอบ
    /// </summary>
    internal static (int Level, CastTarget Target)? Plan(GameState st, RowSetting set, SkillTable table, out string why, TargetClaims? claims = null)
    {
        why = "";
        if (set.Skill == 0) { why = "ยังไม่เลือกสกิล"; return null; }
        int have = st.Skills.GetValueOrDefault(set.Skill);
        if (have <= 0) { why = "ตัวละครนี้ไม่มีสกิลนี้"; return null; }
        int level = set.Level <= 0 ? have : Math.Min(set.Level, have);
        var info = table.Get(set.Skill)?.At(level);
        if (info is null || !info.IsUsable) { why = "ใช้สกิลนี้ไม่ได้ (ติดตัว)"; return null; }
        if (info.Kind == TargetKind.Self) return (level, CastTarget.Self);
        if (info.IsOffense)
        {
            // โจมตี / คำสาป: มอนในระยะสกิล (ไกลกว่านั้น client จะเดินเข้าไป: ไม่เอา), กระจายเป้ากับจออื่น (TargetClaims)
            var m = (claims ?? TargetClaims.None).Pick(st, MonstersInReach(st, AttackReach(info)));
            if (m is null) { why = "ข้าม: ไม่มีมอนในระยะ"; return null; }
            return (level, info.Kind == TargetKind.Ground ? CastTarget.OnCell(m.CellX, m.CellY) : CastTarget.OnActor(m.Id));
        }

        int actor = st.OwnId, cx = st.CellX, cy = st.CellY;
        if (set.Target != SelfTarget)
        {
            var u = st.Units.FirstOrDefault(x => x.Name == set.Target);
            if (u is null || st.Distance(u) > NearCells) { why = $"ข้าม: {set.Target} ไกล"; return null; }
            (actor, cx, cy) = (u.Id, u.CellX, u.CellY);
        }
        return (level, info.Kind == TargetKind.Ground ? CastTarget.OnCell(cx, cy) : CastTarget.OnActor(actor));
    }

    /// <summary>
    /// ระยะที่ยิงสกิลโจมตีได้โดยไม่เดิน = ระยะของสกิล (byte 0x28E, อย่างน้อย 1; ผู้ใช้ 2026-10-28: ไม่จำกัด 5 ช่อง).
    /// client ตรวจระยะแบบสี่เหลี่ยมเหมือน GameState.Distance: ในระยะ = ยิงเลย, เกิน = เดินเข้าไป
    /// </summary>
    internal static int AttackReach(SkillLevel info) => Math.Max(1, info.Range);

    /// <summary>มอนสเตอร์ในระยะ (ไม่สนว่าจอไหนเล็งอยู่)</summary>
    internal static List<Unit> MonstersInReach(GameState st, int reach) => [.. st.Monsters.Where(u => st.Distance(u) <= reach)];

    public void Dispose()
    {
        List<GameSession> list;
        lock (gate) { list = [.. games.Values]; games.Clear(); }
        foreach (var g in list) g.Dispose();
    }
}
