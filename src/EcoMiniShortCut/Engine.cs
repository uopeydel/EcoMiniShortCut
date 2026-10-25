using System.Text.Json;
using System.Text.Json.Serialization;

namespace EcoMiniShortCut;

/// <summary>แถวบัฟหนึ่งแถว (บันทึกลงไฟล์)</summary>
sealed class RowSetting
{
    /// <summary>ชื่อตัวละครที่กดสกิล</summary>
    public string Character { get; set; } = "";
    public int Skill { get; set; }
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

/// <summary>เกมที่เปิดอยู่หนึ่งตัว</summary>
sealed class GameSession(GameMemory memory) : IDisposable
{
    public GameMemory Memory { get; } = memory;
    public GameState? State { get; set; }
    GameHook? hook;
    string? hookError;

    /// <summary>ช่องสั่งงาน (ติดตั้งครั้งแรกที่ใช้; ไม่ได้ = null + เหตุผล)</summary>
    public GameHook? Hook(out string why)
    {
        why = hookError ?? "";
        if (hook is not null || hookError is not null) return hook;
        hook = GameHook.Attach(Memory, out why);
        if (hook is null) hookError = why;
        return hook;
    }

    public void Dispose() => Memory.Dispose();
}

/// <summary>
/// ตัวทำงาน: หาเกมที่เปิดอยู่ (ทุก 3 วินาที), อ่านตัวละคร / สกิล / ยูนิตรอบตัว, และใช้บัฟตามแถวที่ตั้งไว้.
/// กฎ (ผู้ใช้ 2026-10-25): เป้าต้องอยู่ในระยะ 5 ช่อง ไม่งั้นข้าม; ถึงเวลาแล้วตัวละครกำลังร่าย / เล็งอยู่ = ข้ามรอบนั้น (ถือว่าเวลาชนกัน)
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
    Thread? worker;
    volatile bool stop;

    public SkillTable Skills { get; }

    public sealed class RowState(RowSetting setting)
    {
        public RowSetting Setting { get; } = setting;
        public DateTime Next { get; set; } = DateTime.MinValue;
        public string Status { get; set; } = "";
    }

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
    public void AddRow() { lock (gate) rows.Add(new RowState(new RowSetting())); Save(); }
    public void RemoveRow(int i) { lock (gate) if (i >= 0 && i < rows.Count) rows.RemoveAt(i); Save(); }

    /// <summary>แก้แถว (เปลี่ยนค่าแล้วนับเวลาใหม่: เปิดแถว = ใช้ทันทีรอบถัดไป)</summary>
    public void Change(int i, Action<RowSetting> edit)
    {
        lock (gate)
        {
            if (i < 0 || i >= rows.Count) return;
            bool wasOn = rows[i].Setting.On;
            edit(rows[i].Setting);
            if (rows[i].Setting.On && !wasOn) rows[i].Next = DateTime.MinValue;
            if (!rows[i].Setting.On) rows[i].Status = "";
        }
        Save();
    }

    // ---------------------------------------------------------------- games

    /// <summary>ตัวละครที่ออนอยู่ (ชื่อ -> สถานะล่าสุด)</summary>
    public List<GameState> Online()
    {
        lock (gate) return [.. games.Values.Select(g => g.State).OfType<GameState>().OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public GameSession? Session(int pid) { lock (gate) return games.GetValueOrDefault(pid); }

    /// <summary>อ่านสถานะของเกมนี้ใหม่ทันที</summary>
    public GameState? ReadAgain(int pid)
    {
        var s = Session(pid);
        if (s is null) return null;
        var st = GameReader.Read(s.Memory);
        lock (gate) s.State = st;
        return st;
    }

    public GameState? Find(string name)
    {
        lock (gate) return games.Values.Select(g => g.State).OfType<GameState>().FirstOrDefault(s => s.Name == name);
    }

    /// <summary>หา eco.exe ในโฟลเดอร์เดียวกับโปรแกรมนี้ แล้วอ่านสถานะใหม่ (เกมปิด = หายจากรายการ; เปลี่ยนตัวละคร = ชื่อใหม่)</summary>
    public void Scan()
    {
        var alive = new HashSet<int>();
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("eco"))
        {
            using (p) alive.Add(p.Id);
        }
        List<(int Pid, GameSession? S)> todo;
        lock (gate)
        {
            foreach (var pid in games.Keys.Where(k => !alive.Contains(k)).ToList()) { games[pid].Dispose(); games.Remove(pid); }
            todo = [.. alive.Select(pid => (pid, games.GetValueOrDefault(pid)))];
        }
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
                lock (gate) games[pid] = s;
            }
            var st = GameReader.Read(s.Memory);
            lock (gate) s.State = st;
        }
    }

    // ---------------------------------------------------------------- worker

    public void Start()
    {
        worker = new Thread(Loop) { IsBackground = true, Name = "buff" };
        worker.Start();
    }

    void Loop()
    {
        while (!stop)
        {
            Thread.Sleep(200);
            List<RowState> due;
            var now = DateTime.Now;
            lock (gate) due = [.. rows.Where(r => r.Setting.On && r.Next <= now)];
            foreach (var r in due)
            {
                if (stop) return;
                RunRow(r);
            }
        }
    }

    /// <summary>ทำหนึ่งแถวที่ถึงเวลา (ผลอยู่ใน Status; ทั้งทำได้และข้าม = นับเวลาใหม่)</summary>
    void RunRow(RowState r)
    {
        var set = r.Setting;
        int secs = Math.Max(1, set.Seconds);
        r.Next = DateTime.Now.AddSeconds(secs);
        GameSession? s;
        lock (gate) s = games.Values.FirstOrDefault(g => g.State?.Name == set.Character);
        if (s is null) { r.Status = "ออฟไลน์"; return; }
        // อ่านสถานะใหม่ตอนจะร่าย (ตำแหน่ง / กำลังร่าย ล่าสุด)
        var st = GameReader.Read(s.Memory);
        lock (gate) s.State = st;
        if (st is null || st.Name != set.Character) { r.Status = "ออฟไลน์"; return; }
        var plan = Plan(st, set, Skills, out string why);
        if (plan is null) { r.Status = why; return; }
        var hook = s.Hook(out string hookWhy);
        if (hook is null) { r.Status = hookWhy; return; }
        var res = hook.Cast(set.Skill, plan.Value.Level, plan.Value.Target);
        r.Status = res.Ok ? $"ใช้แล้ว {DateTime.Now:HH:mm:ss}" : res.Text;
    }

    /// <summary>
    /// ตัดสินว่าจะร่ายอย่างไร (null = ข้าม, เหตุผลใน why): ต้องว่าง, มีสกิล, เป็นบัฟ, เป้าอยู่ใน 5 ช่อง.
    /// เลือกเป้า = ใส่ยูนิต; วางพื้น = ช่องที่ยูนิตยืน; ใช้กับตัวเอง = กดเลย
    /// </summary>
    internal static (int Level, CastTarget Target)? Plan(GameState st, RowSetting set, SkillTable table, out string why)
    {
        why = "";
        if (st.Busy) { why = $"ข้าม: กำลังร่าย / เล็งอยู่ {DateTime.Now:HH:mm:ss}"; return null; }
        if (set.Skill == 0) { why = "ยังไม่เลือกสกิล"; return null; }
        int have = st.Skills.GetValueOrDefault(set.Skill);
        if (have <= 0) { why = "ตัวละครนี้ไม่มีสกิลนี้"; return null; }
        int level = set.Level <= 0 ? have : Math.Min(set.Level, have);
        var info = table.Get(set.Skill)?.At(level);
        if (info is null || !info.IsBuff) { why = "ไม่ใช่สกิลบัฟ"; return null; }
        if (info.Kind == TargetKind.Self) return (level, CastTarget.Self);

        int actor = st.OwnId, cx = st.CellX, cy = st.CellY;
        if (set.Target != SelfTarget)
        {
            var u = st.Units.FirstOrDefault(x => x.Name == set.Target);
            if (u is null || st.Distance(u) > NearCells) { why = $"ข้าม: {set.Target} ไม่อยู่ใกล้ {DateTime.Now:HH:mm:ss}"; return null; }
            (actor, cx, cy) = (u.Id, u.CellX, u.CellY);
        }
        return (level, info.Kind == TargetKind.Ground ? CastTarget.OnCell(cx, cy) : CastTarget.OnActor(actor));
    }

    public void Dispose()
    {
        stop = true;
        worker?.Join(3000);
        lock (gate) { foreach (var g in games.Values) g.Dispose(); games.Clear(); }
    }
}
