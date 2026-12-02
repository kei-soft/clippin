using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using H.NotifyIcon;

namespace ClipPin;

/// <summary>
/// 진입점. 서비스(저장소·감시기·팝업)를 만들어 연결하고 트레이 아이콘을 띄운다.
/// 창은 없고 트레이에 상주하므로 ShutdownMode는 OnExplicitShutdown이다 (App.xaml).
/// </summary>
public partial class App : Application
{
    #region 필드

    Store? store;             // 설정 변경 때 비밀 항목 만료 시각을 다시 계산하려고 들고 있는다
    Mutex? single;            // 중복 실행 방지
    MessageWindow? msg;       // 클립보드 변경·핫키 수신
    TaskbarIcon? tray;
    SettingsWindow? settingsWin; // 열려 있는 설정창 (중복 열기 방지)

    #endregion

    #region 시작과 종료

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 이미 실행 중이면 조용히 종료 (전역 핫키·클립보드 리스너가 둘이 되면 안 된다)
        single = new Mutex(true, "ClipPin.SingleInstance", out var first);
        if (!first) { Shutdown(); return; }

        // 서비스 생성과 연결
        var settings = Settings.Load();
        Theme.Apply(settings.DarkMode);
        var store = this.store = new Store(settings);
        store.RefreshExpiry(); // 지난 비밀 항목을 지우고 다음 만료 타이머를 건다
        var watcher = new ClipboardWatcher(store, settings);
        var popup = new PopupWindow(store, watcher, settings);

        msg = new MessageWindow();
        msg.ClipboardChanged += watcher.OnChanged;
        msg.HotKeyPressed += popup.Toggle;
        popup.SettingsRequested += () => OpenSettings(settings);
        if (!msg.RegisterHotKey(settings.HotkeyMods, settings.HotkeyVk))
            MessageBox.Show($"{Settings.Format(settings.HotkeyMods, settings.HotkeyVk)} 핫키를 등록하지 못했습니다. 다른 프로그램이 사용 중입니다.\n트레이 아이콘 클릭이나 설정에서 다른 단축키를 지정하세요.", "ClipPin");

        tray = CreateTray(settings, watcher, popup);

        // 개발 중 확인용 실행 옵션
        if (e.Args.Contains("--show")) popup.Toggle();
        if (e.Args.Contains("--settings")) Dispatcher.BeginInvoke(() => OpenSettings(settings));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        msg?.Dispose();
        single?.Dispose();
        base.OnExit(e);
    }

    #endregion

    #region 트레이

    /// <summary>트레이 아이콘과 우클릭 메뉴(열기/일시정지/설정/종료)를 만든다. 좌클릭은 팝업 토글.</summary>
    TaskbarIcon CreateTray(Settings settings, ClipboardWatcher watcher, PopupWindow popup)
    {
        var pause = new MenuItem { Header = "일시정지", IsCheckable = true };
        pause.Click += (_, _) => watcher.Paused = pause.IsChecked;
        var open = new MenuItem { Header = "열기" };
        open.Click += (_, _) => popup.Toggle();
        var config = new MenuItem { Header = "설정" };
        config.Click += (_, _) => OpenSettings(settings);
        var quit = new MenuItem { Header = "종료" };
        quit.Click += (_, _) => Shutdown();

        var iconUri = new Uri("pack://application:,,,/app.ico");
        var icon = new TaskbarIcon
        {
            Icon = new Icon(GetResourceStream(iconUri).Stream, new System.Drawing.Size(32, 32)),
            ToolTipText = $"ClipPin ({Settings.Format(settings.HotkeyMods, settings.HotkeyVk)})",
            ContextMenu = new ContextMenu { Items = { open, pause, config, new Separator(), quit } },
            NoLeftClickDelay = true,
        };
        icon.TrayLeftMouseUp += (_, _) => popup.Toggle();
        icon.ForceCreate();
        return icon;
    }

    #endregion

    #region 설정

    /// <summary>
    /// 설정창을 모달로 연다. 저장하면 파일에 쓰고, 단축키가 바뀌었으면 새로 등록한다.
    /// 새 단축키를 등록하지 못하면(다른 프로그램이 사용 중) 이전 단축키로 되돌린다.
    /// </summary>
    void OpenSettings(Settings settings)
    {
        if (settingsWin != null) { settingsWin.Activate(); return; }

        var (oldMods, oldVk) = (settings.HotkeyMods, settings.HotkeyVk);
        settingsWin = new SettingsWindow(settings);
        var ok = settingsWin.ShowDialog() == true;
        settingsWin = null;
        if (!ok) return;

        if ((oldMods, oldVk) != (settings.HotkeyMods, settings.HotkeyVk) && !msg!.RegisterHotKey(settings.HotkeyMods, settings.HotkeyVk))
        {
            MessageBox.Show($"{Settings.Format(settings.HotkeyMods, settings.HotkeyVk)} 는 다른 프로그램이 사용 중입니다. 이전 단축키를 유지합니다.", "ClipPin");
            (settings.HotkeyMods, settings.HotkeyVk) = (oldMods, oldVk);
            msg.RegisterHotKey(oldMods, oldVk); // RegisterHotKey가 기존 등록을 해제하므로 되살린다
        }
        settings.Save();
        Theme.Apply(settings.DarkMode);
        store?.RefreshExpiry(); // "비밀 항목 자동 삭제" 시간이 바뀌었을 수 있다
        tray!.ToolTipText = $"ClipPin ({Settings.Format(settings.HotkeyMods, settings.HotkeyVk)})";
    }

    #endregion
}
