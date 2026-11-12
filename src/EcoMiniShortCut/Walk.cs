using System.Buffers.Binary;

namespace EcoMiniShortCut;

/// <summary>
/// ตารางช่องเดินได้ของแผนที่ (หน่วยความจำ eco.exe, EcoTools docs/exe/WALK.md; อ่านแบบเดียวกับ EcoCrawler ClientGrid):
/// object ตารางที่ 0x095AE7AC: กว้าง u16 +0x28, สูง +0x2A, record ละ 0x24 byte (+0x38 ต้น / +0x3C ท้าย, เรียง y * กว้าง + x),
/// mask 256 x 256 u32 ที่ +0x4C. เดินได้ = record +0x0D bit 2 (.map byte 14), +0x20 == 1 (0 = วัตถุวางทับ), mask bit 0 ว่าง.
/// เลข event 24 บิตที่ record +0 (.map byte 1-3) = วาป / ประตู / จุด event (ผู้ใช้ 2026-10-28: ไม่เข้าวาป):
/// ช่อง event และรอบ ๆ 1 ช่อง = ห้ามเดิน (เส้นเดินจริงของ client อาจเฉียดช่องข้างเส้น Bresenham)
/// </summary>
sealed class WalkGrid
{
    public const int RecordSize = 0x24, Avoid = 1;
    readonly bool[] open;

    public uint Map { get; }
    public int Width { get; }
    public int Height { get; }
    /// <summary>จำนวนช่อง event (วาป / ประตู)</summary>
    public int Events { get; }

    public WalkGrid(uint map, int width, int height, bool[] walkable, bool[] events)
    {
        (Map, Width, Height) = (map, width, height);
        open = (bool[])walkable.Clone();
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (!events[y * width + x]) continue;
                Events++;
                for (int dy = -Avoid; dy <= Avoid; dy++)
                    for (int dx = -Avoid; dx <= Avoid; dx++)
                        if (Inside(x + dx, y + dy)) open[(y + dy) * width + x + dx] = false;
            }
    }

    public bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
    public bool Walkable(int x, int y) => Inside(x, y) && open[y * Width + x];

    /// <summary>จาก record + mask ที่อ่านจากเกม</summary>
    public static WalkGrid FromMemory(uint map, int width, int height, ReadOnlySpan<byte> records, ReadOnlySpan<byte> mask)
    {
        var walk = new bool[width * height];
        var ev = new bool[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                var r = records.Slice(i * RecordSize, RecordSize);
                ev[i] = (BinaryPrimitives.ReadUInt32LittleEndian(r) & 0xFFFFFF) != 0;
                uint m = x < 256 && y < 256 ? BinaryPrimitives.ReadUInt32LittleEndian(mask[((x * 256 + y) * 4)..]) : 0;
                walk[i] = (BinaryPrimitives.ReadUInt32LittleEndian(r[0x0D..]) & 2) != 0 && r[0x20] == 1 && (m & 1) == 0;
            }
        return new WalkGrid(map, width, height, walk, ev);
    }

    /// <summary>อ่านจากเกม (null = อ่านไม่ได้ / ขนาดไม่สมเหตุสมผล)</summary>
    public static WalkGrid? Read(GameMemory m, uint map)
    {
        try
        {
            uint g = m.Va(Addr.Grid);
            var head = m.Read(g, 0x40);
            int w = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(0x28)), h = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(0x2A));
            uint begin = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(0x38)), end = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(0x3C));
            if (w <= 0 || h <= 0 || w > 512 || h > 512 || end < begin || (end - begin) / RecordSize != (uint)(w * h)) return null;
            var records = m.Read(begin, w * h * RecordSize);
            var mask = m.Read(g + 0x4C, 256 * 256 * 4);
            return FromMemory(map, w, h, records, mask);
        }
        catch (IOException) { return null; }
    }
}

/// <summary>หาทางเดิน: A* 8 ทิศ (ไม่ลอดมุม) แล้วแบ่งเป็นช่วงทางตรงที่ client เดินได้ทั้งเส้น</summary>
static class PathFinder
{
    static readonly (int X, int Y)[] Dirs = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    public static int Cells((int X, int Y) a, (int X, int Y) b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>
    /// ทางจาก start ไปช่องใดก็ได้ที่ goal(x, y) เป็นจริง (ช่องเริ่มเดินไม่ได้ก็ออกได้; null = ไม่มีทาง).
    /// heuristic ไปที่ toward (ช่องของมอน); ค้นไม่เกิน limit ช่อง
    /// </summary>
    public static List<(int X, int Y)>? Find(WalkGrid g, (int X, int Y) start, Func<int, int, bool> goal, (int X, int Y) toward, int limit = 40_000)
    {
        int w = g.Width;
        var cost = new Dictionary<int, int> { [start.Y * w + start.X] = 0 };
        var from = new Dictionary<int, int>();
        var open = new PriorityQueue<(int X, int Y), int>();
        open.Enqueue(start, 0);
        int seen = 0;
        while (open.TryDequeue(out var c, out _) && seen++ < limit)
        {
            int ci = c.Y * w + c.X;
            if (goal(c.X, c.Y))
            {
                var path = new List<(int X, int Y)> { c };
                while (from.TryGetValue(ci, out int p)) { ci = p; path.Add((p % w, p / w)); }
                path.Reverse();
                return path;
            }
            foreach (var (dx, dy) in Dirs)
            {
                int nx = c.X + dx, ny = c.Y + dy;
                if (!g.Walkable(nx, ny)) continue;
                if (dx != 0 && dy != 0 && (!g.Walkable(c.X + dx, c.Y) || !g.Walkable(c.X, c.Y + dy))) continue; // ไม่ลอดมุม
                int ni = ny * w + nx, nc = cost[ci] + (dx != 0 && dy != 0 ? 14 : 10);
                if (cost.TryGetValue(ni, out int old) && old <= nc) continue;
                cost[ni] = nc;
                from[ni] = ci;
                open.Enqueue((nx, ny), nc + 10 * Cells((nx, ny), toward));
            }
        }
        return null;
    }

    /// <summary>ทางตรงแบบ client (Bresenham ของ FUN_008F5610): ทุกช่องหลังช่องเริ่มต้องเดินได้</summary>
    public static bool Clear(WalkGrid g, (int X, int Y) a, (int X, int Y) b)
    {
        int sx = a.X < b.X ? 1 : -1, sy = a.Y < b.Y ? 1 : -1, dx = Math.Abs(b.X - a.X), dy = Math.Abs(b.Y - a.Y), x = a.X, y = a.Y;
        int n = Math.Max(dx, dy), err = dx < dy ? -dy : -dx;
        for (int k = 0; k <= n; k++)
        {
            if (k > 0 && !g.Walkable(x, y)) return false;
            if (dx < dy) { err += dx * 2; if (err >= 0) { x += sx; err -= dy * 2; } y += sy; }
            else { err += dy * 2; if (err >= 0) { y += sy; err -= dx * 2; } x += sx; }
        }
        return true;
    }

    /// <summary>ปลายช่วงแรกของทาง: จุดไกลสุดบนทางที่ทางตรงเดินได้และห่างไม่เกิน maxLeg ช่อง</summary>
    public static (int X, int Y) FirstLeg(WalkGrid g, List<(int X, int Y)> path, int maxLeg)
    {
        for (int j = path.Count - 1; j > 0; j--)
            if (Cells(path[0], path[j]) <= maxLeg && Clear(g, path[0], path[j])) return path[j];
        return path.Count > 1 ? path[1] : path[0];
    }
}

/// <summary>คำสั่งเดินที่ walker ต้องใช้ (แยกไว้ให้ test ใช้เกมปลอมได้)</summary>
interface IWalkClient
{
    GameState? ReadState();
    WalkGrid? ReadGrid(uint map);
    CastResult Walk(int x, int y);
    /// <summary>จำนวนครั้งที่ผู้เล่นคลิกซ้ายในหน้าต่างเกม (นับใน window procedure ของเรา)</summary>
    uint PlayerClicks();
}

/// <summary>
/// เดินหามอน (ผู้ใช้ 2026-10-28): ไม่มีมอนในระยะสกิล = เดินไปหามอนที่ใกล้สุด (หลายจอ = กระจายคนละตัวผ่าน TargetClaims) ด้วย A* บนตารางของเกม,
/// ไม่ข้ามแผนที่ / หลบช่องวาป. แบ่งเป็นช่วงละไม่เกิน Leg ช่อง; เดินไปแล้ว 7 ใน 10 ของช่วง (ReorderAt) = สั่งช่วงต่อทันที (หาทางใหม่จากที่ยืน).
/// ผู้เล่นคลิกเดินเอง (ClickKind: คลิกปุ่ม / หน้าต่างไม่นับ) = ปล่อยให้ผู้เล่นคุม จนตัวละครหยุดนิ่ง 1 วินาทีและไม่คลิกอีก 1 วินาที แล้วค่อยกลับมาคุม.
/// ต้องเรียก Tick ซ้ำ ๆ (~ทุก 100 ms) จาก thread คิวของเกมนั้น
/// </summary>
sealed class Walker(IWalkClient client, TargetClaims claims, IClock clock)
{
    public const int Leg = 10;
    public const double ReorderAt = 0.7;
    public const int YieldMs = 1000, StuckMs = 1500, GridRefreshMs = 5000;
    /// <summary>ดูผลของคลิกนานเท่านี้ / ขยับเท่านี้ช่องถึงตัดสิน / ทิศต่างจากทางของเราเกินนี้ = ผู้เล่นสั่งเดิน</summary>
    public const int ClickWatchMs = 600;
    public const double MoveCells = 0.3, ClickTurnDeg = 30;

    WalkGrid? grid;
    DateTime gridAt = DateTime.MinValue;
    uint clicks;
    bool clicksKnown;
    // คลิกที่ยังไม่รู้ว่าเป็นคลิกเดินไหม
    DateTime? clickAt;
    float clickX, clickZ;
    (int X, int Y) clickCell;
    (int X, int Y)? clickLeg;
    DateTime lastClick = DateTime.MinValue, stillSince = DateTime.MinValue;
    float lastX = float.NaN, lastZ = float.NaN;
    // ช่วงที่สั่งอยู่
    (int X, int Y)? legFrom, legTo;
    DateTime legAt;
    readonly Dictionary<int, DateTime> unreachable = [];

    public string Status { get; private set; } = "";
    /// <summary>กำลังเดินตามคำสั่งของเรา</summary>
    public bool Walking => legTo is not null;

    /// <summary>
    /// หนึ่งรอบ: reach = ระยะสกิลที่ต้องเข้าให้ถึง. คืน false = ไม่ต้องเดิน (มีมอนในระยะ / ไม่มีมอน / ผู้เล่นคุมอยู่ / ร่ายอยู่)
    /// </summary>
    public bool Tick(GameState st, int reach)
    {
        var now = clock.Now;
        uint c = client.PlayerClicks();
        if (clicksKnown && c != clicks) (clickAt, clickX, clickZ, clickCell, clickLeg) = (now, st.OwnX, st.OwnZ, (st.CellX, st.CellY), legTo);
        (clicks, clicksKnown) = (c, true);
        if (st.OwnX != lastX || st.OwnZ != lastZ) { stillSince = now; (lastX, lastZ) = (st.OwnX, st.OwnZ); }
        bool still = (now - stillSince).TotalMilliseconds >= YieldMs;
        if (clickAt is { } ca)
        {
            // คลิกแล้วดูว่าเป็นคลิกเดินไหม (ผู้ใช้ 2026-10-28: นับแค่คลิกเดิน): ระหว่างรอผลไม่สั่งช่วงใหม่ (ไม่ทับคำสั่งของผู้เล่น)
            switch (ClickKind(st, now - ca))
            {
                case true: lastClick = now; legTo = null; clickAt = null; break;   // คลิกเดิน = ผู้เล่นคุม (ทิ้งช่วงของเรา)
                case false: clickAt = null; break;                                 // คลิกปุ่ม / หน้าต่าง = ไม่สน
                default: Status = "ดูคลิกของผู้เล่น"; return legTo is not null;
            }
        }
        if (lastClick > DateTime.MinValue)
        {
            // ผู้เล่นคุม จนไม่คลิก 1 วินาที และตัวละครหยุดนิ่ง 1 วินาที (ถึงที่ผู้เล่นสั่งแล้ว)
            if ((now - lastClick).TotalMilliseconds < YieldMs || !still) { Status = "ผู้เล่นคุมอยู่"; return false; }
            lastClick = DateTime.MinValue;
        }
        if (st.Busy) return false;

        if (Engine.MonstersInReach(st, reach).Count > 0)
        {
            if (legTo is not null) { client.Walk(st.CellX, st.CellY); legTo = null; } // ถึงระยะแล้ว: หยุด
            Status = "";
            return false;
        }

        if (grid is null || grid.Map != st.Map || (now - gridAt).TotalMilliseconds >= GridRefreshMs)
        {
            grid = client.ReadGrid(st.Map);
            gridAt = now;
        }
        if (grid is null) { Status = "อ่านตารางแผนที่ไม่ได้"; return false; }
        var me = (st.CellX, st.CellY);
        // ตารางของแผนที่เก่ายังค้าง (EcoCrawler live 2026-10-25) = ช่องที่ยืนกับรอบ ๆ เดินไม่ได้ทั้งหมด: ไม่เดิน
        if (!Around(grid, me)) { Status = "ตารางแผนที่ไม่ตรงกับที่ยืน"; return false; }

        // ช่วงที่สั่งอยู่: ยังไม่ถึง 7 ใน 10 และยังเดินอยู่ = รอ
        if (legTo is { } to && legFrom is { } fr)
        {
            int len = Math.Max(1, PathFinder.Cells(fr, to));
            double done = (double)PathFinder.Cells(fr, me) / len;
            bool stuck = !still ? false : (now - legAt).TotalMilliseconds >= StuckMs;
            if (done < ReorderAt && me != to && !stuck) return true;
        }

        foreach (var k in unreachable.Where(k => now >= k.Value).Select(k => k.Key).ToList()) unreachable.Remove(k);
        var mobs = st.Monsters.Where(u => !unreachable.ContainsKey(u.Id)).OrderBy(st.Distance).ToList();
        if (mobs.Count == 0) { Status = st.Monsters.Count == 0 ? "ไม่เห็นมอน" : "ไปหามอนไม่ได้"; legTo = null; return false; }
        var target = claims.Pick(st, mobs, nearestFirst: true)!;
        var path = PathFinder.Find(grid, me, (x, y) => Math.Max(Math.Abs(x - target.CellX), Math.Abs(y - target.CellY)) <= reach, (target.CellX, target.CellY));
        if (path is null || path.Count < 2)
        {
            unreachable[target.Id] = now.AddSeconds(30);
            Status = $"ไปหา #{target.Id} ไม่ได้";
            legTo = null;
            return false;
        }
        var leg = PathFinder.FirstLeg(grid, path, Leg);
        var r = client.Walk(leg.X, leg.Y);
        if (!r.Ok) { Status = "เดินไม่ได้: " + r.Text; legTo = null; return false; }
        (legFrom, legTo, legAt) = (me, leg, now);
        Status = $"เดินไปหา #{target.Id} ({target.CellX},{target.CellY}) อีก {path.Count - 1} ก้าว";
        return true;
    }

    /// <summary>
    /// คลิกนั้นเป็นคลิกเดินไหม (null = ยังไม่รู้): window procedure รู้แค่ว่ามีคลิกซ้าย ไม่รู้ว่าโดนพื้นหรือโดนหน้าต่าง UI
    /// จึงดูผลหลังคลิกภายใน ClickWatchMs: ตัวละครขยับไปแล้ว MoveCells ช่อง ทั้งที่เราไม่ได้สั่งเดิน, หรือทิศที่ขยับห่างจากทิศไปช่วงของเรา
    /// เกิน ClickTurnDeg = ผู้เล่นสั่งเดิน (รวมคลิกมอน / NPC ที่ทำให้เดินเข้าไป); ไม่ขยับ หรือขยับตามทางของเรา = คลิก UI
    /// </summary>
    bool? ClickKind(GameState st, TimeSpan since)
    {
        // ตำแหน่ง 1/100 ช่อง; แกน z กลับด้านกับเลขช่อง y (Cells.FromPosition)
        double mx = (st.OwnX - clickX) / 100.0, my = -(st.OwnZ - clickZ) / 100.0;
        double moved = Math.Sqrt(mx * mx + my * my);
        if (moved < MoveCells) return since.TotalMilliseconds >= ClickWatchMs ? false : null;
        if (clickLeg is not { } to) return true;
        double lx = to.X - clickCell.X, ly = to.Y - clickCell.Y, len = Math.Sqrt(lx * lx + ly * ly);
        if (len < 0.5) return true; // ถึงปลายช่วงแล้วแต่ยังขยับ = ผู้เล่น
        double cos = (mx * lx + my * ly) / (moved * len);
        return cos < Math.Cos(ClickTurnDeg * Math.PI / 180);
    }

    /// <summary>ช่องที่ยืนหรือรอบ ๆ เดินได้ (ยืนบนช่องวาปพอดี = ช่องรอบ ๆ ก็ถูกปิด: ไม่เดิน)</summary>
    static bool Around(WalkGrid g, (int X, int Y) c)
    {
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
                if (g.Walkable(c.X + dx, c.Y + dy)) return true;
        return false;
    }

    /// <summary>ลืมช่วงที่สั่ง (เช่นปิดแถว)</summary>
    public void Reset() { legTo = legFrom = null; Status = ""; }
}
