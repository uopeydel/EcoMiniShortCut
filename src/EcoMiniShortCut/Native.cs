using System.Runtime.InteropServices;

namespace EcoMiniShortCut;

/// <summary>Win32 ที่โปรแกรมใช้ (LibraryImport = ใช้กับ Native AOT ได้)</summary>
static partial class Native
{
    // ---------------------------------------------------------------- process / memory
    public const int ProcessCreateThread = 0x0002, ProcessVmOperation = 0x0008, ProcessVmRead = 0x0010, ProcessVmWrite = 0x0020,
        ProcessQueryInformation = 0x0400, ProcessQueryLimited = 0x1000, Synchronize = 0x00100000;
    public const uint MemCommit = 0x1000, MemReserve = 0x2000, MemRelease = 0x8000, PageExecuteReadWrite = 0x40;

    [LibraryImport("kernel32.dll", SetLastError = true)] public static partial nint OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool CloseHandle(nint h);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool ReadProcessMemory(nint process, nint addr, byte* buffer, nint size, out nint read);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool WriteProcessMemory(nint process, nint addr, byte* buffer, nint size, out nint written);
    [LibraryImport("kernel32.dll", SetLastError = true)] public static partial nint VirtualAllocEx(nint process, nint addr, nint size, uint type, uint protect);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool VirtualFreeEx(nint process, nint addr, nint size, uint type);
    [LibraryImport("kernel32.dll", SetLastError = true)] public static partial nint CreateRemoteThread(nint process, nint attr, nint stack, nint start, nint param, uint flags, out uint tid);
    [LibraryImport("kernel32.dll")] public static partial uint WaitForSingleObject(nint h, uint ms);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetExitCodeThread(nint h, out uint code);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool FlushInstructionCache(nint process, nint addr, nint size);
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)] public static unsafe partial bool QueryFullProcessImageName(nint process, int flags, char* name, ref int size);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool AttachConsole(int pid);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, EntryPoint = "GetModuleHandleW")] public static partial nint GetModuleHandle(string? name);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, EntryPoint = "CreateMutexW")] public static partial nint CreateMutex(nint attr, [MarshalAs(UnmanagedType.Bool)] bool owner, string name);
    [LibraryImport("kernel32.dll")] public static partial int GetLastError();

    public const int ListModules32Bit = 0x01;
    [LibraryImport("psapi.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool EnumProcessModulesEx(nint process, nint* modules, int size, out int needed, int filter);
    [LibraryImport("psapi.dll", EntryPoint = "GetModuleBaseNameW")] public static unsafe partial int GetModuleBaseName(nint process, nint module, char* name, int size);

    // ---------------------------------------------------------------- windows
    public const uint WmDestroy = 0x0002, WmClose = 0x0010, WmSetFont = 0x0030, WmSetIcon = 0x0080, WmCommand = 0x0111, WmTimer = 0x0113,
        WmCtlColorStatic = 0x0138, WmGetMinMaxInfo = 0x0024;
    public const uint WsOverlapped = 0x00000000, WsCaption = 0x00C00000, WsSysMenu = 0x00080000, WsMinimizeBox = 0x00020000, WsVisible = 0x10000000,
        WsChild = 0x40000000, WsTabStop = 0x00010000, WsVScroll = 0x00200000, WsBorder = 0x00800000, WsClipChildren = 0x02000000;
    public const uint CbsDropDownList = 0x0003, EsNumber = 0x2000, EsCenter = 0x0001, EsAutoHScroll = 0x0080, BsAutoCheckBox = 0x0003, BsPushButton = 0, SsLeft = 0, SsEndEllipsis = 0x4000, SsNoPrefix = 0x80;
    public const uint WsExClientEdge = 0x00000200;
    public const uint CbAddString = 0x0143, CbResetContent = 0x014B, CbSetCurSel = 0x014E, CbGetCurSel = 0x0147, CbGetDroppedState = 0x0157, CbSetMinVisible = 0x1701;
    public const uint BmGetCheck = 0x00F0, BmSetCheck = 0x00F1;
    public const int CbnSelChange = 1, CbnDropDown = 7, EnKillFocus = 0x0200, EnChange = 0x0300, BnClicked = 0;
    public const int SwShow = 5;
    public const uint SmtoAbortIfHung = 0x0002, SmtoBlock = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    public struct WndClassEx
    {
        public int Size; public uint Style; public nint WndProc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Background;
        public nint MenuName, ClassName; public nint IconSm;
    }
    [StructLayout(LayoutKind.Sequential)] public struct Msg { public nint Hwnd; public uint Message; public nint WParam, LParam; public uint Time; public int X, Y; }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW")] public static partial ushort RegisterClassEx(ref WndClassEx wc);
    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    public static partial nint CreateWindowEx(uint exStyle, string className, string? title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")] public static partial nint DefWindowProc(nint hwnd, uint msg, nint w, nint l);
    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")] public static partial int GetMessage(out Msg msg, nint hwnd, uint min, uint max);
    [LibraryImport("user32.dll", EntryPoint = "IsDialogMessageW")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsDialogMessage(nint hwnd, ref Msg msg);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool TranslateMessage(ref Msg msg);
    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")] public static partial nint DispatchMessage(ref Msg msg);
    [LibraryImport("user32.dll")] public static partial void PostQuitMessage(int code);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool ShowWindow(nint hwnd, int cmd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool MoveWindow(nint hwnd, int x, int y, int w, int h, [MarshalAs(UnmanagedType.Bool)] bool repaint);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")] public static partial nint SendMessage(nint hwnd, uint msg, nint w, nint l);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW", StringMarshalling = StringMarshalling.Utf16)] public static partial nint SendMessageText(nint hwnd, uint msg, nint w, string l);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool PostMessage(nint hwnd, uint msg, nint w, nint l);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool EnableWindow(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool enable);
    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    public static partial nint SendMessageTimeout(nint hwnd, uint msg, nint w, nint l, uint flags, uint timeout, out nint result);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowTextW", StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetWindowText(nint hwnd, string text);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")] public static unsafe partial int GetWindowText(nint hwnd, char* buf, int max);
    [LibraryImport("user32.dll")] public static partial nint SetTimer(nint hwnd, nint id, uint ms, nint proc);
    [LibraryImport("user32.dll")] public static partial nint GetDC(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int ReleaseDC(nint hwnd, nint dc);
    [LibraryImport("user32.dll")] public static partial uint GetDpiForSystem();
    [LibraryImport("user32.dll", EntryPoint = "LoadCursorW")] public static partial nint LoadCursor(nint instance, nint id);
    [LibraryImport("user32.dll", EntryPoint = "LoadIconW")] public static partial nint LoadIcon(nint instance, nint id);
    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)] public static partial int MessageBox(nint hwnd, string text, string caption, uint type);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindow(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindowUnicode(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindowVisible(nint hwnd);
    [LibraryImport("user32.dll")] public static partial uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [LibraryImport("user32.dll")] public static partial nint GetWindow(nint hwnd, uint cmd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static unsafe partial bool EnumWindows(delegate* unmanaged[Stdcall]<nint, nint, int> proc, nint param);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool AdjustWindowRect(ref Rect rect, uint style, [MarshalAs(UnmanagedType.Bool)] bool menu);
    [LibraryImport("user32.dll")] public static partial int GetSysColor(int index);
    [LibraryImport("user32.dll")] public static partial nint GetSysColorBrush(int index);
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetWindowRect(nint hwnd, out Rect rect);
    [LibraryImport("user32.dll")] public static partial nint GetFocus();

    [LibraryImport("gdi32.dll", EntryPoint = "CreateFontW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateFont(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
    [LibraryImport("gdi32.dll")] public static partial int SetBkMode(nint dc, int mode);
    [LibraryImport("gdi32.dll")] public static partial int SetTextColor(nint dc, int color);

    /// <summary>ข้อความของหน้าต่าง / ช่องกรอก</summary>
    public static unsafe string Text(nint hwnd)
    {
        char* buf = stackalloc char[256];
        int n = GetWindowText(hwnd, buf, 256);
        return new string(buf, 0, Math.Max(0, n));
    }

    /// <summary>หน้าต่างหลักของ process (มองเห็น ไม่มีเจ้าของ; หลายตัว = ตัวแรก)</summary>
    public static unsafe nint MainWindow(int pid)
    {
        found = 0; wantPid = pid;
        EnumWindows(&EnumProc, 0);
        return found;
    }
    [ThreadStatic] static nint found;
    [ThreadStatic] static int wantPid;
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static int EnumProc(nint hwnd, nint param)
    {
        GetWindowThreadProcessId(hwnd, out int pid);
        if (pid != wantPid || !IsWindowVisible(hwnd) || GetWindow(hwnd, 4 /* GW_OWNER */) != 0) return 1;
        found = hwnd;
        return 0;
    }
}
