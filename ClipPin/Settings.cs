using System.IO;
using System.Text.Json;
using System.Windows.Input;
using Microsoft.Win32;

namespace ClipPin;

/// <summary>사용자 설정. %APPDATA%\ClipPin\settings.json에 저장한다.</summary>
sealed class Settings
{
    #region 설정 값

    /// <summary>호출 단축키의 수정키 비트: Alt=1, Ctrl=2, Shift=4, Win=8 (RegisterHotKey와 동일).</summary>
    public uint HotkeyMods { get; set; } = 0x2 | 0x4;
    /// <summary>호출 단축키의 가상 키 코드. 기본 V → Ctrl+Shift+V.</summary>
    public uint HotkeyVk { get; set; } = 0x56;
    /// <summary>고정이 아닌 항목 보관 개수.</summary>
    public int KeepRecent { get; set; } = 200;
    /// <summary>팝업 크기(DIP). 사용자가 조절하면 닫을 때 저장한다.</summary>
    public double PopupWidth { get; set; } = 540;
    public double PopupHeight { get; set; } = 580;
    /// <summary>다크 모드 사용 여부.</summary>
    public bool DarkMode { get; set; }
    /// <summary>팝업 글자 배율 (1 = 보통).</summary>
    public double FontScale { get; set; } = 1.0;
    /// <summary>복사한 텍스트에서 비밀값(키·토큰·비밀번호·카드번호 등)을 자동으로 찾아 가리고 보호할지.</summary>
    public bool DetectSecrets { get; set; } = true;
    /// <summary>고정하지 않은 비밀 항목을 복사한 지 이 시간(분)이 지나면 자동 삭제. 0이면 자동 삭제 안 함.</summary>
    public int SecretExpireMinutes { get; set; } = 10;
    /// <summary>접어 둔 고정 그룹의 머리글 이름. 다음에 열 때도 접힌 채로 보인다.</summary>
    public List<string> CollapsedGroups { get; set; } = [];
    /// <summary>기록하지 않을 앱의 프로세스 이름 (확장자 없이).</summary>
    public List<string> ExcludeApps { get; set; } = [];

    #endregion

    #region 저장과 불러오기

    static string FilePath => Path.Combine(Store.Dir, "settings.json");

    /// <summary>파일이 없거나 손상됐으면 기본값을 돌려준다.</summary>
    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Store.Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    #endregion

    #region 도우미

    /// <summary>제외 앱 목록에 있는 프로세스인지 (대소문자 무시).</summary>
    public bool IsExcluded(string? app) =>
        app != null && ExcludeApps.Any(a => string.Equals(a, app, StringComparison.OrdinalIgnoreCase));

    /// <summary>단축키를 "Ctrl+Shift+V" 형태의 표시 문자열로 만든다.</summary>
    public static string Format(uint mods, uint vk)
    {
        var parts = new List<string>();
        if ((mods & 8) != 0) parts.Add("Win");
        if ((mods & 2) != 0) parts.Add("Ctrl");
        if ((mods & 1) != 0) parts.Add("Alt");
        if ((mods & 4) != 0) parts.Add("Shift");
        parts.Add(KeyInterop.KeyFromVirtualKey((int)vk).ToString());
        return string.Join("+", parts);
    }

    #endregion
}

/// <summary>로그인 시 자동 실행 (HKCU Run 키).</summary>
static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>등록 여부. 설정하면 현재 실행 중인 exe 경로를 등록(또는 제거)한다.</summary>
    public static bool Enabled
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("ClipPin") != null; }
        set
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)!;
            if (value) k.SetValue("ClipPin", $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue("ClipPin", throwOnMissingValue: false);
        }
    }
}
