using System.Buffers.Binary;

namespace EcoMiniShortCut;

/// <summary>
/// อ่าน / เขียนหน่วยความจำของ eco.exe (32 บิต) จากโปรแกรมนี้ (64 บิต).
/// ที่อยู่ในโค้ดเป็นแบบ Ghidra (ImageBase 0x400000); Va() แปลงเป็นที่อยู่จริงตาม ASLR
/// </summary>
sealed class GameMemory : IDisposable
{
    readonly nint handle;

    public int ProcessId { get; }
    /// <summary>ที่อยู่จริงของ eco.exe</summary>
    public uint ImageBase { get; }
    /// <summary>เปิดแบบเขียน / สร้าง thread ได้ (false = อ่านอย่างเดียว: สั่งร่ายไม่ได้)</summary>
    public bool CanWrite { get; }
    /// <summary>ไฟล์ eco.exe ของ process นี้</summary>
    public string ExePath { get; }

    GameMemory(nint handle, int pid, uint image, bool write, string path) => (this.handle, ProcessId, ImageBase, CanWrite, ExePath) = (handle, pid, image, write, path);

    public nint Handle => handle;

    public uint Va(uint ghidra) => ghidra - 0x400000 + ImageBase;

    /// <summary>เปิด eco.exe (null = เปิดไม่ได้ / ไม่ใช่โปรแกรม 32 บิต)</summary>
    public static unsafe GameMemory? Open(int pid)
    {
        const int full = Native.ProcessVmRead | Native.ProcessVmWrite | Native.ProcessVmOperation | Native.ProcessCreateThread
            | Native.ProcessQueryInformation | Native.Synchronize;
        bool write = true;
        nint h = Native.OpenProcess(full, false, pid);
        if (h == 0) { write = false; h = Native.OpenProcess(Native.ProcessVmRead | Native.ProcessQueryInformation, false, pid); }
        if (h == 0) h = Native.OpenProcess(Native.ProcessVmRead | Native.ProcessQueryLimited, false, pid);
        if (h == 0) return null;
        char* buf = stackalloc char[1024];
        int size = 1024;
        string path = Native.QueryFullProcessImageName(h, 0, buf, ref size) ? new string(buf, 0, size) : "";
        var mods = Modules(h);
        if (mods.Count == 0) { Native.CloseHandle(h); return null; }
        return new GameMemory(h, pid, mods[0].Base, write, path);
    }

    /// <summary>module 32 บิตของ process (ตัวแรก = ตัว exe)</summary>
    public static unsafe List<(uint Base, string Name)> Modules(nint h)
    {
        var list = new List<(uint, string)>();
        nint* mods = stackalloc nint[1024];
        if (!Native.EnumProcessModulesEx(h, mods, 1024 * sizeof(nint), out int needed, Native.ListModules32Bit)) return list;
        int n = Math.Min(1024, needed / sizeof(nint));
        char* name = stackalloc char[260];
        for (int i = 0; i < n; i++)
        {
            int len = Native.GetModuleBaseName(h, mods[i], name, 260);
            list.Add(((uint)mods[i], new string(name, 0, len)));
        }
        return list;
    }

    public unsafe bool TryRead(uint addr, Span<byte> into)
    {
        if (into.Length == 0) return true;
        fixed (byte* p = into)
            return Native.ReadProcessMemory(handle, (nint)addr, p, into.Length, out var got) && got == into.Length;
    }

    /// <summary>อ่าน n byte (โยน IOException ถ้าอ่านไม่ได้)</summary>
    public byte[] Read(uint addr, int n)
    {
        var b = new byte[n];
        if (!TryRead(addr, b)) throw new IOException($"eco.exe {ProcessId}: cannot read {n} bytes at 0x{addr:X8}");
        return b;
    }

    public uint U32(uint addr) { Span<byte> b = stackalloc byte[4]; if (!TryRead(addr, b)) throw new IOException($"eco.exe {ProcessId}: cannot read 0x{addr:X8}"); return BinaryPrimitives.ReadUInt32LittleEndian(b); }
    public float F32(uint addr) => BitConverter.Int32BitsToSingle((int)U32(addr));

    public unsafe void Write(uint addr, ReadOnlySpan<byte> data)
    {
        fixed (byte* p = data)
            if (!Native.WriteProcessMemory(handle, (nint)addr, p, data.Length, out var n) || n != data.Length)
                throw new IOException($"eco.exe {ProcessId}: cannot write {data.Length} bytes at 0x{addr:X8}");
    }

    public void WriteU32(uint addr, uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); Write(addr, b); }

    public void Dispose() => Native.CloseHandle(handle);
}
