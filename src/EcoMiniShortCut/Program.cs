using System.Text;

namespace EcoMiniShortCut;

/// <summary>
/// EcoMiniShortCut: บัฟอัตโนมัติ (ไม่มีโหมดเดิน / เคลื่อนไหว) แทนการใช้ d3d8.dll.
/// วาง exe ไว้ในโฟลเดอร์เดียวกับ eco.exe เท่านั้น. คำสั่งทดสอบ (ต่อ console): --dump = สรุปเกมที่เจอ, --cast "ตัวละคร" สกิล [เลเวล] [เป้า] = ใช้หนึ่งครั้ง
/// </summary>
static class Program
{
    const string Title = "EcoMiniShortCut";

    [STAThread]
    static int Main(string[] args)
    {
        string folder = AppContext.BaseDirectory;
        // --game <โฟลเดอร์> ไว้ทดสอบจากที่อื่นเท่านั้น (ใช้จริง = วาง exe ในโฟลเดอร์เกม)
        int gi = Array.IndexOf(args, "--game");
        if (gi >= 0 && gi + 1 < args.Length) { folder = args[gi + 1]; args = [.. args[..gi], .. args[(gi + 2)..]]; }
        bool cli = args.Length > 0;
        if (cli)
        {
            Native.AttachConsole(-1);
            Console.OutputEncoding = Encoding.UTF8;
            Console.WriteLine();
        }
        string ssp = Path.Combine(folder, "data", "effect", "effect.ssp");
        if (!File.Exists(Path.Combine(folder, "eco.exe")) || !File.Exists(ssp))
            return Fail(cli, "ต้องวาง EcoMiniShortCut.exe ไว้ในโฟลเดอร์เดียวกับ eco.exe (มี data\\effect\\effect.ssp) เท่านั้น\n\nโฟลเดอร์ตอนนี้: " + folder);

        SkillTable skills;
        try { skills = SkillTable.Load(ssp); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return Fail(cli, "อ่าน effect.ssp ไม่ได้: " + e.Message); }

        using var engine = new Engine(folder, skills, Path.Combine(AppContext.BaseDirectory, "EcoMiniShortCut.json"));
        if (cli) return Cli(args, engine);

        // เปิดได้ตัวเดียวต่อโฟลเดอร์เกม (สองตัว = บัฟซ้ำ)
        Native.CreateMutex(0, true, "EcoMiniShortCut-" + (uint)StringComparer.OrdinalIgnoreCase.GetHashCode(Path.GetFullPath(folder)));
        if (Native.GetLastError() == 183 /* ERROR_ALREADY_EXISTS */) return Fail(false, "EcoMiniShortCut เปิดอยู่แล้ว");
        return new MainWindow(engine).Run();
    }

    static int Fail(bool cli, string text)
    {
        if (cli) Console.WriteLine(text);
        else Native.MessageBox(0, text, Title, 0x10);
        return 1;
    }

    static int Cli(string[] args, Engine engine)
    {
        engine.Scan();
        var online = engine.Online();
        switch (args[0])
        {
            case "--dump":
                Console.WriteLine($"skills in effect.ssp: {engine.Skills.Count}, games online: {online.Count}");
                foreach (var st in online)
                {
                    Console.WriteLine($"== {st.Name} (pid {st.ProcessId}) map {st.Map} cell {st.CellX},{st.CellY} state {st.SkillState} aim {st.AimMode} walk-cast {st.WalkCast}{(st.Busy ? " BUSY" : "")}");
                    foreach (var (id, lv) in st.Skills.OrderBy(k => k.Key))
                    {
                        var info = engine.Skills.Get(id);
                        var l = info?.At(lv);
                        if (l is { IsUsable: true }) Console.WriteLine($"  {(l.IsOffense ? "attack" : "buff")} {id} {info!.Display} Lv{lv} kind {l.Kind} range {l.Range} flags 0x{l.UseFlags:X}");
                    }
                    foreach (var u in st.Units.OrderBy(u => st.Distance(u)))
                        Console.WriteLine($"  unit {u.Id} {u.Name}{(u.Partner ? " [partner]" : "")} cell {u.CellX},{u.CellY} dist {st.Distance(u)}");
                    foreach (var u in st.Monsters.OrderBy(u => st.Distance(u)).Take(20))
                        Console.WriteLine($"  monster {u.Id} cell {u.CellX},{u.CellY} dist {st.Distance(u)}");
                }
                return 0;
            case "--grid" when args.Length >= 2:
            {
                // อ่านอย่างเดียว: ตารางเดินได้ + ทางไปหามอนตัวใกล้สุด (ไม่สั่งเดิน)
                var st = engine.Find(args[1]);
                if (st is null) { Console.WriteLine($"not online: {args[1]}"); return 1; }
                var g = WalkGrid.Read(engine.Session(st.ProcessId)!.Memory, st.Map);
                if (g is null) { Console.WriteLine("grid: cannot read"); return 1; }
                int open = 0;
                for (int y = 0; y < g.Height; y++) for (int x = 0; x < g.Width; x++) if (g.Walkable(x, y)) open++;
                Console.WriteLine($"map {st.Map} grid {g.Width}x{g.Height}, walkable (after warp avoid) {open}, event cells {g.Events}, me {st.CellX},{st.CellY} walkable {g.Walkable(st.CellX, st.CellY)}");
                foreach (var mob in st.Monsters.OrderBy(st.Distance).Take(5))
                {
                    var path = PathFinder.Find(g, (st.CellX, st.CellY), (x, y) => Math.Max(Math.Abs(x - mob.CellX), Math.Abs(y - mob.CellY)) <= 1, (mob.CellX, mob.CellY));
                    Console.WriteLine($"  monster {mob.Id} cell {mob.CellX},{mob.CellY} dist {st.Distance(mob)}: " +
                        (path is null ? "no path" : $"{path.Count - 1} steps, first leg {PathFinder.FirstLeg(g, path, Walker.Leg)}"));
                }
                for (int y = 0; y < g.Height && g.Width <= 64; y++)
                {
                    var line = new StringBuilder();
                    for (int x = 0; x < g.Width; x++)
                        line.Append(x == st.CellX && y == st.CellY ? '@' : st.Monsters.Any(u => u.CellX == x && u.CellY == y) ? 'm' : g.Walkable(x, y) ? '.' : '#');
                    Console.WriteLine("  " + line);
                }
                return 0;
            }
            case "--cast" when args.Length >= 3:
            {
                var st = engine.Find(args[1]);
                if (st is null) { Console.WriteLine($"not online: {args[1]}"); return 1; }
                var set = new RowSetting { Character = args[1], Skill = int.Parse(args[2]), Level = args.Length > 3 ? int.Parse(args[3]) : 0, Target = args.Length > 4 ? args[4] : Engine.SelfTarget, On = true };
                var plan = Engine.Plan(st, set, engine.Skills, out string why);
                if (plan is null) { Console.WriteLine("skip: " + why); return 1; }
                var s = engine.Session(st.ProcessId)!;
                var before = s.ReadCast();
                Console.WriteLine($"before: {before}");
                var res = s.Cast(set.Skill, plan.Value.Level, plan.Value.Target);
                Console.WriteLine($"cast {set.Skill} Lv{plan.Value.Level} {plan.Value.Target}: {(res.Ok ? "ok" : res.Text)}");
                // timeline ของสถานะหลังสั่ง (ทุก ~15 ms, 6 วินาที): พิมพ์เฉพาะตอนค่าเปลี่ยน + ผลที่ CastJudge ตัดสิน
                var t0 = System.Diagnostics.Stopwatch.StartNew();
                CastState? last = null;
                var judge = before is { } b ? new CastJudge(b) : null;
                var verdict = CastOutcome.Pending;
                while (t0.ElapsedMilliseconds < 6000)
                {
                    var c = s.ReadCast();
                    if (c is { } cv && judge is not null && verdict == CastOutcome.Pending)
                    {
                        verdict = judge.Feed(cv, t0.ElapsedMilliseconds);
                        if (verdict != CastOutcome.Pending) Console.WriteLine($"  {t0.ElapsedMilliseconds,5} ms: judge {verdict}");
                    }
                    if (c != last && (c is null || last is null || c.Value with { CastElapsed = 0 } != last.Value with { CastElapsed = 0 }))
                    {
                        Console.WriteLine($"  {t0.ElapsedMilliseconds,5} ms: {c}");
                        last = c;
                    }
                    Thread.Sleep(15);
                }
                return res.Ok ? 0 : 1;
            }
            default:
                Console.WriteLine("usage: EcoMiniShortCut [--dump | --cast \"character\" skill [level] [target]] [--game folder]");
                return 1;
        }
    }
}
