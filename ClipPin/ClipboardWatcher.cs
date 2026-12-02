using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ClipPin;

/// <summary>
/// 클립보드 변경 알림을 받아 텍스트/이미지를 읽고 <see cref="Store"/>에 저장한다.
/// 일시정지, 우리가 쓴 변경, 제외 대상(표준 제외 포맷·제외 앱)은 저장하지 않는다.
///
/// 복사하는 프로그램과 사용자의 다른 작업을 방해하지 않도록 세 가지를 지킨다.
///  1) 변경 직후에 바로 읽지 않고 잠깐(SettleMs) 기다린다. 복사하는 쪽이 클립보드에 내용을 다 올릴 시간을 주고,
///     내용을 "필요할 때 만드는" 프로그램(엑셀·브라우저 등)이 복사 순간에 멈칫하지 않게 한다. 연속 복사는 마지막 것만 처리한다.
///  2) 읽기·변환·저장은 UI 스레드가 아니라 낮은 우선순위의 백그라운드 스레드에서 한다 (DB 기록만 UI 스레드에서).
///  3) 이미지는 클립보드에 PNG가 이미 있으면 그 바이트를 그대로 쓴다 (디코딩·재인코딩 없음, 클립보드 점유 시간도 최소).
/// </summary>
sealed class ClipboardWatcher(Store store, Settings settings)
{
    #region 상수와 상태

    const int MaxImageBytes = 20 * 1024 * 1024, MaxTextChars = 1_000_000;

    /// <summary>마지막 변경 알림 뒤 이만큼 조용해지면 읽는다 (밀리초).</summary>
    const int SettleMs = 250;

    /// <summary>비밀번호 관리자 등이 "저장하지 마세요"라고 표시하는 표준 포맷.</summary>
    static readonly uint ExcludeFormat = Native.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");

    /// <summary>브라우저·캡처 도구·오피스 등이 이미지와 함께 올리는 PNG 형식 (알파 채널 보존).</summary>
    static readonly uint PngFormat = Native.RegisterClipboardFormat("PNG");

    static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>true이면 수집하지 않는다 (트레이 메뉴의 일시정지).</summary>
    public bool Paused;

    /// <summary>우리가 직접 쓴 클립보드의 시퀀스 번호. 이하의 변경 알림은 무시한다.</summary>
    public uint IgnoreUpTo;

    DispatcherTimer? settleTimer;
    string? pendingSource;          // 가장 최근 변경을 일으킨 프로그램 (변경 순간에 기록: 0.25초 뒤엔 종료됐을 수 있다)
    readonly object gate = new();   // 읽기 작업은 한 번에 하나만

    /// <summary>한 번 읽은 결과. 저장은 UI 스레드에서 하므로 거기로 넘길 값만 담는다.</summary>
    sealed record Captured(string Kind, string? Text, string? ImagePath, string Hash, string? SecretKind = null);

    #endregion

    #region 변경 알림 (UI 스레드, 아주 가볍게)

    /// <summary>
    /// WM_CLIPBOARDUPDATE마다 호출. 저장할 대상인지만 가볍게 거르고 대기 타이머를 다시 시작한다.
    /// 거를 대상이면 이미 걸려 있던 타이머도 멈춘다. 그렇지 않으면 이 복사 직전의 허용된 복사가
    /// 타이머를 남겨 둔 채, 제외된 앱의 내용을 읽어 버릴 수 있다.
    /// </summary>
    public void OnChanged()
    {
        if (Paused || Native.GetClipboardSequenceNumber() <= IgnoreUpTo || Native.IsClipboardFormatAvailable(ExcludeFormat))
        {
            Timer.Stop();
            return;
        }

        var source = Owner();
        if (settings.IsExcluded(source))
        {
            Timer.Stop();
            return;
        }

        pendingSource = source;
        Timer.Stop();
        Timer.Start(); // 연속 변경은 마지막 것만 처리 (다시 시작하면 대기 시간이 처음부터)
    }

    DispatcherTimer Timer
    {
        get
        {
            if (settleTimer != null) return settleTimer;
            settleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(SettleMs) };
            settleTimer.Tick += (_, _) => { settleTimer.Stop(); StartCapture(); };
            return settleTimer;
        }
    }

    /// <summary>
    /// 대기가 끝나면 조건을 한 번 더 확인하고(그 사이 일시정지·우리 쪽 붙여넣기가 있었을 수 있다)
    /// 읽기 작업을 백그라운드 스레드로 넘긴다. 클립보드 API는 STA 스레드에서만 쓸 수 있어 STA로 만든다.
    /// </summary>
    void StartCapture()
    {
        if (Paused || Native.GetClipboardSequenceNumber() <= IgnoreUpTo || Native.IsClipboardFormatAvailable(ExcludeFormat)) return;

        var source = pendingSource;
        var worker = new Thread(() => CaptureWorker(source)) { IsBackground = true, Name = "ClipPin.Capture" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    #endregion

    #region 읽기 작업 (백그라운드 스레드)

    /// <summary>
    /// 클립보드를 읽어 저장 요청을 UI 스레드로 보낸다. 다른 프로세스가 클립보드를 점유 중이면 잠깐씩 쉬며 재시도한다.
    /// 여기서 난 오류가 앱을 끝내면 안 되므로 모두 삼킨다 (복사 한 건을 못 남기는 쪽이 낫다).
    /// </summary>
    void CaptureWorker(string? source)
    {
        try
        {
            lock (gate)
            {
                Native.BeginBackgroundMode();
                for (var i = 0; i < 5; i++)
                {
                    try
                    {
                        if (Read() is { } c) Save(c, source);
                        return;
                    }
                    catch (ExternalException) { Thread.Sleep(60); }
                }
            }
        }
        catch (Exception ex) { Debug.WriteLine("ClipPin 복사 기록 실패: " + ex); }
    }

    /// <summary>
    /// 클립보드 내용을 읽는다. 텍스트가 있으면 텍스트를 우선한다 (엑셀 등은 텍스트와 이미지를 함께 올린다).
    /// 이미지는 PNG 형식이 있으면 그대로, 없으면 비트맵을 읽어 PNG로 인코딩한다. 한도를 넘으면 null.
    /// </summary>
    Captured? Read()
    {
        if (Clipboard.ContainsText())
        {
            var t = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(t) || t.Length > MaxTextChars) return null;
            // 비밀값 검사는 여기(백그라운드 스레드)에서 한다. 정규식 몇 개와 문자열 통계라 1ms도 안 걸린다
            var secret = settings.DetectSecrets ? SecretDetector.Detect(t) : null;
            return new Captured("text", t, null, Hash("t" + t), secret);
        }

        // 1순위: PNG 형식 그대로 (가장 빠르고 알파가 보존된다)
        if (Native.IsClipboardFormatAvailable(PngFormat))
        {
            var png = Native.ReadClipboardBytes(PngFormat, MaxImageBytes, out var tooLarge);
            if (tooLarge) return null;
            if (png != null && png.AsSpan().StartsWith(PngSignature)) return SaveImageFile(png);
        }

        // 2순위: 비트맵을 읽어 PNG로 인코딩
        if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } bmp)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.Length > MaxImageBytes ? null : SaveImageFile(ms.ToArray());
        }
        return null;
    }

    /// <summary>PNG 바이트를 파일로 둔다. 파일명 = 내용 해시라 같은 이미지는 한 번만 저장된다.</summary>
    static Captured SaveImageFile(byte[] png)
    {
        var hash = Hash(png);
        var path = Path.Combine(Store.ImageDir, hash + ".png");
        if (!File.Exists(path)) File.WriteAllBytes(path, png);
        return new Captured("image", null, path, hash);
    }

    /// <summary>읽은 결과를 DB에 기록하도록 UI 스레드로 넘긴다 (DB 연결은 UI 스레드에서만 쓴다).</summary>
    void Save(Captured c, string? source) =>
        Application.Current?.Dispatcher.BeginInvoke(() => store.Add(c.Kind, c.Text, c.ImagePath, c.Hash, source, c.SecretKind));

    #endregion

    #region 도우미

    static string Hash(string s) => Hash(Encoding.UTF8.GetBytes(s));
    static string Hash(byte[] b) => Convert.ToHexString(SHA1.HashData(b));

    /// <summary>클립보드를 소유한 프로세스 이름. 알 수 없으면 null.</summary>
    static string? Owner()
    {
        try
        {
            Native.GetWindowThreadProcessId(Native.GetClipboardOwner(), out var pid);
            if (pid == 0) return null;
            // 가벼운 방식을 먼저 쓰고, 권한이 없는 프로세스(관리자 권한 앱)만 예전 방식으로 알아낸다
            return Native.ProcessName(pid) ?? Process.GetProcessById((int)pid).ProcessName;
        }
        catch { return null; } // 소유 프로세스가 이미 종료됐을 수 있음
    }

    #endregion
}
