using System.Windows.Interop;

namespace ClipPin;

/// <summary>화면에 없는 메시지 전용 창: 클립보드 변경과 전역 핫키를 받는다.</summary>
sealed class MessageWindow : IDisposable
{
    #region 이벤트와 필드

    public event Action? ClipboardChanged;
    public event Action? HotKeyPressed;

    readonly HwndSource src;

    #endregion

    #region 생성과 해제

    public MessageWindow()
    {
        // HWND_MESSAGE(-3) 부모 = 메시지 전용 창
        src = new HwndSource(new HwndSourceParameters("ClipPinMsg") { ParentWindow = new IntPtr(-3) });
        src.AddHook(Proc);
        Native.AddClipboardFormatListener(src.Handle);
    }

    public void Dispose()
    {
        Native.RemoveClipboardFormatListener(src.Handle);
        Native.UnregisterHotKey(src.Handle, 1);
        src.Dispose();
    }

    #endregion

    #region 핫키와 메시지 처리

    /// <summary>기존 핫키를 해제하고 새로 등록. 실패하면 false (다른 프로그램이 사용 중).</summary>
    public bool RegisterHotKey(uint modifiers, uint vk)
    {
        Native.UnregisterHotKey(src.Handle, 1);
        return Native.RegisterHotKey(src.Handle, 1, modifiers | 0x4000 /*NOREPEAT: 누르고 있어도 한 번만*/, vk);
    }

    /// <summary>창 메시지를 이벤트로 변환한다.</summary>
    IntPtr Proc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == Native.WM_CLIPBOARDUPDATE) ClipboardChanged?.Invoke();
        else if (msg == Native.WM_HOTKEY) HotKeyPressed?.Invoke();
        return IntPtr.Zero;
    }

    #endregion
}
