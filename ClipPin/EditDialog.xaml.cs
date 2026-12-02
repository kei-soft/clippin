using System.Windows;

namespace ClipPin;

/// <summary>고정 항목의 그룹 이름을 입력받는 작은 대화상자. 확인하면 DialogResult가 true다.</summary>
public partial class EditDialog : Window
{
    /// <summary>입력된 그룹 이름. 비어 있으면 저장 시 NULL(기본 그룹)로 처리된다.</summary>
    public string GroupText => GroupCombo.Text;

    /// <param name="groups">입력칸의 선택지(기존 그룹 이름).</param>
    internal EditDialog(string? group, IEnumerable<string> groups)
    {
        InitializeComponent();
        GroupCombo.ItemsSource = groups;
        GroupCombo.Text = group ?? "";
        Loaded += (_, _) => GroupCombo.Focus();
    }

    void OnOk(object s, RoutedEventArgs e) => DialogResult = true;
}
