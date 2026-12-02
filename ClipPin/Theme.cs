using System.Windows;
using System.Windows.Media;

namespace ClipPin;

/// <summary>
/// 라이트/다크 색 전환. ZipRushTheme.xaml의 브러시
/// 를 새 색으로 갈아 끼우므로(모든 창이 DynamicResource로 참조) 열려 있는 창도 즉시 바뀐다. 기본 컨트롤(체크박스·스크롤바 등)은 ThemeMode로 맞춘다.
/// </summary>
static class Theme
{
    #region 팔레트

    /// <summary>키 → (라이트, 다크). 라이트 값은 ZipRushTheme.xaml과 같아야 한다.</summary>
    static readonly (string Key, string Light, string Dark)[] Colors =
    [
        ("NavyBrush",        "#1A1F40", "#1C1D3A"),
        ("NavyHoverBrush",   "#262C57", "#2A2C52"),
        ("NavyTextBrush",    "#B9BEDA", "#B9BEDA"),
        ("BgBrush",          "#F4F5FB", "#14152B"),
        ("CardBrush",        "#FFFFFF", "#1E1F3D"),
        ("LineBrush",        "#E3E6F0", "#30325A"),
        ("InkBrush",         "#14183B", "#F1F2FA"),
        ("MutedBrush",       "#8A8FA8", "#9096B8"),
        ("HoverBrush",       "#F1F3FB", "#272A52"),
        ("SelectBrush",      "#E6EAFB", "#2F3668"),
        ("DangerSoftBrush",  "#FDE9EA", "#4A2330"),
    ];

    #endregion

    #region 적용

    /// <summary>다크(true)/라이트(false)로 바꾼다. 앱 시작 때와 설정을 저장할 때 부른다.</summary>
    public static void Apply(bool dark)
    {
        var res = Application.Current.Resources;
        foreach (var (key, light, darkColor) in Colors)
            res[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? darkColor : light)); // DynamicResource라 새 브러시로 갈아 끼우면 즉시 반영
        Application.Current.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
    }

    #endregion
}
