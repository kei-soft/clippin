using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ClipPin;

/// <summary>선택한 항목을 클립보드에 올리고 대상 창에 붙여넣는다.</summary>
static class Paster
{
    #region 붙여넣기

    /// <summary>항목을 클립보드에 올리고 target 창에 Ctrl+V를 보낸다.</summary>
    public static async Task Paste(ClipItem it, IntPtr target, ClipboardWatcher watcher)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                if (it.Kind == "text") Clipboard.SetText(it.Text!);
                else Clipboard.SetImage(Load(it.ImagePath!));
                break;
            }
            catch (ExternalException) when (i < 5) { await Task.Delay(50); } // 클립보드 점유 중이면 재시도
        }
        // await 없이 바로 기록해야 우리가 쓴 변경 알림만 걸러진다
        watcher.IgnoreUpTo = Native.GetClipboardSequenceNumber();

        // 팝업이 닫히고 대상 창이 포커스를 되찾을 시간을 준다
        await Task.Delay(60);
        if (target != IntPtr.Zero) Native.SetForegroundWindow(target);
        await Task.Delay(60);
        Native.SendCtrlV(); // ponytail: 관리자 권한 창에는 UIPI 때문에 전달 안 됨 (클립보드에는 올라가 있음)
    }

    #endregion

    #region 이미지 로드

    /// <summary>PNG 파일을 메모리로 읽는다. OnLoad로 파일 잠금을 바로 푼다.</summary>
    static BitmapImage Load(string path)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.UriSource = new Uri(path);
        b.EndInit();
        b.Freeze();
        return b;
    }

    #endregion
}
