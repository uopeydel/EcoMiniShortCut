using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace EcoMiniShortCut;

/// <summary>ชนิดเป้าของสกิล (byte 0x28F ของ record; eco.exe FUN_009200F0)</summary>
enum TargetKind
{
    /// <summary>ติดตัว / ใช้ไม่ได้</summary>
    None = 0,
    /// <summary>ใช้กับตัวเอง กดแล้วได้ผลเลย</summary>
    Self = 1,
    /// <summary>เลือกเป้าตัวละคร</summary>
    Actor = 2,
    /// <summary>ตัวเอง / เป้าตามตั้งค่า (เลือกเป้าเหมือน 2)</summary>
    ActorOrSelf = 3,
    /// <summary>วางลงพื้น</summary>
    Ground = 4,
}

/// <summary>ข้อมูลสกิลหนึ่งเลเวล</summary>
sealed record SkillLevel(int Level, TargetKind Kind, int Range, int UseFlags, int Mp, int Sp, bool Active = true)
{
    /// <summary>บิตของ UseFlags: 0x40 = สกิลช่วย (ใช้กับฝ่ายเรา), 0x10 = สกิลโจมตี</summary>
    public const int FlagSupport = 0x40, FlagAttack = 0x10;
    public bool IsSupport => (UseFlags & FlagSupport) != 0;
    public bool IsAttack => (UseFlags & FlagAttack) != 0;

    /// <summary>
    /// สกิลบัฟ: ใช้ได้ (ไม่ใช่ติดตัว), ไม่ใช่สกิลโจมตี และ (ใช้กับตัวเองกดแล้วได้ผลเลย หรือเป็นสกิลช่วยที่เลือกเป้า / วางพื้น)
    /// </summary>
    public bool IsBuff => Active && !IsAttack && Kind != TargetKind.None && (Kind == TargetKind.Self || IsSupport);

    /// <summary>
    /// สกิลโจมตี / คำสาป (ผู้ใช้ 2026-10-26): ใช้ได้และมีธงโจมตี. คำสาป (Curse, Magic Sleep, Mystic Slow ...) มีธง 0x10 เหมือนสกิลตี
    /// </summary>
    public bool IsOffense => Active && IsAttack && Kind != TargetKind.None;

    /// <summary>เลือกในแถวได้: บัฟ หรือ โจมตี / คำสาป</summary>
    public bool IsUsable => IsBuff || IsOffense;
}

/// <summary>สกิลหนึ่งตัว (ทุกเลเวล)</summary>
sealed class SkillInfo(int id, string name)
{
    public int Id { get; } = id;
    /// <summary>ชื่อญี่ปุ่นจาก effect.ssp</summary>
    public string Name { get; } = name;
    /// <summary>ชื่ออังกฤษ (ถ้ามี)</summary>
    public string? English { get; set; }
    public SortedDictionary<int, SkillLevel> Levels { get; } = [];

    public string Display => English is { Length: > 0 } en && en != Name ? $"{Name} ({en})" : Name;

    /// <summary>ข้อมูลของเลเวลนี้ (ไม่มี = เลเวลใกล้ที่สุดที่ต่ำกว่า หรือเลเวลแรก)</summary>
    public SkillLevel? At(int level)
    {
        if (Levels.TryGetValue(level, out var l)) return l;
        SkillLevel? best = null;
        foreach (var (lv, info) in Levels) { if (lv <= level) best = info; else break; }
        return best ?? Levels.Values.FirstOrDefault();
    }
}

/// <summary>
/// ตารางสกิลจาก data/effect/effect.ssp ในโฟลเดอร์เกม: u32[0xC000] offset (0 = ไม่มี) แล้วตามด้วย record ละ 728 byte
/// (ทีละเลเวล): u16 เลขสกิล, ชื่อ UTF-16 ที่ byte 4-131, ใช้ได้ byte 0x284 (0 = ติดตัว), เลเวล byte 0x286, MP u16 0x288, SP u16 0x28A,
/// ระยะ byte 0x28E, ชนิดเป้า byte 0x28F, ธงการใช้ u16 0x29A (EcoTools docs/exe/SKILL_USE.md)
/// </summary>
sealed class SkillTable
{
    const int Slots = 0xC000, RecordSize = 728, NameEnd = 132;
    /// <summary>byte 0x284: 0 = สกิลติดตัว (หน้าต่างข้อมูลสกิล FUN_007DDC60 เขียน GAME_SKILL_INFO_PASSIVE)</summary>
    internal const int ActiveAt = 0x284;
    readonly Dictionary<int, SkillInfo> skills = [];

    public int Count => skills.Count;
    public SkillInfo? Get(int id) => skills.GetValueOrDefault(id);

    public static SkillTable Load(string file) => Parse(File.ReadAllBytes(file), EnglishNames());

    internal static SkillTable Parse(byte[] data, IReadOnlyDictionary<string, string>? english = null)
    {
        if (data.Length < Slots * 4) throw new InvalidDataException("effect.ssp: file shorter than the offset table");
        var t = new SkillTable();
        var seen = new HashSet<uint>();
        for (int i = 0; i < Slots; i++)
        {
            uint off = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i * 4));
            if (off < Slots * 4 || off + RecordSize > data.Length || !seen.Add(off)) continue;
            var rec = data.AsSpan((int)off, RecordSize);
            int id = BinaryPrimitives.ReadUInt16LittleEndian(rec);
            if (id == 0) continue;
            if (!t.skills.TryGetValue(id, out var info))
            {
                string name = Utf16(rec[4..NameEnd]);
                info = new SkillInfo(id, name);
                if (english is not null && english.TryGetValue(name, out var en)) info.English = en;
                t.skills[id] = info;
            }
            int level = rec[0x286];
            info.Levels[level] = new SkillLevel(level, (TargetKind)rec[0x28F], rec[0x28E], BinaryPrimitives.ReadUInt16LittleEndian(rec[0x29A..]),
                BinaryPrimitives.ReadUInt16LittleEndian(rec[0x288..]), BinaryPrimitives.ReadUInt16LittleEndian(rec[0x28A..]), rec[ActiveAt] != 0);
        }
        return t;
    }

    static string Utf16(ReadOnlySpan<byte> b)
    {
        var s = Encoding.Unicode.GetString(b);
        int z = s.IndexOf('\0');
        return z < 0 ? s : s[..z];
    }

    /// <summary>ชื่อญี่ปุ่น -> อังกฤษ ที่ฝังใน exe</summary>
    internal static Dictionary<string, string> EnglishNames()
    {
        var d = new Dictionary<string, string>();
        using var s = typeof(SkillTable).Assembly.GetManifestResourceStream("skill_names_en.json");
        if (s is null) return d;
        using var doc = JsonDocument.Parse(s);
        if (doc.RootElement.TryGetProperty("names", out var names))
            foreach (var p in names.EnumerateObject())
                if (p.Value.GetString() is { Length: > 0 } v) d[p.Name] = v;
        return d;
    }
}
