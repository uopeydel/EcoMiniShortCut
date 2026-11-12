namespace EcoMiniShortCut.Tests;

public class StubTests
{
    static int IndexOf(byte[] b, params byte[] pat)
    {
        for (int i = 0; i + pat.Length <= b.Length; i++)
            if (b.AsSpan(i, pat.Length).SequenceEqual(pat)) return i;
        return -1;
    }

    [Fact]
    public void WndProcJumpLandsOnPassThrough()
    {
        var b = Stub.WndProc(0x10000000, 0x77001234);
        int jne = IndexOf(b, 0x75, 0x0B);
        int click = IndexOf(b, [0x81, 0x7D, 0x0C, .. BitConverter.GetBytes(Stub.WmLButtonDown)]);
        Assert.Equal(click, jne + 2 + 0x0B);
        // คลิกซ้าย = inc [0x208] แล้วส่งต่อ; อื่น ๆ ข้ามไปส่งต่อเลย
        int jne2 = IndexOf(b, 0x75, 0x06);
        int pass = IndexOf(b, 0xFF, 0x75, 0x14);
        Assert.Equal([0xFF, 0x05, .. BitConverter.GetBytes(0x10000000u + Stub.ClicksAt)], b[(jne2 + 2)..pass]);
        Assert.Equal(pass, jne2 + 2 + 6);
        // ข้อความ, ที่อยู่คำสั่ง, procedure เดิม, CallWindowProc อยู่ในโค้ด
        Assert.True(IndexOf(b, BitConverter.GetBytes(Stub.Message)) > 0);
        Assert.True(IndexOf(b, BitConverter.GetBytes(0x10000000u + Stub.ThunkAt)) > 0);
        Assert.True(IndexOf(b, BitConverter.GetBytes(0x10000000u + Stub.OrigAt)) > 0);
        Assert.True(IndexOf(b, BitConverter.GetBytes(0x77001234u)) > 0);
        Assert.True(b.Length <= Stub.InstallAt);
        // ret 16 สองที่ (คำสั่งของเรา / ส่งต่อ)
        Assert.Equal(2, Enumerable.Range(0, b.Length - 2).Count(i => b[i] == 0xC2 && b[i + 1] == 0x10 && b[i + 2] == 0));
    }

    [Fact]
    public void ThunkSelfPressesSkillOnly()
    {
        var b = Stub.Thunk(g => g + 0x1000, 0x20000000, 3368, 5, CastTarget.Self);
        // push 5; push 3368; mov eax, FUN_009200F0 (ย้ายแล้ว); call eax; add esp, 8; mov eax, 1; ret
        byte[] want = [0x68, 5, 0, 0, 0, 0x68, .. BitConverter.GetBytes(3368u), 0xB8, .. BitConverter.GetBytes(GameFunc.Skill + 0x1000), 0xFF, 0xD0, 0x83, 0xC4, 8, 0xB8, 1, 0, 0, 0, 0xC3];
        Assert.Equal(want, b);
    }

    [Fact]
    public void ThunkActorPicksTargetThenCancelsAimIfStillAiming()
    {
        var b = Stub.Thunk(g => g, 0x20000000, 3075, 5, CastTarget.OnActor(0xA84));
        int pick = IndexOf(b, [0x68, .. BitConverter.GetBytes(0xA84u), 0xB8, .. BitConverter.GetBytes(GameFunc.SkillActor), 0xFF, 0xD0, 0x83, 0xC4, 4]);
        Assert.True(pick > 0);
        int jz = IndexOf(b, 0x74, 0x07);
        Assert.Equal([0xB8, .. BitConverter.GetBytes(GameFunc.AimCancel), 0xFF, 0xD0], b[(jz + 2)..(jz + 2 + 7)]);
        Assert.True(IndexOf(b, [0xA1, .. BitConverter.GetBytes(Addr.AimMode)]) > pick);
        Assert.True(IndexOf(b, [0xA3, .. BitConverter.GetBytes(0x20000000u + Stub.AimAfterAt)]) > pick);
        Assert.Equal(0xC3, b[^1]);
    }

    [Fact]
    public void ThunkGroundPushesYThenX()
    {
        var b = Stub.Thunk(g => g, 0x20000000, 3434, 5, CastTarget.OnCell(43, 30));
        Assert.True(IndexOf(b, [0x68, 30, 0, 0, 0, 0x68, 43, 0, 0, 0, 0xB8, .. BitConverter.GetBytes(GameFunc.SkillCell)]) > 0);
    }

    [Fact]
    public void WalkThunkPushesFiveArgs()
    {
        var b = Stub.WalkThunk(g => g, 12, 34);
        byte[] want = [0x6A, 0, 0x6A, 1, 0x6A, 0, 0x68, 34, 0, 0, 0, 0x68, 12, 0, 0, 0, 0xB8, .. BitConverter.GetBytes(GameFunc.Walk), 0xFF, 0xD0, 0x83, 0xC4, 20, 0xB8, 1, 0, 0, 0, 0xC3];
        Assert.Equal(want, b);
    }

    [Fact]
    public void InstallStoresOldProcBeforeSetting()
    {
        var b = Stub.Install(0x30000000, 0x1234, 0x77000010, 0x77000020);
        int get = IndexOf(b, BitConverter.GetBytes(0x77000010u));
        int store = IndexOf(b, [0xA3, .. BitConverter.GetBytes(0x30000000u + Stub.OrigAt)]);
        int set = IndexOf(b, BitConverter.GetBytes(0x77000020u));
        Assert.True(get > 0 && store > get && set > store);
        Assert.Equal([0xC2, 4, 0], b[^3..]);
    }
}
