using System.Diagnostics;

namespace EcoMiniShortCut.Tests;

/// <summary>
/// ทดสอบโค้ดที่วางในโปรแกรม 32 บิตจริง (charmap.exe ของ Windows แทนเกม): ติดตั้ง, รันคำสั่งใน thread ของหน้าต่าง, ใช้บล็อกเดิมเมื่อติดตั้งซ้ำ,
/// ข้อความอื่นยังส่งต่อให้ procedure เดิม. ไม่เรียกฟังก์ชันของเกม
/// </summary>
public class HookLiveTests
{
    const string Charmap = @"C:\Windows\SysWOW64\charmap.exe";

    [Fact]
    public void InstallRunReuseAndPassThrough()
    {
        if (!File.Exists(Charmap)) return;
        using var p = Process.Start(Charmap)!;
        try
        {
            nint hwnd = 0;
            for (int i = 0; i < 50 && hwnd == 0; i++) { Thread.Sleep(100); hwnd = Native.MainWindow(p.Id); }
            Assert.NotEqual(0, hwnd);
            using var m = GameMemory.Open(p.Id)!;
            Assert.True(m.CanWrite);

            var hook = GameHook.Install(m, hwnd, out var why);
            Assert.True(hook is not null, why);
            Assert.Equal(0x1234u, hook!.Run([0xB8, 0x34, 0x12, 0, 0, 0xC3])); // mov eax, 0x1234; ret

            // ติดตั้งซ้ำ (เปิดโปรแกรมใหม่) = บล็อกเดิม
            var again = GameHook.Install(m, hwnd, out why);
            Assert.True(again is not null, why);
            Assert.Equal(hook.Block, again!.Block);
            Assert.Equal(7u, again.Run([0xB8, 7, 0, 0, 0, 0xC3]));

            // คลิกซ้ายของผู้ใช้ = นับในบล็อก
            uint clicks = again.Clicks();
            Native.SendMessage(hwnd, Stub.WmLButtonDown, 0, 0);
            Native.SendMessage(hwnd, Stub.WmLButtonDown, 0, 0);
            Assert.Equal(clicks + 2, again.Clicks());

            // ข้อความอื่นไปถึง procedure เดิม: เปลี่ยนชื่อหน้าต่างแล้วอ่านกลับ
            Assert.True(Native.SetWindowText(hwnd, "ems-test"));
            Assert.Equal("ems-test", Native.Text(hwnd));
            Assert.False(p.HasExited);
        }
        finally { try { p.Kill(); } catch (InvalidOperationException) { } }
    }

    [Fact]
    public void RemoteExportFindsUser32Functions()
    {
        if (!File.Exists(Charmap)) return;
        using var p = Process.Start(Charmap)!;
        try
        {
            Thread.Sleep(1000);
            using var m = GameMemory.Open(p.Id)!;
            var user32 = GameMemory.Modules(m.Handle).First(x => x.Name.Equals("user32.dll", StringComparison.OrdinalIgnoreCase));
            uint a = GameHook.RemoteExport(m, user32.Base, "SetWindowLongW"), b = GameHook.RemoteExport(m, user32.Base, "CallWindowProcW");
            Assert.InRange(a, user32.Base + 0x1000, user32.Base + 0x200000);
            Assert.InRange(b, user32.Base + 0x1000, user32.Base + 0x200000);
            Assert.Equal(0u, GameHook.RemoteExport(m, user32.Base, "NoSuchFunctionXyz"));
        }
        finally { try { p.Kill(); } catch (InvalidOperationException) { } }
    }
}
