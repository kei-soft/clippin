using System.Windows;
using System.Windows.Input;

namespace ClipPin;

/// <summary>설정창. 저장하면 전달받은 <see cref="Settings"/> 객체를 직접 고치고 DialogResult가 true다.</summary>
public partial class SettingsWindow : Window
{
    #region 필드와 생성

    readonly Settings settings;
    /// <summary>글자 크기 콤보 순서와 같은 배율 (작게/보통/크게/아주 크게).</summary>
    static readonly double[] Scales = [0.9, 1.0, 1.2, 1.4];
    uint mods, vk; // 입력 중인 단축키 (저장 전까지는 settings에 반영하지 않음)

    internal SettingsWindow(Settings settings)
    {
        InitializeComponent();
        this.settings = settings;
        (mods, vk) = (settings.HotkeyMods, settings.HotkeyVk);
        HotkeyBox.Text = Settings.Format(mods, vk);
        KeepBox.Text = settings.KeepRecent.ToString();
        ExcludeBox.Text = string.Join(", ", settings.ExcludeApps);
        DetectCheck.IsChecked = settings.DetectSecrets;
        ExpireBox.Text = settings.SecretExpireMinutes.ToString();
        DarkCheck.IsChecked = settings.DarkMode;
        ScaleCombo.SelectedIndex = Array.FindIndex(Scales, s => Math.Abs(s - settings.FontScale) < 0.05) is var i and >= 0 ? i : 1;
        StartupCheck.IsChecked = Startup.Enabled;
    }

    #endregion

    #region 단축키 입력

    /// <summary>단축키 칸에서 누른 키 조합을 그대로 캡처한다. 글자는 입력되지 않는다.</summary>
    void OnHotkeyKey(object s, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key; // Alt 조합은 SystemKey로 온다
        if (key is Key.None or Key.System or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return; // 수정키만 누른 상태는 무시

        var m = Keyboard.Modifiers;
        uint newMods = 0;
        if (m.HasFlag(ModifierKeys.Alt)) newMods |= 1;
        if (m.HasFlag(ModifierKeys.Control)) newMods |= 2;
        if (m.HasFlag(ModifierKeys.Shift)) newMods |= 4;
        if (m.HasFlag(ModifierKeys.Windows)) newMods |= 8;
        if (newMods == 0) return; // 수정키 없는 핫키는 일반 타이핑을 가로채므로 금지

        (mods, vk) = (newMods, (uint)KeyInterop.VirtualKeyFromKey(key));
        HotkeyBox.Text = Settings.Format(mods, vk);
    }

    #endregion

    #region 저장

    /// <summary>입력값을 검사해 설정에 반영한다. 보관 개수나 자동 삭제 시간이 잘못되면 저장하지 않고 안내한다.</summary>
    void OnSave(object s, RoutedEventArgs e)
    {
        if (!int.TryParse(KeepBox.Text, out var keep) || keep < 10)
        {
            MessageBox.Show("보관 개수는 10 이상의 숫자여야 합니다.", "ClipPin");
            return;
        }
        if (!int.TryParse(ExpireBox.Text, out var expire) || expire is < 0 or > 10080)
        {
            MessageBox.Show("비밀 항목 자동 삭제 시간은 0~10080분(7일) 사이의 숫자여야 합니다. 0이면 자동 삭제하지 않습니다.", "ClipPin");
            return;
        }
        (settings.HotkeyMods, settings.HotkeyVk, settings.KeepRecent) = (mods, vk, keep);
        (settings.DetectSecrets, settings.SecretExpireMinutes) = (DetectCheck.IsChecked == true, expire);
        // 제외 앱: 쉼표로 나누고 공백·".exe"를 떼어 프로세스 이름만 남긴다
        settings.ExcludeApps = ExcludeBox.Text
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(a => a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a[..^4] : a)
            .ToList();
        settings.DarkMode = DarkCheck.IsChecked == true;
        settings.FontScale = Scales[Math.Max(0, ScaleCombo.SelectedIndex)];
        Startup.Enabled = StartupCheck.IsChecked == true;
        DialogResult = true;
    }

    #endregion
}
