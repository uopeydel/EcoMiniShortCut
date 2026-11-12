using System.Buffers.Binary;
using System.Text;

namespace EcoMiniShortCut;

/// <summary>ฟังก์ชันของ eco.exe ที่เรียก (cdecl, ที่อยู่แบบ Ghidra; EcoTools docs/exe/SKILL_COMMAND.md, ชุดเดียวกับ d3d8.dll)</summary>
static class GameFunc
{
    /// <summary>FUN_009200F0(skill, level): กดสกิล (ตัวเอง = ส่งเลย; เลือกเป้า / พื้น = เข้าโหมดเล็ง)</summary>
    public const uint Skill = 0x009200F0;
    /// <summary>FUN_0091A390(actor): เลือกตัวละครเป็นเป้าของสกิลที่กด (ไกล = client เดินเข้าระยะเอง)</summary>
    public const uint SkillActor = 0x0091A390;
    /// <summary>FUN_0091A0B0(x, y): เลือกช่องพื้นของสกิลที่กด</summary>
    public const uint SkillCell = 0x0091A0B0;
    /// <summary>FUN_00915440(): ยกเลิกโหมดเล็ง (ทางคลิกขวาของ client)</summary>
    public const uint AimCancel = 0x00915440;
    /// <summary>FUN_0091F230(x, y, 0, 1, 0): เดินไปช่อง (เส้นตรง; client ไม่หาทางอ้อมเอง: docs/exe/WALK.md, d3d8.dll คำสั่ง walk)</summary>
    public const uint Walk = 0x0091F230;

    /// <summary>byte ต้นฟังก์ชันที่คาด (ตรวจก่อนเรียก: eco.exe คนละรุ่น = ไม่เรียก กันเกมพัง); cookie / world = ที่อยู่ที่ย้ายตาม ASLR</summary>
    public static (uint Func, byte[] Bytes, int RefAt, uint Ref)[] Checks =>
    [
        (Skill, [0x55, 0x8B, 0xEC, 0x81, 0xEC, 0xDC, 0x02, 0x00, 0x00, 0xA1], 10, Addr.Cookie),
        (SkillActor, [0x55, 0x8B, 0xEC, 0x81, 0xEC, 0x00, 0x03, 0x00, 0x00, 0xA1], 10, Addr.Cookie),
        (SkillCell, [0x55, 0x8B, 0xEC, 0x81, 0xEC, 0xF8, 0x02, 0x00, 0x00, 0xA1], 10, Addr.Cookie),
        (AimCancel, [0x8B, 0x0D, 0, 0, 0, 0, 0xE8, 0x15, 0x0F, 0xFD, 0xFF, 0x85, 0xC0], 2, Addr.World),
        (Walk, [0x55, 0x8B, 0xEC, 0x83, 0xEC, 0x74, 0xA1], 7, Addr.Cookie),
    ];
}

/// <summary>เป้าของการร่ายหนึ่งครั้ง</summary>
readonly record struct CastTarget(TargetKind Kind, int Actor, int CellX, int CellY)
{
    public static CastTarget Self => new(TargetKind.Self, 0, 0, 0);
    public static CastTarget OnActor(int actor) => new(TargetKind.Actor, actor, 0, 0);
    public static CastTarget OnCell(int x, int y) => new(TargetKind.Ground, 0, x, y);
}

/// <summary>
/// โค้ดเครื่อง x86 ที่วางใน eco.exe (ทดสอบได้โดยไม่ต้องมีเกม).
/// บล็อกหนึ่งหน้า (4 KB): 0x000 window procedure ใหม่, 0x080 ตัวติดตั้ง, 0x0C0 ตัวถาม, 0x100 คำสั่ง (เขียนใหม่ทุกครั้ง),
/// 0x200 ข้อมูล (procedure เดิม, โหมดเล็งหลังเรียก, จำนวนคลิกซ้ายของผู้เล่น), 0xF00 ป้าย "EMSC"
/// </summary>
static class Stub
{
    public const uint WndProcAt = 0x000, InstallAt = 0x080, QueryAt = 0x0C0, ThunkAt = 0x100, OrigAt = 0x200, AimAfterAt = 0x204, ClicksAt = 0x208, SignAt = 0xF00;
    public const uint BlockSize = 0x1000;
    /// <summary>ข้อความ (WM_APP + ...) ที่ให้เกมทำคำสั่งที่ 0x100</summary>
    public const uint Message = 0xBE51;
    public const uint WmLButtonDown = 0x0201;
    /// <summary>"EMSC" + รุ่นของโค้ด (เปลี่ยนรูปแบบบล็อก = เพิ่มเลข; 2 = นับคลิกซ้าย 2026-10-28)</summary>
    public const uint Sign = 0x4353_4D45, Version = 2;

    sealed class Asm
    {
        readonly List<byte> b = [];
        public Asm Op(params byte[] x) { b.AddRange(x); return this; }
        public Asm U32(uint v) { b.Add((byte)v); b.Add((byte)(v >> 8)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 24)); return this; }
        public Asm Push(uint v) => Op(0x68).U32(v);                  // push imm32
        public Asm Call(uint f) => Op(0xB8).U32(f).Op(0xFF, 0xD0);   // mov eax, f; call eax
        public Asm Pop(byte n) => Op(0x83, 0xC4, n);                 // add esp, n
        public byte[] Bytes => [.. b];
    }

    /// <summary>
    /// window procedure ใหม่ (stdcall 4 อาร์กิวเมนต์): msg == Message = เรียกคำสั่งที่ 0x100 คืน eax; อื่น ๆ ส่งต่อให้ procedure เดิม.
    /// WM_LBUTTONDOWN (ผู้เล่นคลิกในเกม เช่นสั่งเดิน) = นับที่ 0x208 ก่อนส่งต่อ: walker ปล่อยให้ผู้เล่นคุม
    /// </summary>
    public static byte[] WndProc(uint block, uint callWindowProc) => new Asm()
        .Op(0x55, 0x8B, 0xEC)                                   // push ebp; mov ebp, esp
        .Op(0x81, 0x7D, 0x0C).U32(Message)                      // cmp [ebp+0C], Message
        .Op(0x75, 0x0B)                                         // jne passthru
        .Call(block + ThunkAt)                                  // คำสั่ง
        .Op(0x5D, 0xC2, 0x10, 0x00)                             // pop ebp; ret 16
        .Op(0x81, 0x7D, 0x0C).U32(WmLButtonDown)                // passthru: cmp [ebp+0C], WM_LBUTTONDOWN
        .Op(0x75, 0x06)                                         // jne +6
        .Op(0xFF, 0x05).U32(block + ClicksAt)                   // inc dword [0x208]
        .Op(0xFF, 0x75, 0x14, 0xFF, 0x75, 0x10, 0xFF, 0x75, 0x0C, 0xFF, 0x75, 0x08) // push lParam, wParam, msg, hwnd
        .Op(0xFF, 0x35).U32(block + OrigAt)                     // push [procedure เดิม]
        .Call(callWindowProc)
        .Op(0x5D, 0xC2, 0x10, 0x00)
        .Bytes;

    /// <summary>thread ติดตั้ง: เก็บ procedure เดิมแล้วตั้งของเรา (exit code = procedure ก่อนตั้ง)</summary>
    public static byte[] Install(uint block, uint hwnd, uint getWindowLong, uint setWindowLong) => new Asm()
        .Op(0x6A, 0xFC).Push(hwnd).Call(getWindowLong)          // GetWindowLong(hwnd, GWL_WNDPROC)
        .Op(0xA3).U32(block + OrigAt)                           // mov [orig], eax
        .Push(block + WndProcAt).Op(0x6A, 0xFC).Push(hwnd).Call(setWindowLong)
        .Op(0xC2, 0x04, 0x00)
        .Bytes;

    /// <summary>thread ถาม procedure ปัจจุบันของหน้าต่าง (exit code)</summary>
    public static byte[] Query(uint hwnd, uint getWindowLong) => new Asm()
        .Op(0x6A, 0xFC).Push(hwnd).Call(getWindowLong)
        .Op(0xC2, 0x04, 0x00)
        .Bytes;

    /// <summary>
    /// คำสั่งร่ายหนึ่งครั้ง: กดสกิล แล้วเลือกเป้า / ช่องถ้ามี; หลังเลือกยังเล็งอยู่ (client ไม่รับ: มองไม่เห็น / ไกล / ไม่มีทาง)
    /// = เก็บโหมดเล็งไว้ที่ 0x204 แล้วยกเลิกเล็ง ไม่ให้เคอร์เซอร์ค้าง (เหมือน d3d8.dll)
    /// </summary>
    public static byte[] Thunk(Func<uint, uint> va, uint block, int skill, int level, CastTarget t)
    {
        var a = new Asm().Push((uint)level).Push((uint)skill).Call(va(GameFunc.Skill)).Pop(8);
        if (t.Kind == TargetKind.Self) return a.Op(0xB8).U32(1).Op(0xC3).Bytes;
        if (t.Kind == TargetKind.Ground) a.Push((uint)t.CellY).Push((uint)t.CellX).Call(va(GameFunc.SkillCell)).Pop(8);
        else a.Push((uint)t.Actor).Call(va(GameFunc.SkillActor)).Pop(4);
        return a
            .Op(0xA1).U32(va(Addr.AimMode))                     // mov eax, [โหมดเล็ง]
            .Op(0xA3).U32(block + AimAfterAt)                   // mov [0x204], eax
            .Op(0x85, 0xC0, 0x74, 0x07)                         // test eax, eax; jz +7
            .Call(va(GameFunc.AimCancel))
            .Op(0xB8).U32(1).Op(0xC3)                           // mov eax, 1; ret
            .Bytes;
    }

    /// <summary>คำสั่งเดินไปช่อง (x, y): FUN_0091F230(x, y, 0, 1, 0) แบบ d3d8.dll</summary>
    public static byte[] WalkThunk(Func<uint, uint> va, int x, int y) => new Asm()
        .Op(0x6A, 0x00, 0x6A, 0x01, 0x6A, 0x00)                 // push 0; push 1; push 0
        .Push((uint)y).Push((uint)x).Call(va(GameFunc.Walk)).Pop(20)
        .Op(0xB8).U32(1).Op(0xC3)
        .Bytes;

    /// <summary>ป้ายท้ายบล็อก: "EMSC", รุ่น, หน้าต่าง, ที่อยู่บล็อก</summary>
    public static byte[] Signature(uint block, uint hwnd) => new Asm().U32(Sign).U32(Version).U32(hwnd).U32(block).Bytes;
}

/// <summary>ผลของการสั่งร่าย</summary>
readonly record struct CastResult(bool Ok, string Text);

/// <summary>
/// ช่องสั่งงานใน eco.exe หนึ่งตัว (ไม่ใช้ d3d8.dll): วางโค้ดเล็ก ๆ เป็น window procedure ของหน้าต่างเกม แล้วส่งข้อความหาหน้าต่าง
/// เกมจึงเรียกฟังก์ชันกดสกิลของตัวเองใน thread ของเกม (ระหว่างเฟรม) เหมือนผู้เล่นกด: client ตรวจระยะ / MP / สถานะ และสร้าง packet เอง.
/// ปิดโปรแกรมนี้แล้วโค้ดยังอยู่ (ส่งต่อทุกข้อความให้ procedure เดิมเท่านั้น); เปิดใหม่ = ใช้บล็อกเดิม (ป้าย "EMSC")
/// </summary>
sealed class GameHook
{
    readonly GameMemory m;
    readonly nint hwnd;
    readonly uint block;
    readonly object gate = new();

    GameHook(GameMemory m, nint hwnd, uint block) => (this.m, this.hwnd, this.block) = (m, hwnd, block);

    /// <summary>ติดตั้ง / ใช้ของเดิม (null = ไม่ได้ เหตุผลใน why)</summary>
    public static GameHook? Attach(GameMemory m, out string why)
    {
        why = "";
        if (!m.CanWrite) { why = "เปิดเกมแบบเขียนไม่ได้ (เกมรันแบบ Administrator? ให้เปิดโปรแกรมนี้แบบ Administrator ด้วย)"; return null; }
        if (CheckFunctions(m) is { } bad) { why = bad; return null; }
        nint hwnd = Native.MainWindow(m.ProcessId);
        if (hwnd == 0) { why = "ไม่เจอหน้าต่างเกม"; return null; }
        return Install(m, hwnd, out why);
    }

    /// <summary>วางโค้ดที่หน้าต่าง hwnd (ไม่ตรวจฟังก์ชันของเกม: ทดสอบกับโปรแกรม 32 บิตอื่นได้)</summary>
    internal static GameHook? Install(GameMemory m, nint hwnd, out string why)
    {
        why = "";
        bool unicode = Native.IsWindowUnicode(hwnd);
        var user32 = GameMemory.Modules(m.Handle).FirstOrDefault(x => x.Name.Equals("user32.dll", StringComparison.OrdinalIgnoreCase));
        if (user32.Base == 0) { why = "ไม่เจอ user32.dll ในเกม"; return null; }
        string sfx = unicode ? "W" : "A";
        uint getW = RemoteExport(m, user32.Base, "GetWindowLong" + sfx), setW = RemoteExport(m, user32.Base, "SetWindowLong" + sfx),
            callW = RemoteExport(m, user32.Base, "CallWindowProc" + sfx);
        if (getW == 0 || setW == 0 || callW == 0) { why = "หาฟังก์ชันของ user32.dll ในเกมไม่เจอ"; return null; }

        uint fresh = (uint)Native.VirtualAllocEx(m.Handle, 0, (nint)Stub.BlockSize, Native.MemCommit | Native.MemReserve, Native.PageExecuteReadWrite);
        if (fresh == 0) { why = "จองหน่วยความจำในเกมไม่ได้"; return null; }
        try
        {
            // procedure ปัจจุบันเป็นบล็อกของเรา (เปิดโปรแกรมนี้รอบก่อน) = ใช้ต่อ
            m.Write(fresh + Stub.QueryAt, Stub.Query((uint)hwnd, getW));
            uint current = RunThread(m, fresh + Stub.QueryAt);
            if (current != 0 && IsOurs(m, current, (uint)hwnd))
            {
                Native.VirtualFreeEx(m.Handle, (nint)fresh, 0, Native.MemRelease);
                return new GameHook(m, hwnd, current);
            }
            m.Write(fresh + Stub.WndProcAt, Stub.WndProc(fresh, callW));
            m.Write(fresh + Stub.ThunkAt, [0x31, 0xC0, 0xC3]); // xor eax, eax; ret
            m.Write(fresh + Stub.SignAt, Stub.Signature(fresh, (uint)hwnd));
            m.Write(fresh + Stub.InstallAt, Stub.Install(fresh, (uint)hwnd, getW, setW));
            Native.FlushInstructionCache(m.Handle, (nint)fresh, (nint)Stub.BlockSize);
            uint prev = RunThread(m, fresh + Stub.InstallAt);
            if (prev == 0) { why = "ตั้ง window procedure ไม่ได้"; return null; } // ไม่คืนบล็อก: อาจถูกตั้งไปแล้วบางส่วน
            return new GameHook(m, hwnd, fresh);
        }
        catch (IOException e) { why = e.Message; return null; }
    }

    static bool IsOurs(GameMemory m, uint proc, uint hwnd)
    {
        Span<byte> s = stackalloc byte[16];
        if (!m.TryRead(proc + Stub.SignAt, s)) return false;
        return BinaryPrimitives.ReadUInt32LittleEndian(s) == Stub.Sign && BinaryPrimitives.ReadUInt32LittleEndian(s[4..]) == Stub.Version
            && BinaryPrimitives.ReadUInt32LittleEndian(s[8..]) == hwnd && BinaryPrimitives.ReadUInt32LittleEndian(s[12..]) == proc;
    }

    /// <summary>ตรวจ byte ต้นฟังก์ชันทุกตัว (null = ตรง)</summary>
    internal static string? CheckFunctions(GameMemory m)
    {
        foreach (var (func, bytes, refAt, rf) in GameFunc.Checks)
        {
            var want = (byte[])bytes.Clone();
            if (refAt + 4 > want.Length) Array.Resize(ref want, refAt + 4);
            BinaryPrimitives.WriteUInt32LittleEndian(want.AsSpan(refAt), m.Va(rf));
            var got = new byte[want.Length];
            if (!m.TryRead(m.Va(func), got)) return $"อ่านโค้ดของเกมไม่ได้ (0x{func:X8})";
            for (int i = 0; i < want.Length; i++)
                if (got[i] != want[i]) return $"eco.exe ไม่ตรงกับรุ่นที่ศึกษาไว้ (ฟังก์ชัน 0x{func:X8}): เกมอัปเดต? ไม่สั่งร่าย กันเกมพัง";
        }
        return null;
    }

    static uint RunThread(GameMemory m, uint start)
    {
        nint th = Native.CreateRemoteThread(m.Handle, 0, 0, (nint)start, 0, 0, out _);
        if (th == 0) throw new IOException("สร้าง thread ในเกมไม่ได้");
        try
        {
            if (Native.WaitForSingleObject(th, 5000) != 0) throw new IOException("thread ในเกมไม่จบใน 5 วินาที");
            return Native.GetExitCodeThread(th, out uint code) ? code : 0;
        }
        finally { Native.CloseHandle(th); }
    }

    /// <summary>ที่อยู่ของฟังก์ชันที่ dll (32 บิต) ในเกมส่งออก: อ่านตาราง export ของ PE จากหน่วยความจำเกม (0 = ไม่เจอ / ส่งต่อไป dll อื่น)</summary>
    internal static uint RemoteExport(GameMemory m, uint baseAddr, string name)
    {
        try
        {
            uint pe = baseAddr + m.U32(baseAddr + 0x3C);
            uint opt = pe + 0x18;
            if ((m.U32(opt) & 0xFFFF) != 0x10B) return 0; // ไม่ใช่ PE32
            uint dirRva = m.U32(opt + 0x60), dirSize = m.U32(opt + 0x64);
            uint dir = baseAddr + dirRva;
            var ed = m.Read(dir, 0x28);
            int n = (int)BinaryPrimitives.ReadUInt32LittleEndian(ed.AsSpan(0x18));
            uint funcs = baseAddr + BinaryPrimitives.ReadUInt32LittleEndian(ed.AsSpan(0x1C));
            uint names = baseAddr + BinaryPrimitives.ReadUInt32LittleEndian(ed.AsSpan(0x20));
            uint ords = baseAddr + BinaryPrimitives.ReadUInt32LittleEndian(ed.AsSpan(0x24));
            var nameRvas = m.Read(names, n * 4);
            var want = Encoding.ASCII.GetBytes(name);
            int lo = 0, hi = n - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                var s = m.Read(baseAddr + BinaryPrimitives.ReadUInt32LittleEndian(nameRvas.AsSpan(mid * 4)), want.Length + 1);
                int c = CompareAscii(s, want);
                if (c == 0)
                {
                    int ord = BinaryPrimitives.ReadUInt16LittleEndian(m.Read(ords + (uint)mid * 2, 2));
                    uint rva = m.U32(funcs + (uint)ord * 4);
                    return rva >= dirRva && rva < dirRva + dirSize ? 0 : baseAddr + rva;
                }
                if (c < 0) lo = mid + 1; else hi = mid - 1;
            }
            return 0;
        }
        catch (IOException) { return 0; }
    }

    /// <summary>เทียบชื่อ (ชื่อในตาราง s ปิดด้วย 0) กับชื่อที่ต้องการ แบบ strcmp</summary>
    static int CompareAscii(ReadOnlySpan<byte> s, ReadOnlySpan<byte> want)
    {
        for (int i = 0; i < want.Length; i++)
        {
            if (s[i] != want[i]) return s[i] - want[i];
        }
        return s[want.Length] == 0 ? 0 : 1;
    }

    /// <summary>ที่อยู่บล็อกในเกม</summary>
    internal uint Block => block;

    /// <summary>ให้หน้าต่างรันโค้ด code (วางที่ 0x100) ใน thread ของมัน; คืนค่า eax (null = ไม่ตอบใน 3 วินาที)</summary>
    internal uint? Run(byte[] code)
    {
        if (code.Length > 0x100) throw new ArgumentException("code too long", nameof(code));
        m.Write(block + Stub.ThunkAt, code);
        m.WriteU32(block + Stub.AimAfterAt, 0);
        Native.FlushInstructionCache(m.Handle, (nint)(block + Stub.ThunkAt), 0x100);
        if (Native.SendMessageTimeout(hwnd, Stub.Message, 0, 0, Native.SmtoAbortIfHung | Native.SmtoBlock, 3000, out var r) == 0) return null;
        return (uint)r;
    }

    /// <summary>สั่งร่าย (รอเกมทำไม่เกิน 3 วินาที)</summary>
    public CastResult Cast(int skill, int level, CastTarget target)
    {
        lock (gate)
        {
            try
            {
                if (!Native.IsWindow(hwnd)) return new(false, "หน้าต่างเกมปิดแล้ว");
                var r = Run(Stub.Thunk(m.Va, block, skill, level, target));
                if (r is null) return new(false, "เกมไม่ตอบใน 3 วินาที");
                if (r != 1) return new(false, $"เกมไม่ได้ทำคำสั่ง ({r})");
                uint aim = m.U32(block + Stub.AimAfterAt);
                if (target.Kind != TargetKind.Self && aim != 0) return new(false, "เกมไม่รับเป้า (มองไม่เห็น / ไกล / ไม่มีทาง)");
                return new(true, "ok");
            }
            catch (IOException e) { return new(false, e.Message); }
        }
    }

    /// <summary>สั่งเดินไปช่อง (x, y) ทางตรง</summary>
    public CastResult Walk(int x, int y)
    {
        lock (gate)
        {
            try
            {
                if (!Native.IsWindow(hwnd)) return new(false, "หน้าต่างเกมปิดแล้ว");
                var r = Run(Stub.WalkThunk(m.Va, x, y));
                return r is null ? new(false, "เกมไม่ตอบใน 3 วินาที") : r != 1 ? new(false, $"เกมไม่ได้ทำคำสั่ง ({r})") : new(true, "ok");
            }
            catch (IOException e) { return new(false, e.Message); }
        }
    }

    /// <summary>
    /// กด F1-F8 (n = 1-8): ส่ง WM_KEYDOWN / WM_KEYUP ไปที่หน้าต่างเกม (eco.exe ไม่ใช้ DirectInput: อ่านปุ่มจากข้อความของหน้าต่าง + GetKeyState).
    /// แถบ F1-F12 ของเกม (CShortcutIcon) ใช้ของในช่องนั้นเอง
    /// </summary>
    public CastResult PressKey(int n)
    {
        if (n is < 1 or > 12) return new(false, "ปุ่มไม่ถูกต้อง");
        if (!Native.IsWindow(hwnd)) return new(false, "หน้าต่างเกมปิดแล้ว");
        uint vk = 0x70 + (uint)(n - 1), scan = 0x3B + (uint)(n - 1); // VK_F1, scan code F1 = 0x3B
        nint down = (nint)(1 | (scan << 16)), up = (nint)(1 | (scan << 16) | 0xC000_0000u);
        if (!Native.PostMessage(hwnd, 0x0100, (nint)vk, down)) return new(false, "ส่งปุ่มไม่ได้");
        Thread.Sleep(30);
        Native.PostMessage(hwnd, 0x0101, (nint)vk, up);
        return new(true, "ok");
    }

    /// <summary>จำนวนคลิกซ้ายของผู้เล่นในหน้าต่างเกม (นับโดย window procedure ของเรา)</summary>
    public uint Clicks()
    {
        try { return m.U32(block + Stub.ClicksAt); }
        catch (IOException) { return 0; }
    }
}
