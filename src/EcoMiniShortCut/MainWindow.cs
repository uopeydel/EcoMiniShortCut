using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace EcoMiniShortCut;

/// <summary>
/// หน้าต่างหลัก (Win32 ล้วน): แต่ละแถว = ตัวละครต้นทาง | Action (สกิลบัฟ / โจมตี / คำสาป) | เลเวล | เป้าหมาย | ทุกกี่วินาที | เปิด | เดิน | สถานะ | ลบ.
/// รายการตัวละคร / เป้าหมาย อัปเดตทุก 3 วินาที
/// </summary>
sealed unsafe class MainWindow
{
    const int IdAdd = 10, IdInfo = 11, IdRowBase = 1000, Cols = 9;
    const int ColChar = 0, ColSkill = 1, ColLevel = 2, ColTarget = 3, ColSecs = 4, ColOn = 5, ColStatus = 6, ColDelete = 7, ColWalk = 8;
    const nint TimerStatus = 1, TimerScan = 2;
    const string SelfLabel = "(ตัวเอง)";

    static MainWindow? instance;
    readonly Engine engine;
    readonly int dpi;
    nint hwnd, font;
    nint addButton, info;
    readonly List<nint> headers = [];
    readonly List<RowUi> ui = [];
    bool updating;

    // ตำแหน่ง / ความกว้างของแต่ละคอลัมน์ (96 dpi)
    // หน้าจอกะทัดรัด (ผู้ใช้ 2026-10-26): ฟอนต์เล็ก แถวเตี้ย; รายการที่กางออกกว้างกว่าช่อง (CB_SETDROPPEDWIDTH) ให้อ่านชื่อเต็มได้
    static readonly int[] X = [6, 110, 274, 304, 418, 456, 504, 648, 476];
    static readonly int[] W = [100, 160, 26, 110, 34, 16, 140, 20, 16];
    static readonly int[] DropW = [160, 300, 0, 200, 0, 0, 0, 0, 0];
    static readonly string[] Head = ["ตัวละคร", "Action", "Lv", "เป้าหมาย", "ทุก วิ", "", "สถานะ", "", "เดิน"];
    const int Top = 42, RowH = 24, ClientW = 674;
    const uint CbSetDroppedWidth = 0x0160;

    sealed class RowUi
    {
        public readonly nint[] H = new nint[Cols];
        public List<string> Chars = [];
        public List<int> Skills = [];
        public List<string> Targets = [];
        public string Status = "\0";
    }

    public MainWindow(Engine engine)
    {
        this.engine = engine;
        dpi = (int)Math.Max(96, Native.GetDpiForSystem());
        instance = this;
    }

    int S(int v) => v * dpi / 96;

    public int Run()
    {
        nint inst = Native.GetModuleHandle(null);
        nint icon = Native.LoadIcon(inst, 32512);
        if (icon == 0) icon = Native.LoadIcon(0, 32512);
        fixed (char* cls = "EcoMiniShortCut")
        {
            var wc = new Native.WndClassEx
            {
                Size = sizeof(Native.WndClassEx), WndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint>)&WndProc,
                Instance = inst, Icon = icon, IconSm = icon, Cursor = Native.LoadCursor(0, 32512), Background = 16 /* COLOR_BTNFACE + 1 */, ClassName = (nint)cls,
            };
            Native.RegisterClassEx(ref wc);
        }
        font = Native.CreateFont(-S(11), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        const uint style = Native.WsOverlapped | Native.WsCaption | Native.WsSysMenu | Native.WsMinimizeBox | Native.WsClipChildren;
        hwnd = Native.CreateWindowEx(0, "EcoMiniShortCut", "EcoMiniShortCut", style, 100, 100, S(ClientW), S(120), 0, 0, inst, 0);
        if (hwnd == 0) return 1;

        addButton = Child("BUTTON", "+ แถว", Native.BsPushButton | Native.WsTabStop, S(6), S(4), S(50), S(20), IdAdd);
        info = Child("STATIC", "", Native.SsLeft | Native.SsNoPrefix | Native.SsEndEllipsis, S(64), S(7), S(ClientW - 70), S(16), IdInfo);
        for (int c = 0; c < Cols; c++)
            headers.Add(Child("STATIC", Head[c], Native.SsLeft | Native.SsNoPrefix, S(X[c]), S(27), S(W[c] + (c == ColSecs ? 20 : c == ColWalk ? 12 : 0)), S(14), 0));

        engine.Scan();
        Rebuild();
        Native.SetTimer(hwnd, TimerStatus, 500, 0);
        Native.SetTimer(hwnd, TimerScan, 3000, 0);
        Native.ShowWindow(hwnd, Native.SwShow);
        engine.Start();

        while (Native.GetMessage(out var msg, 0, 0, 0) > 0)
        {
            if (Native.IsDialogMessage(hwnd, ref msg)) continue;
            Native.TranslateMessage(ref msg);
            Native.DispatchMessage(ref msg);
        }
        return 0;
    }

    nint Child(string cls, string text, uint style, int x, int y, int w, int h, int id, uint ex = 0)
    {
        nint c = Native.CreateWindowEx(ex, cls, text, Native.WsChild | Native.WsVisible | style, x, y, w, h, hwnd, id, Native.GetModuleHandle(null), 0);
        Native.SendMessage(c, Native.WmSetFont, font, 1);
        return c;
    }

    /// <summary>สร้างแถวใหม่ทั้งหมด (เพิ่ม / ลบแถว)</summary>
    void Rebuild()
    {
        foreach (var r in ui) foreach (var h in r.H) Native.DestroyWindow(h);
        ui.Clear();
        comboLabels.Clear();
        int n = engine.RowCount;
        for (int i = 0; i < n; i++)
        {
            var r = new RowUi();
            int y = S(Top + i * RowH), id = IdRowBase + i * 10;
            r.H[ColChar] = Child("COMBOBOX", "", Native.CbsDropDownList | Native.WsVScroll | Native.WsTabStop, S(X[0]), y, S(W[0]), S(300), id + ColChar);
            r.H[ColSkill] = Child("COMBOBOX", "", Native.CbsDropDownList | Native.WsVScroll | Native.WsTabStop, S(X[1]), y, S(W[1]), S(400), id + ColSkill);
            r.H[ColLevel] = Child("EDIT", "", Native.EsNumber | Native.EsCenter | Native.WsTabStop | Native.WsBorder, S(X[2]), y + S(1), S(W[2]), S(19), id + ColLevel);
            r.H[ColTarget] = Child("COMBOBOX", "", Native.CbsDropDownList | Native.WsVScroll | Native.WsTabStop, S(X[3]), y, S(W[3]), S(300), id + ColTarget);
            r.H[ColSecs] = Child("EDIT", "", Native.EsNumber | Native.EsCenter | Native.WsTabStop | Native.WsBorder, S(X[4]), y + S(1), S(W[4]), S(19), id + ColSecs);
            r.H[ColOn] = Child("BUTTON", "", Native.BsAutoCheckBox | Native.WsTabStop, S(X[5]), y + S(2), S(W[5]), S(17), id + ColOn);
            r.H[ColStatus] = Child("STATIC", "", Native.SsLeft | Native.SsNoPrefix | Native.SsEndEllipsis, S(X[6]), y + S(4), S(W[6]), S(16), id + ColStatus);
            r.H[ColDelete] = Child("BUTTON", "×", Native.BsPushButton | Native.WsTabStop, S(X[7]), y + S(1), S(W[7]), S(19), id + ColDelete);
            r.H[ColWalk] = Child("BUTTON", "", Native.BsAutoCheckBox | Native.WsTabStop, S(X[8]), y + S(2), S(W[8]), S(17), id + ColWalk);
            foreach (int c in (int[])[ColChar, ColSkill, ColTarget])
            {
                Native.SendMessage(r.H[c], Native.CbSetMinVisible, 20, 0);
                Native.SendMessage(r.H[c], CbSetDroppedWidth, S(DropW[c]), 0);
            }
            ui.Add(r);
            var set = engine.Row(i).Setting;
            updating = true;
            Native.SetWindowText(r.H[ColSecs], set.Seconds.ToString());
            Native.SendMessage(r.H[ColOn], Native.BmSetCheck, set.On ? 1 : 0, 0);
            Native.SendMessage(r.H[ColWalk], Native.BmSetCheck, set.Walk ? 1 : 0, 0);
            updating = false;
            RefreshRow(i);
        }
        // ความสูงหน้าต่างตามจำนวนแถว
        var rc = new Native.Rect { Right = S(ClientW), Bottom = S(Top + Math.Max(1, n) * RowH + 4) };
        Native.AdjustWindowRect(ref rc, Native.WsOverlapped | Native.WsCaption | Native.WsSysMenu | Native.WsMinimizeBox, false);
        Native.GetWindowRect(hwnd, out var cur);
        Native.MoveWindow(hwnd, cur.Left, cur.Top, rc.Right - rc.Left, rc.Bottom - rc.Top, true);
        RefreshInfo();
    }

    void RefreshInfo()
    {
        var online = engine.Online();
        string text = online.Count == 0 ? "ไม่เจอตัวละครที่ออนอยู่ (เปิดเกมจากโฟลเดอร์นี้แล้วเข้าเกม)"
            : $"ออน {online.Count}: {string.Join(", ", online.Select(s => s.Name))}";
        Native.SetWindowText(info, text);
    }

    /// <summary>อัปเดตรายการในแถว (ไม่แตะ combo ที่ผู้ใช้เปิดอยู่)</summary>
    void RefreshRow(int i)
    {
        if (i >= ui.Count) return;
        var r = ui[i];
        var set = engine.Row(i).Setting;
        var st = set.Character.Length > 0 ? engine.Find(set.Character) : null;
        updating = true;
        try
        {
            // ตัวละคร: เฉพาะที่ออนอยู่
            var chars = engine.Online().Select(s => s.Name).ToList();
            SetCombo(r.H[ColChar], ref r.Chars, chars, chars.IndexOf(set.Character), x => x);

            // F1-F8 (กดปุ่มในเกม) แล้วสกิลบัฟ แล้วสกิลโจมตี / คำสาป ที่ตัวละครนี้เรียนแล้ว
            var skills = Enumerable.Range(1, RowSetting.MaxKey).Select(k => -k).ToList();
            if (st is not null)
                skills.AddRange(st.Skills.Where(k => engine.Skills.Get(k.Key)?.At(k.Value) is { IsUsable: true })
                    .OrderBy(k => engine.Skills.Get(k.Key)!.At(k.Value)!.IsOffense)
                    .ThenBy(k => engine.Skills.Get(k.Key)!.Display, StringComparer.Ordinal).Select(k => k.Key));
            SetCombo(r.H[ColSkill], ref r.Skills, skills, skills.IndexOf(set.Skill),
                id => id < 0 ? $"F{-id} (กดปุ่ม)" : $"{engine.Skills.Get(id)!.Display} Lv{st!.Skills[id]}{KindMark(engine.Skills.Get(id)!.At(st.Skills[id])!)}");

            // F1-F8: ตั้งได้แค่ทุกกี่วินาที + เปิด; เดิน = เฉพาะสกิลโจมตี
            int haveNow = st?.Skills.GetValueOrDefault(set.Skill) ?? 0;
            bool offense = !set.IsKey && haveNow > 0 && engine.Skills.Get(set.Skill)?.At(haveNow) is { IsOffense: true };
            Native.EnableWindow(r.H[ColLevel], !set.IsKey);
            Native.EnableWindow(r.H[ColTarget], !set.IsKey);
            Native.EnableWindow(r.H[ColWalk], offense);
            if (set.IsKey)
            {
                if (Native.Text(r.H[ColLevel]) != "") Native.SetWindowText(r.H[ColLevel], "");
                SetCombo(r.H[ColTarget], ref r.Targets, [Engine.SelfTarget], 0, _ => "-");
                return;
            }

            // เลเวล
            int have = st?.Skills.GetValueOrDefault(set.Skill) ?? 0;
            string lv = set.Level > 0 ? set.Level.ToString() : have > 0 ? have.ToString() : "";
            if (Native.Text(r.H[ColLevel]) != lv && Native.GetFocus() != r.H[ColLevel]) Native.SetWindowText(r.H[ColLevel], lv);

            // เป้าหมาย: ตัวเอง + ผู้เล่น / พาร์ทเนอร์ในระยะ 5 ช่อง (สกิลใช้กับตัวเอง = ตัวเองอย่างเดียว)
            var info = st is not null && have > 0 ? engine.Skills.Get(set.Skill)?.At(have) : null;
            var kind = info?.Kind;
            if (info is { IsOffense: true })
            {
                // โจมตี / คำสาป: เป้าเลือกเอง (มอนในระยะ กระจายกับจออื่น) หรือกดแล้วออกเลย
                var only = new List<string> { Engine.SelfTarget };
                SetCombo(r.H[ColTarget], ref r.Targets, only, 0, _ => OffenseLabel(st!, info));
            }
            else
            {
                var targets = new List<string> { Engine.SelfTarget };
                if (kind is not TargetKind.Self && st is not null)
                    targets.AddRange(st.Units.Where(u => st.Distance(u) <= Engine.NearCells).OrderBy(u => u.Partner).ThenBy(u => st.Distance(u)).Select(u => u.Name).Distinct());
                if (set.Target != Engine.SelfTarget && !targets.Contains(set.Target) && kind is not TargetKind.Self) targets.Add(set.Target);
                SetCombo(r.H[ColTarget], ref r.Targets, targets, targets.IndexOf(kind is TargetKind.Self ? Engine.SelfTarget : set.Target), name => TargetLabel(st, name));
            }
        }
        finally
        {
            updating = false;
            RefreshStatus(i); // ทุกทาง รวมแถว F ที่ออกก่อน
        }
    }

    static string KindMark(SkillLevel l) => (l.IsOffense, l.Kind) switch
    {
        (true, TargetKind.Self) => " [ตี·ออกเลย]",
        (true, TargetKind.Ground) => " [ตี·พื้น]",
        (true, _) => " [ตี]",
        (_, TargetKind.Self) => " [ตัว]",
        (_, TargetKind.Ground) => " [พื้น]",
        _ => "",
    };

    /// <summary>ป้ายเป้าของสกิลโจมตี: ออกเลย / มอนในระยะสกิล (+ จำนวนตอนนี้)</summary>
    static string OffenseLabel(GameState st, SkillLevel info)
    {
        if (info.Kind == TargetKind.Self) return "(ออกเลย)";
        int reach = Engine.AttackReach(info);
        int n = Engine.MonstersInReach(st, reach).Count;
        return n == 0 ? $"มอนในระยะ ≤{reach} (ไม่มี)" : $"มอนในระยะ ≤{reach} ({n} ตัว)";
    }

    static string TargetLabel(GameState? st, string name)
    {
        if (name == Engine.SelfTarget) return SelfLabel;
        var u = st?.Units.FirstOrDefault(x => x.Name == name);
        if (u is null || st!.Distance(u) > Engine.NearCells) return $"{name} (ไกล)";
        return u.Partner ? $"{name} [พ] {st.Distance(u)}" : $"{name} {st.Distance(u)}";
    }

    void SetCombo<T>(nint combo, ref List<T> current, List<T> items, int selected, Func<T, string> label)
    {
        if (Native.SendMessage(combo, Native.CbGetDroppedState, 0, 0) != 0) return;
        var labels = items.Select(label).ToList();
        bool same = current.SequenceEqual(items) && comboLabels.TryGetValue(combo, out var old) && old.SequenceEqual(labels);
        if (!same)
        {
            Native.SendMessage(combo, Native.CbResetContent, 0, 0);
            foreach (var l in labels) Native.SendMessageText(combo, Native.CbAddString, 0, l);
            current = items;
            comboLabels[combo] = labels;
        }
        if (Native.SendMessage(combo, Native.CbGetCurSel, 0, 0) != selected) Native.SendMessage(combo, Native.CbSetCurSel, selected, 0);
    }

    /// <summary>ข้อความของรายการใน combo (ไว้ตรวจว่าป้ายเปลี่ยน เช่นระยะ)</summary>
    readonly Dictionary<nint, List<string>> comboLabels = [];

    void RefreshStatus(int i)
    {
        var r = ui[i];
        var row = engine.Row(i);
        // หยุดเพราะเปลี่ยนแผนที่ = ติ๊กเปิดออกให้เห็นด้วย
        bool on = Native.SendMessage(r.H[ColOn], Native.BmGetCheck, 0, 0) == 1;
        if (on != row.Setting.On) { updating = true; Native.SendMessage(r.H[ColOn], Native.BmSetCheck, row.Setting.On ? 1 : 0, 0); updating = false; }
        string s = !row.Setting.On ? (row.Status.StartsWith("หยุด") ? row.Status : "ปิด") : row.Status.Length > 0 ? row.Status : "รอ";
        if (row.Setting.On && row.Setting.Character.Length > 0 && engine.Find(row.Setting.Character) is null) s = "ออฟไลน์";
        if (s != r.Status) { r.Status = s; Native.SetWindowText(r.H[ColStatus], s); }
    }

    nint Handle(nint h, uint msg, nint w, nint l)
    {
        switch (msg)
        {
            case Native.WmTimer:
                if (w == TimerScan)
                {
                    engine.Scan();
                    RefreshInfo();
                    for (int i = 0; i < ui.Count; i++) RefreshRow(i);
                }
                else for (int i = 0; i < ui.Count; i++) RefreshStatus(i);
                return 0;
            case Native.WmCommand:
                Command((int)(w & 0xFFFF), (int)((w >> 16) & 0xFFFF), l);
                return 0;
            case Native.WmClose:
                Native.DestroyWindow(h);
                return 0;
            case Native.WmDestroy:
                Native.PostQuitMessage(0);
                return 0;
        }
        return Native.DefWindowProc(h, msg, w, l);
    }

    void Command(int id, int code, nint ctl)
    {
        if (id == IdAdd && code == Native.BnClicked) { engine.AddRow(); Rebuild(); return; }
        if (id < IdRowBase || updating) return;
        int i = (id - IdRowBase) / 10, col = (id - IdRowBase) % 10;
        if (i >= ui.Count) return;
        var r = ui[i];
        switch (col)
        {
            case ColChar when code == Native.CbnSelChange:
            {
                int sel = (int)Native.SendMessage(ctl, Native.CbGetCurSel, 0, 0);
                if (sel < 0 || sel >= r.Chars.Count) return;
                string name = r.Chars[sel];
                var st = engine.Find(name);
                engine.Change(i, s =>
                {
                    if (s.Character == name) return;
                    s.Character = name;
                    if (!s.IsKey && (st is null || !st.Skills.ContainsKey(s.Skill))) { s.Skill = 0; s.Level = 0; }
                    s.Target = Engine.SelfTarget;
                });
                RefreshRow(i);
                break;
            }
            case ColSkill when code == Native.CbnSelChange:
            {
                int sel = (int)Native.SendMessage(ctl, Native.CbGetCurSel, 0, 0);
                if (sel < 0 || sel >= r.Skills.Count) return;
                int skill = r.Skills[sel];
                engine.Change(i, s => { if (s.Skill != skill) { s.Skill = skill; s.Level = 0; } });
                RefreshRow(i);
                break;
            }
            case ColTarget when code == Native.CbnSelChange:
            {
                int sel = (int)Native.SendMessage(ctl, Native.CbGetCurSel, 0, 0);
                if (sel < 0 || sel >= r.Targets.Count) return;
                string t = r.Targets[sel];
                engine.Change(i, s => s.Target = t);
                RefreshRow(i);
                break;
            }
            case ColLevel when code == Native.EnChange:
                if (int.TryParse(Native.Text(ctl), out int lv) && lv > 0) engine.Change(i, s => s.Level = lv);
                break;
            case ColLevel when code == Native.EnKillFocus:
            {
                // เกินเลเวลที่มี = ใช้เลเวลสูงสุดที่มี
                var set = engine.Row(i).Setting;
                int have = engine.Find(set.Character)?.Skills.GetValueOrDefault(set.Skill) ?? 0;
                if (have > 0 && (set.Level <= 0 || set.Level > have)) engine.Change(i, s => s.Level = have);
                updating = true;
                Native.SetWindowText(ctl, engine.Row(i).Setting.Level > 0 ? engine.Row(i).Setting.Level.ToString() : "");
                updating = false;
                break;
            }
            case ColSecs when code == Native.EnChange:
                if (int.TryParse(Native.Text(ctl), out int sec) && sec > 0) engine.Change(i, s => s.Seconds = sec);
                break;
            case ColSecs when code == Native.EnKillFocus:
                updating = true;
                Native.SetWindowText(ctl, engine.Row(i).Setting.Seconds.ToString());
                updating = false;
                break;
            case ColOn when code == Native.BnClicked:
            {
                bool on = Native.SendMessage(ctl, Native.BmGetCheck, 0, 0) == 1;
                engine.Change(i, s => s.On = on);
                RefreshStatus(i);
                break;
            }
            case ColWalk when code == Native.BnClicked:
            {
                bool walk = Native.SendMessage(ctl, Native.BmGetCheck, 0, 0) == 1;
                engine.Change(i, s => s.Walk = walk);
                break;
            }
            case ColDelete when code == Native.BnClicked:
                engine.RemoveRow(i);
                Rebuild();
                break;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static nint WndProc(nint h, uint msg, nint w, nint l)
    {
        try { return instance is { } me ? me.Handle(h, msg, w, l) : Native.DefWindowProc(h, msg, w, l); }
        catch (Exception) { return Native.DefWindowProc(h, msg, w, l); }
    }
}
