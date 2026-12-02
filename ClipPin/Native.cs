using System.Runtime.InteropServices;

namespace ClipPin;

/// <summary>Win32 API 호출 모음 (user32). WPF만으로는 할 수 없는 전역 기능을 여기서 처리한다.</summary>
static class Native
{
    #region 메시지 상수

    public const int WM_CLIPBOARDUPDATE = 0x031D, WM_HOTKEY = 0x0312;

    #endregion

    #region 클립보드

    /// <summary>클립보드가 바뀔 때 WM_CLIPBOARDUPDATE를 받도록 등록/해제.</summary>
    [DllImport("user32")] public static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32")] public static extern bool RemoveClipboardFormatListener(IntPtr h);

    /// <summary>클립보드가 바뀔 때마다 오르는 번호. 우리가 쓴 변경을 구분하는 데 쓴다.</summary>
    [DllImport("user32")] public static extern uint GetClipboardSequenceNumber();

    /// <summary>현재 클립보드를 소유한 창 (복사한 프로그램을 알아내기 위함).</summary>
    [DllImport("user32")] public static extern IntPtr GetClipboardOwner();

    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern uint RegisterClipboardFormat(string f);
    [DllImport("user32")] public static extern bool IsClipboardFormatAvailable(uint f);

    [DllImport("user32")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32")] static extern bool CloseClipboard();
    [DllImport("user32")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32")] static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32")] static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32")] static extern UIntPtr GlobalSize(IntPtr h);

    /// <summary>
    /// 클립보드의 한 형식을 바이트 그대로 읽는다. 클립보드를 여는 시간을 메모리 복사 한 번으로 줄이는 것이 목적이라
    /// (변환·디코딩은 닫은 뒤에 한다) WPF의 Clipboard 대신 직접 연다.
    /// 그 형식이 없으면 null. maxBytes보다 크면 읽지 않고 tooLarge를 true로 돌려준다.
    /// 다른 프로그램이 클립보드를 쓰고 있어 열지 못하면 ExternalException을 던진다 (호출한 쪽이 잠깐 뒤 재시도).
    /// </summary>
    public static byte[]? ReadClipboardBytes(uint format, long maxBytes, out bool tooLarge)
    {
        tooLarge = false;
        if (!OpenClipboard(IntPtr.Zero)) throw new ExternalException("클립보드를 열 수 없습니다 (다른 프로그램이 사용 중)");
        try
        {
            var h = GetClipboardData(format);
            if (h == IntPtr.Zero) return null;
            var size = (long)GlobalSize(h);
            if (size > maxBytes) { tooLarge = true; return null; }
            var p = GlobalLock(h);
            if (p == IntPtr.Zero) return null;
            try
            {
                var bytes = new byte[size];
                Marshal.Copy(p, bytes, 0, (int)size);
                return bytes;
            }
            finally { GlobalUnlock(h); }
        }
        finally { CloseClipboard(); }
    }

    #endregion

    #region 전역 핫키

    [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr h, int id);

    #endregion

    #region 창·프로세스·커서

    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);

    [DllImport("kernel32", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool QueryFullProcessImageName(IntPtr process, uint flags, char[] name, ref uint size);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);

    /// <summary>
    /// 프로세스 이름(확장자 없는 exe 이름). 해당 프로세스 하나만 조회하므로 가볍다
    /// (Process.GetProcessById(...).ProcessName은 전체 프로세스 목록을 만들어 약 7배 느리다).
    /// 권한이 없어 열 수 없으면(관리자 권한으로 실행 중인 앱 등) null.
    /// </summary>
    public static string? ProcessName(uint pid)
    {
        var h = OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var buf = new char[1024];
            var n = (uint)buf.Length;
            return QueryFullProcessImageName(h, 0, buf, ref n)
                ? System.IO.Path.GetFileNameWithoutExtension(new string(buf, 0, (int)n))
                : null;
        }
        finally { CloseHandle(h); }
    }

    [DllImport("user32")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    /// <summary>p가 속한 모니터의 작업 영역(픽셀, 작업표시줄 제외).</summary>
    public static RECT WorkAreaAt(POINT p)
    {
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromPoint(p, 2 /*NEAREST*/), ref mi);
        return mi.rcWork;
    }

    #endregion

    #region 스레드 우선순위

    [DllImport("kernel32")] static extern IntPtr GetCurrentThread();
    [DllImport("kernel32")] static extern bool SetThreadPriority(IntPtr thread, int priority);

    /// <summary>
    /// 지금 스레드를 "백그라운드 모드"로 바꾼다: CPU뿐 아니라 디스크·메모리 우선순위도 낮아져서,
    /// 복사 내용을 저장하는 일이 사용자가 하는 다른 작업(디스크 포함)과 다투지 않는다. 스레드가 끝나면 저절로 풀린다.
    /// </summary>
    public static void BeginBackgroundMode() => SetThreadPriority(GetCurrentThread(), 0x00010000 /*THREAD_MODE_BACKGROUND_BEGIN*/);

    #endregion

    #region 키 입력 전송 (SendInput)

    [DllImport("user32")] static extern uint SendInput(uint n, INPUT[] i, int size);

    // SendInput 구조체. 크기가 실제 INPUT과 같아야 하므로 MOUSEINPUT도 정의해 union 크기를 맞춘다.
    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }

    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public InputUnion u; }

    /// <summary>키보드 입력 하나. up이 true면 키를 뗀 이벤트.</summary>
    static INPUT Key(ushort vk, bool up)
    {
        var i = new INPUT { type = 1 /*KEYBOARD*/ };
        i.u.ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? 2u /*KEYUP*/ : 0u };
        return i;
    }

    /// <summary>현재 전경 창에 Ctrl+V를 보낸다.</summary>
    public static void SendCtrlV()
    {
        var inputs = new[] { Key(0x11 /*CTRL*/, false), Key(0x56 /*V*/, false), Key(0x56, true), Key(0x11, true) };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    #endregion
}
