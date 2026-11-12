using System.Buffers.Binary;
using System.Text;

namespace EcoMiniShortCut;

/// <summary>
/// ที่อยู่ข้อมูลใน eco.exe รุ่น neko935 (1.239.0.1; ที่อยู่แบบ Ghidra ImageBase 0x400000).
/// อ่านจาก Ghidra + ตรวจกับเกมที่รันอยู่ 3 ตัว 2026-10-25 (docs/MEMORY.md)
/// </summary>
static class Addr
{
    /// <summary>ตัวชี้ไปที่ "โลก" ของเกม (ECX ของ FUN_008E4530 หายูนิต / FUN_008E6370 เลขตัวเรา)</summary>
    public const uint World = 0x095A9C64;
    /// <summary>ตารางช่องของแผนที่ (+0x28 กว้าง u16, +0x2A สูง u16, +0x38 / +0x3C ช่วง record) ที่ FUN_0053BBF0 ใช้แปลงตำแหน่งเป็นช่อง</summary>
    public const uint Grid = 0x095AE7AC;
    public const uint MapId = 0x095ACC7C;
    /// <summary>u32 โหมดเล็งของเคอร์เซอร์: 0 ไม่เล็ง, 1 เล็งตัวละคร, 2 / 6 เล็งพื้น</summary>
    public const uint AimMode = 0x0960334C;
    /// <summary>u32 เดินเข้าระยะแล้วค่อยร่าย (3 / 4 = กำลังเดินไปร่าย)</summary>
    public const uint WalkCast = 0x09603348;
    /// <summary>security cookie ที่ต้นฟังก์ชันอ่าน (ใช้ตรวจ byte ต้นฟังก์ชัน)</summary>
    public const uint Cookie = 0x00CFE83C;

    // ---- ใน "โลก"
    /// <summary>std::map&lt;int, actor*&gt; ของผู้เล่น (ตัวเรา + ผู้เล่นอื่น)</summary>
    public const uint WorldPlayers = 0x14;
    /// <summary>std::map ของมอนสเตอร์</summary>
    public const uint WorldMonsters = 0x1C;
    /// <summary>std::map ของ NPC</summary>
    public const uint WorldNpcs = 0x24;
    /// <summary>std::map ของพาร์ทเนอร์ / สัตว์เลี้ยง</summary>
    public const uint WorldPartners = 0x2C;
    public const uint WorldOwnId = 0x34CC0, WorldOwnActor = 0x34CC4;

    // ---- ใน actor
    /// <summary>ตำแหน่ง float x, (สูง), z หน่วย 1/100 ช่องจากกลางแผนที่ (FUN_009309A0)</summary>
    public const uint ActorPos = 0x11824;
    /// <summary>ชื่อ UTF-16 (ผู้เล่น / พาร์ทเนอร์; มอนสเตอร์ไม่ใช่ที่นี่)</summary>
    public const uint ActorName = 0x118D4;
    /// <summary>u32 สถานะสกิล: 0 ว่าง, 1 เล็งอยู่, 2 ส่งแล้ว, 3 กำลังร่าย, 4 ร่ายต่อคิว (FUN_008BF1A0, FUN_009200F0)</summary>
    public const uint ActorSkillState = 0x123E4;
    /// <summary>
    /// u32 เวลาร่าย (ms) ที่เซิร์ฟตอบ 0x1389 สำเร็จ + u32 เวลาที่ร่ายไปแล้ว (แถบร่าย): FUN_008BF1A0 -> FUN_009011A0 ตั้งตอนร่ายผ่านเท่านั้น
    /// </summary>
    public const uint ActorCastMs = 0x124E8, ActorCastElapsed = 0x124EC;
    /// <summary>byte 1 = ใช้ได้ (FUN_008E4530 ตรวจก่อนคืน actor)</summary>
    public const uint ActorValid = 0x122C8;
    /// <summary>สกิลที่มี (FUN_0053D510 จาก 0x0226): 9 หมวด x 100 ช่อง; เลขสกิล u16 ที่ +0x12714 + หมวด*200, เลเวล byte ที่ +0x12E1C + หมวด*100</summary>
    public const uint SkillIds = 0x12714, SkillLevels = 0x12E1C;
    public const int SkillGroups = 9, SkillSlots = 100;
}

/// <summary>ผู้เล่น / พาร์ทเนอร์ที่เห็นรอบตัว</summary>
sealed record Unit(int Id, string Name, bool Partner, float X, float Z, int CellX, int CellY);

/// <summary>สิ่งที่อ่านได้จากเกมหนึ่งตัวในหนึ่งครั้ง</summary>
sealed class GameState
{
    public required int ProcessId { get; init; }
    public required string Name { get; init; }
    public required int OwnId { get; init; }
    public required uint Map { get; init; }
    public required int CellX { get; init; }
    public required int CellY { get; init; }
    /// <summary>ตำแหน่งจริงของตัวเรา (1/100 ช่อง; ไว้ดูว่าหยุดนิ่งหรือยัง)</summary>
    public float OwnX { get; init; }
    public float OwnZ { get; init; }
    /// <summary>สกิลที่เรียนแล้ว: เลขสกิล -> เลเวล</summary>
    public required Dictionary<int, int> Skills { get; init; }
    /// <summary>ผู้เล่น (ไม่รวมตัวเรา) + พาร์ทเนอร์ ที่เกมรู้จัก</summary>
    public required List<Unit> Units { get; init; }
    /// <summary>มอนสเตอร์ที่เกมรู้จัก (ชื่อ = "#เลข"; มอนสเตอร์ไม่มีชื่อที่ +0x118D4)</summary>
    public List<Unit> Monsters { get; init; } = [];
    /// <summary>สถานะสกิลของตัวเรา (0 = ว่าง)</summary>
    public required int SkillState { get; init; }
    public required int AimMode { get; init; }
    public required int WalkCast { get; init; }

    /// <summary>กำลังร่าย / เล็ง / เดินไปร่ายอยู่ = ไม่สั่งสกิลใหม่</summary>
    public bool Busy => SkillState != 0 || AimMode != 0 || WalkCast != 0;

    /// <summary>ระยะเป็นช่อง (สี่เหลี่ยม: ค่ามากของ |dx|, |dy| เหมือนที่ client ตรวจระยะสกิล)</summary>
    public int Distance(Unit u) => Math.Max(Math.Abs(u.CellX - CellX), Math.Abs(u.CellY - CellY));
}

/// <summary>สถานะการร่ายของตัวเรา (อ่านเร็ว ไว้ดูทุก ~20 ms)</summary>
readonly record struct CastState(int State, int Aim, int WalkCast, int CastMs, int CastElapsed)
{
    public bool Busy => State != 0 || Aim != 0 || WalkCast != 0;
}

/// <summary>อ่าน GameState จากหน่วยความจำ</summary>
static class GameReader
{
    /// <summary>สถานะการร่ายของตัวเรา (null = อ่านไม่ได้ / ออกจากเกม)</summary>
    public static CastState? ReadCast(GameMemory m)
    {
        try
        {
            uint world = m.U32(m.Va(Addr.World));
            if (world == 0) return null;
            uint own = m.U32(world + Addr.WorldOwnActor);
            if (own == 0) return null;
            var c = m.Read(own + Addr.ActorCastMs, 8);
            return new CastState((int)m.U32(own + Addr.ActorSkillState), (int)m.U32(m.Va(Addr.AimMode)), (int)m.U32(m.Va(Addr.WalkCast)),
                BitConverter.ToInt32(c, 0), BitConverter.ToInt32(c, 4));
        }
        catch (IOException) { return null; }
    }

    /// <summary>อ่านสถานะ (null = ยังไม่เข้าเกม / หน้าล็อกอิน / ข้อมูลไม่สมเหตุสมผล)</summary>
    public static GameState? Read(GameMemory m)
    {
        try
        {
            uint world = m.U32(m.Va(Addr.World));
            if (world == 0) return null;
            int ownId = (int)m.U32(world + Addr.WorldOwnId);
            uint own = m.U32(world + Addr.WorldOwnActor);
            if (ownId <= 0 || own == 0) return null;
            var players = MapEntries(m, world + Addr.WorldPlayers, 2000);
            // ตัวเราต้องอยู่ในรายการผู้เล่นด้วย actor เดียวกัน (ตรวจว่าที่อยู่ยังถูกรุ่น)
            if (!players.Any(p => p.Id == ownId && p.Actor == own)) return null;
            if (m.Read(own + Addr.ActorValid, 1)[0] != 1) return null;
            string name = ReadName(m, own);
            if (name.Length == 0) return null;
            var (gw, gh) = GridSize(m);
            var (ox, oz) = ReadPos(m, own);
            var (cx, cy) = Cells.FromPosition(ox, oz, gw, gh);

            var units = new List<Unit>();
            foreach (var (id, actor) in players)
                if (id != ownId && TryUnit(m, id, actor, false, gw, gh) is { } u) units.Add(u);
            foreach (var (id, actor) in MapEntries(m, world + Addr.WorldPartners, 2000))
                if (TryUnit(m, id, actor, true, gw, gh) is { } u) units.Add(u);
            var monsters = new List<Unit>();
            foreach (var (id, actor) in MapEntries(m, world + Addr.WorldMonsters, 2000))
                if (TryMonster(m, id, actor, gw, gh) is { } u) monsters.Add(u);

            return new GameState
            {
                ProcessId = m.ProcessId, Name = name, OwnId = ownId, Map = m.U32(m.Va(Addr.MapId)), CellX = cx, CellY = cy, OwnX = ox, OwnZ = oz,
                Skills = ReadSkills(m, own), Units = units, Monsters = monsters,
                SkillState = (int)m.U32(own + Addr.ActorSkillState), AimMode = (int)m.U32(m.Va(Addr.AimMode)), WalkCast = (int)m.U32(m.Va(Addr.WalkCast)),
            };
        }
        catch (IOException) { return null; }
    }

    static Unit? TryUnit(GameMemory m, int id, uint actor, bool partner, int gw, int gh)
    {
        if (actor == 0 || m.Read(actor + Addr.ActorValid, 1)[0] != 1) return null;
        string name = ReadName(m, actor);
        if (name.Length == 0) return null;
        var (x, z) = ReadPos(m, actor);
        var (cx, cy) = Cells.FromPosition(x, z, gw, gh);
        return new Unit(id, name, partner, x, z, cx, cy);
    }

    static Unit? TryMonster(GameMemory m, int id, uint actor, int gw, int gh)
    {
        if (id <= 0 || actor == 0 || m.Read(actor + Addr.ActorValid, 1)[0] != 1) return null;
        var (x, z) = ReadPos(m, actor);
        var (cx, cy) = Cells.FromPosition(x, z, gw, gh);
        return new Unit(id, $"#{id}", false, x, z, cx, cy);
    }

    static (float X, float Z) ReadPos(GameMemory m, uint actor)
    {
        var b = m.Read(actor + Addr.ActorPos, 12);
        return (BitConverter.ToSingle(b, 0), BitConverter.ToSingle(b, 8));
    }

    /// <summary>
    /// ชื่อ = std::wstring ของ MSVC (24 byte: ข้อความ 8 ตัวในตัว หรือตัวชี้ถ้าความจุ &gt; 7, ความยาว u32 +0x10, ความจุ u32 +0x14;
    /// live 2026-10-26: ชื่อ 9 ตัว = ตัวชี้, ชื่อสั้นที่เคยยาว = ตัวชี้ด้วย). มีตัวอักษรแปลก = ไม่ใช่ชื่อ (คืน "")
    /// </summary>
    internal static string ReadName(GameMemory m, uint actor)
    {
        var head = m.Read(actor + Addr.ActorName, 24);
        return WString(head, (ptr, n) => m.Read(ptr, n));
    }

    internal static string WString(ReadOnlySpan<byte> head, Func<uint, int, byte[]> read)
    {
        int len = BinaryPrimitives.ReadInt32LittleEndian(head[0x10..]), cap = BinaryPrimitives.ReadInt32LittleEndian(head[0x14..]);
        if (len <= 0 || len > 32 || cap < len) return "";
        var text = cap <= 7 ? head[..(len * 2)].ToArray() : read(BinaryPrimitives.ReadUInt32LittleEndian(head), len * 2);
        return CleanName(text);
    }

    internal static string CleanName(ReadOnlySpan<byte> b)
    {
        var s = Encoding.Unicode.GetString(b);
        foreach (char c in s)
            if (char.IsControl(c) || char.IsSurrogate(c) || c == '�') return "";
        return s;
    }

    static (int W, int H) GridSize(GameMemory m)
    {
        var head = m.Read(m.Va(Addr.Grid), 0x40);
        return (BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(0x28)), BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(0x2A)));
    }

    /// <summary>สกิลที่เรียนแล้ว (เลเวล &gt; 0) จากทุกหมวด</summary>
    static Dictionary<int, int> ReadSkills(GameMemory m, uint own)
    {
        var ids = m.Read(own + Addr.SkillIds, Addr.SkillGroups * Addr.SkillSlots * 2);
        var levels = m.Read(own + Addr.SkillLevels, Addr.SkillGroups * Addr.SkillSlots);
        return ParseSkills(ids, levels);
    }

    internal static Dictionary<int, int> ParseSkills(ReadOnlySpan<byte> ids, ReadOnlySpan<byte> levels)
    {
        var d = new Dictionary<int, int>();
        for (int g = 0; g < Addr.SkillGroups; g++)
            for (int i = 0; i < Addr.SkillSlots; i++)
            {
                int id = BinaryPrimitives.ReadUInt16LittleEndian(ids[((g * Addr.SkillSlots + i) * 2)..]);
                int lv = levels[g * Addr.SkillSlots + i];
                if (id != 0 && lv > 0) d[id] = Math.Max(d.GetValueOrDefault(id), lv);
            }
        return d;
    }

    /// <summary>
    /// รายการใน std::map&lt;int, T*&gt; ของ MSVC (หัว: ตัวชี้ head, ขนาด; node: [0] ซ้าย, [1] พ่อ, [2] ขวา, +0xD isnil, [4] key, [5] ค่า)
    /// </summary>
    static List<(int Id, uint Actor)> MapEntries(GameMemory m, uint map, int limit)
    {
        var list = new List<(int, uint)>();
        uint head = m.U32(map), size = m.U32(map + 4);
        if (head == 0 || size == 0 || size > limit) return list;
        var stack = new Stack<uint>();
        stack.Push(m.U32(head + 4)); // root
        int visits = 0;
        while (stack.Count > 0 && visits++ < limit * 2)
        {
            uint n = stack.Pop();
            var nd = m.Read(n, 24);
            if (nd[0xD] != 0) continue;
            list.Add((BitConverter.ToInt32(nd, 16), BitConverter.ToUInt32(nd, 20)));
            stack.Push(BitConverter.ToUInt32(nd, 0));
            stack.Push(BitConverter.ToUInt32(nd, 8));
        }
        return list;
    }
}

/// <summary>แปลงตำแหน่งเป็นช่อง (สูตรเดียวกับ eco.exe FUN_0053BBF0)</summary>
static class Cells
{
    public static (int X, int Y) FromPosition(float x, float z, int width, int height)
    {
        if (width <= 0 || height <= 0) return (0, 0);
        int cx = (int)((width * 100 * 0.5f + (int)(x * 100f) * 0.01f) * 0.01f);
        int cy = (int)((height * 100 * 0.5f - (int)(z * 100f) * 0.01f) * 0.01f);
        return (cx, cy);
    }
}
