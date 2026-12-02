using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace ClipPin;

/// <summary>
/// 단축키로 호출하는 클립보드 목록 팝업. 창은 한 번만 만들고 Show/Hide로 재사용한다.
/// 바깥을 클릭해도 닫히지 않고(X 버튼·Esc·단축키로 닫음), 끌어서 옮기고 가장자리로 크기를 조절한다.
/// 목록은 위의 "고정" 영역(항상 보임, 그룹별로 접고 펼 수 있음)과 아래의 "최근" 목록(스크롤)으로 나뉜다.
/// 검색, 항목 선택, 고정·그룹·삭제, 붙여넣기를 키보드와 마우스로 처리한다.
/// </summary>
public partial class PopupWindow : Window
{
    #region 필드와 생성

    readonly Store store;
    readonly ClipboardWatcher watcher;
    readonly Settings settings;
    readonly ObservableCollection<ClipItem> pinnedItems = [], recentItems = [];
    IntPtr target;   // 붙여넣을 대상 창: 열 때의 전경 창, 이후 팝업에서 다른 프로그램으로 옮겨 간 경우 그 창
    bool searching;  // 지금 목록이 검색 결과인지. 검색 중에는 접어 둔 그룹도 모두 펼쳐서 보여 준다

    /// <summary>사이드바의 설정 버튼. 설정창은 App이 연다.</summary>
    public event Action? SettingsRequested;

    /// <summary>선택된 항목. 고정 목록과 최근 목록 중 한쪽에만 선택이 있다.</summary>
    ClipItem? Current => PinnedList.SelectedItem as ClipItem ?? RecentList.SelectedItem as ClipItem;

    internal PopupWindow(Store store, ClipboardWatcher watcher, Settings settings)
    {
        InitializeComponent();
        (this.store, this.watcher, this.settings) = (store, watcher, settings);
        VersionText.Text = "v" + (System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0");
        PinnedList.ItemsSource = pinnedItems;
        RecentList.ItemsSource = recentItems;
        // Group 값이 같은 고정 항목끼리 한 그룹(접고 펴는 단위)으로 묶는다
        CollectionViewSource.GetDefaultView(pinnedItems).GroupDescriptions.Add(new PropertyGroupDescription(nameof(ClipItem.Group)));
        BuildItemMenu();
        IsVisibleChanged += (_, e) => { if (e.NewValue is false) SaveSize(); };
        // 팝업이 열려 있는 채로 비밀 항목이 만료되면 목록에서 바로 사라지게 한다
        store.SecretsExpired += () => { if (IsVisible) Reload(); };
    }

    #endregion

    #region 표시·위치·크기

    /// <summary>
    /// 단축키/트레이 동작. 닫혀 있으면 현재 전경 창을 기억한 뒤 커서 근처에 연다.
    /// 열려 있는데 비활성이면 앞으로 가져오고, 활성 상태면 닫는다.
    /// </summary>
    public void Toggle()
    {
        if (IsVisible)
        {
            if (IsActive) { Hide(); return; }
            RememberTarget();
            Activate();
            Search.Focus();
            return;
        }

        RememberTarget();
        Width = Math.Max(MinWidth, settings.PopupWidth);
        Height = Math.Max(MinHeight, settings.PopupHeight);
        Main.LayoutTransform = new ScaleTransform(settings.FontScale, settings.FontScale); // 설정의 글자 크기
        UpdateThemeButton(); // 설정창에서 바꿨을 수도 있어 열 때마다 맞춘다
        Search.Text = "";
        Reload(pick: Pick.FirstRecent);
        PlaceNearCursor();
        Show();
        Activate();
        Search.Focus();
    }

    /// <summary>마우스 커서가 있는 모니터의 작업 영역 안에서 커서 근처에 배치한다.</summary>
    void PlaceNearCursor()
    {
        Native.GetCursorPos(out var p);
        var wa = Native.WorkAreaAt(p);
        var dpi = VisualTreeHelper.GetDpi(this);
        // 클램프는 픽셀 단위로 하고, 마지막에 DIP로 변환
        double w = Width * dpi.DpiScaleX, h = Height * dpi.DpiScaleY;
        double x = Math.Clamp(p.X - w / 2, wa.Left, Math.Max(wa.Left, wa.Right - w));
        double y = Math.Clamp(p.Y - 20, wa.Top, Math.Max(wa.Top, wa.Bottom - h));
        Left = x / dpi.DpiScaleX;
        Top = y / dpi.DpiScaleY;
    }

    /// <summary>사용자가 조절한 크기를 설정에 저장한다 (창이 닫힐 때). 바뀐 게 없으면 쓰지 않는다.</summary>
    void SaveSize()
    {
        if (Math.Abs(ActualWidth - settings.PopupWidth) < 1 && Math.Abs(ActualHeight - settings.PopupHeight) < 1) return;
        (settings.PopupWidth, settings.PopupHeight) = (ActualWidth, ActualHeight);
        settings.Save();
    }

    /// <summary>카드 높이의 60%까지만 고정 영역이 차지한다. 그보다 많으면 고정 영역 안에서 따로 스크롤된다.</summary>
    void OnCardSizeChanged(object s, SizeChangedEventArgs e) =>
        PinnedList.MaxHeight = Math.Max(110, Card.ActualHeight * 0.6);

    /// <summary>
    /// 붙여넣을 대상 창을 지금의 전경 창으로 갱신한다. 우리 프로세스의 창(그룹 창 등)은 대상이 아니다.
    /// </summary>
    void RememberTarget()
    {
        var fg = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(fg, out var pid);
        if (fg != IntPtr.Zero && pid != Environment.ProcessId) target = fg;
    }

    /// <summary>
    /// 다른 프로그램으로 포커스가 옮겨 가도 팝업은 그대로 둔다. 대신 그 창을 붙여넣을 대상으로 기억한다.
    /// </summary>
    void OnDeactivated(object? s, EventArgs e) { if (IsVisible) RememberTarget(); }

    // 테두리 없는 창이라 사이드바·제목 영역을 잡고 끌어서 옮긴다
    void OnDrag(object s, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); }

    void OnCloseClick(object s, RoutedEventArgs e) => Hide();

    #endregion

    #region 목록 갱신

    /// <summary>Reload 뒤에 어떤 항목을 선택할지.</summary>
    enum Pick { Keep, FirstRecent, FirstVisible }

    /// <summary>
    /// DB에서 목록을 다시 읽어 고정/최근 목록으로 나눈다.
    /// 선택은 keepId가 있으면 그 항목, 없으면 pick에 따른다
    /// (Keep: 이전 위치 근처, FirstRecent: 가장 최근 항목 = 열자마자 Enter로 붙여넣기, FirstVisible: 화면 맨 위 항목).
    /// </summary>
    void Reload(long? keepId = null, Pick pick = Pick.Keep)
    {
        var before = VisibleItems().ToList();
        var idx = before.FindIndex(i => i.Id == Current?.Id);

        pinnedItems.Clear();
        recentItems.Clear();
        foreach (var i in store.List(Search.Text)) (i.Pinned ? pinnedItems : recentItems).Add(i);

        // 검색을 시작하거나 끝내면 그룹 머리글을 새로 만들어, 접힘 상태가 검색 여부에 맞게 다시 적용되게 한다
        var nowSearching = Search.Text.Length > 0;
        if (nowSearching != searching)
        {
            searching = nowSearching;
            PinnedList.ItemsSource = null;
            PinnedList.ItemsSource = pinnedItems;
        }

        Summary.Text = searching
            ? $"검색 결과 {pinnedItems.Count + recentItems.Count}개"
            : $"고정 {pinnedItems.Count}개 · 최근 {recentItems.Count}개";
        PinnedArea.Visibility = pinnedItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentHeader.Visibility = recentItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = pinnedItems.Count + recentItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var seq = VisibleItems().ToList();
        ClipItem? sel;
        if (keepId is { } id && seq.FirstOrDefault(i => i.Id == id) is { } kept) sel = kept;
        else if (pick == Pick.FirstRecent) sel = recentItems.FirstOrDefault() ?? seq.FirstOrDefault();
        else if (pick == Pick.FirstVisible || idx < 0) sel = seq.FirstOrDefault();
        else sel = seq.Count > 0 ? seq[Math.Min(idx, seq.Count - 1)] : null;
        Select(sel);
        UpdateRailButtons(); // 같은 항목이 다시 선택돼 선택 변경 이벤트가 없을 때도 버튼 상태를 맞춘다
    }

    /// <summary>검색어가 바뀔 때마다 목록을 필터링한다. 창 로드 전의 초기 이벤트는 무시한다.</summary>
    void OnSearch(object s, TextChangedEventArgs e) { if (IsLoaded) Reload(pick: Pick.FirstVisible); }

    #endregion

    #region 선택과 이동

    bool IsCollapsed(string group) => !searching && settings.CollapsedGroups.Contains(group);

    /// <summary>화면에 보이는 순서의 항목들: 펼쳐진 그룹의 고정 항목(그룹 순서대로) → 최근 항목.</summary>
    IEnumerable<ClipItem> VisibleItems() =>
        CollectionViewSource.GetDefaultView(pinnedItems).Cast<ClipItem>().Where(i => !IsCollapsed(i.Group)).Concat(recentItems);

    /// <summary>항목을 선택한다. null이면 선택을 모두 지운다.</summary>
    void Select(ClipItem? it)
    {
        if (it == null) { PinnedList.SelectedItem = null; RecentList.SelectedItem = null; return; }
        var list = it.Pinned ? PinnedList : RecentList;
        list.SelectedItem = it;
        list.ScrollIntoView(it);
    }

    // 두 목록 중 한쪽을 고르면 다른 쪽 선택은 지운다 (선택은 항상 하나)
    void OnPinnedSelection(object s, SelectionChangedEventArgs e)
    {
        if (PinnedList.SelectedItem != null) RecentList.SelectedItem = null;
        UpdateRailButtons();
    }

    void OnRecentSelection(object s, SelectionChangedEventArgs e)
    {
        if (RecentList.SelectedItem != null) PinnedList.SelectedItem = null;
        UpdateRailButtons();
    }

    /// <summary>
    /// 선택한 항목에 맞게 사이드바 버튼을 바꾼다.
    /// 고정 버튼은 고정 항목이면 "고정해제"(핀 해제 글리프), 아니면 "고정".
    /// 그룹 버튼은 고정 항목일 때만 보인다 (그룹은 고정 항목을 묶는 기능이라서).
    /// </summary>
    void UpdateRailButtons()
    {
        var pinned = Current is { Pinned: true };
        PinButton.Content = pinned ? "고정해제" : "고정";
        PinButton.Tag = pinned ? "" : ""; // 핀 해제 / 핀
        PinButton.ToolTip = pinned ? "고정 해제 (Ctrl+P)" : "고정 (Ctrl+P)";
        GroupButton.Visibility = pinned ? Visibility.Visible : Visibility.Hidden;

        // 비밀 지정/해제는 텍스트 항목만 (이미지는 비밀 대상이 아님)
        var secret = Current is { IsSecret: true };
        SecretButton.Visibility = Current is { Kind: "text" } ? Visibility.Visible : Visibility.Hidden;
        SecretButton.Content = secret ? "비밀해제" : "비밀";
        SecretButton.Tag = secret ? "" : ""; // 열린 잠금 / 잠금
        SecretButton.ToolTip = secret ? "비밀 해제 (Ctrl+L)" : "비밀로 지정 (Ctrl+L)";
    }

    /// <summary>마우스로 항목을 눌러도 키 입력이 계속 검색창으로 가도록 포커스를 되돌린다.</summary>
    void OnListClick(object s, MouseButtonEventArgs e) { dragItem = null; Dispatcher.BeginInvoke(() => Search.Focus()); }

    /// <summary>선택을 위/아래로 d칸 옮긴다. 접힌 그룹의 항목은 건너뛴다. 검색창에 포커스를 둔 채로 목록을 탐색하기 위함.</summary>
    void Step(int d)
    {
        var seq = VisibleItems().ToList();
        if (seq.Count == 0) return;
        var i = seq.FindIndex(x => x.Id == Current?.Id);
        i = i < 0 ? (d > 0 ? 0 : seq.Count - 1) : Math.Clamp(i + d, 0, seq.Count - 1);
        Select(seq[i]);
    }

    #endregion

    #region 그룹 접기/펴기

    /// <summary>그룹 머리글이 만들어질 때 저장된 접힘 상태를 적용한다 (검색 중에는 모두 펼침).</summary>
    void OnGroupLoaded(object s, RoutedEventArgs e)
    {
        if (s is Expander { DataContext: CollectionViewGroup g } ex) ex.IsExpanded = !IsCollapsed((string)g.Name);
    }

    /// <summary>머리글을 눌러 접거나 펼 때마다 상태를 저장한다. 검색 중의 변화는 저장하지 않는다.</summary>
    void OnGroupToggled(object s, RoutedEventArgs e)
    {
        if (searching || s is not Expander { DataContext: CollectionViewGroup g } ex) return;

        var name = (string)g.Name;
        var changed = ex.IsExpanded
            ? settings.CollapsedGroups.Remove(name)
            : !settings.CollapsedGroups.Contains(name) && Add(settings.CollapsedGroups, name);
        if (!changed) return;

        settings.Save();
        // 선택돼 있던 항목이 접힌 그룹 안에 있으면 보이는 항목으로 옮긴다
        if (Current is { Pinned: true } c && IsCollapsed(c.Group)) Select(recentItems.FirstOrDefault() ?? VisibleItems().FirstOrDefault());
    }

    static bool Add(List<string> list, string item) { list.Add(item); return true; }

    #endregion

    #region 동작: 붙여넣기·고정·그룹·삭제

    /// <summary>고정/고정해제하고 같은 항목을 선택한 채로 목록을 다시 그린다.</summary>
    void TogglePin(ClipItem it)
    {
        store.SetPinned(it.Id, !it.Pinned);
        Reload(it.Id);
    }

    void DeleteItem(ClipItem it)
    {
        store.Delete(it.Id);
        Reload();
    }

    /// <summary>비밀 지정/해제를 뒤집는다. 텍스트 항목만 해당. 지정하면 목록에서 내용이 가려지고 검색에서 빠진다.</summary>
    void ToggleSecret(ClipItem it)
    {
        if (it.Kind != "text") return;
        store.SetSecret(it.Id, !it.IsSecret);
        Reload(it.Id);
    }

    // 사이드바 버튼 (키보드 단축키와 같은 동작). 버튼은 포커스를 받지 않으므로 검색창 포커스가 유지된다.
    void OnPinClick(object s, RoutedEventArgs e) { if (Current is { } it) TogglePin(it); }
    void OnEditClick(object s, RoutedEventArgs e) { if (Current is { } it) EditGroup(it); }
    void OnDeleteClick(object s, RoutedEventArgs e) { if (Current is { } it) DeleteItem(it); }
    void OnSecretClick(object s, RoutedEventArgs e) { if (Current is { } it) ToggleSecret(it); }
    void OnSettingsClick(object s, RoutedEventArgs e) { Hide(); SettingsRequested?.Invoke(); }

    void OnDoubleClick(object s, MouseButtonEventArgs e) { if (Current is { } it) PasteItem(it); }

    /// <summary>팝업을 닫고, 사용 시각을 갱신한 뒤, 기억해 둔 창에 붙여넣는다.</summary>
    async void PasteItem(ClipItem it)
    {
        Hide();
        store.Touch(it.Id);
        await Paster.Paste(it, target, watcher);
    }

    /// <summary>
    /// 그룹 대화상자를 열고 결과를 저장한다. 고정 항목에서만 동작한다.
    /// 그 그룹이 접혀 있었다면 펼쳐서 방금 지정한 항목이 보이게 한다.
    /// </summary>
    void EditGroup(ClipItem it)
    {
        if (!it.Pinned) return;
        var dlg = new EditDialog(it.GroupName, store.Groups()) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            store.SetGroup(it.Id, dlg.GroupText);
            if (settings.CollapsedGroups.Remove(ClipItem.PinnedGroup(dlg.GroupText))) settings.Save();
        }
        Activate();
        Reload(it.Id);
        Search.Focus();
    }

    #endregion

    #region 항목 우클릭 메뉴

    /// <summary>고정(해제)·그룹·비밀·삭제 메뉴. 두 목록이 하나를 같이 쓰고, 열릴 때 선택 항목에 맞게 글자와 표시를 바꾼다.</summary>
    void BuildItemMenu()
    {
        MenuItem Make(Action<ClipItem> act, string gesture)
        {
            var m = new MenuItem { InputGestureText = gesture };
            m.Click += (_, _) => { if (Current is { } it) act(it); };
            return m;
        }
        var pin = Make(TogglePin, "Ctrl+P");
        var group = Make(EditGroup, "Ctrl+E"); group.Header = "그룹 지정...";
        var secret = Make(ToggleSecret, "Ctrl+L");
        var del = Make(DeleteItem, "Ctrl+Del"); del.Header = "삭제";
        var menu = new ContextMenu { Items = { pin, group, secret, del } };
        menu.Opened += (_, _) =>
        {
            pin.Header = Current is { Pinned: true } ? "고정 해제" : "고정";
            group.Visibility = Current is { Pinned: true } ? Visibility.Visible : Visibility.Collapsed;
            secret.Visibility = Current is { Kind: "text" } ? Visibility.Visible : Visibility.Collapsed;
            secret.Header = Current is { IsSecret: true } ? "비밀 해제" : "비밀로 지정";
        };
        menu.Closed += (_, _) => Search.Focus();
        PinnedList.ContextMenu = RecentList.ContextMenu = menu;
    }

    /// <summary>우클릭한 행을 먼저 선택한다 (메뉴가 그 항목에 대해 동작하도록). 빈 곳이면 선택을 지워 메뉴가 안 뜨게 한다.</summary>
    void OnRowRightDown(object s, MouseButtonEventArgs e) => Select(ContextAt<ClipItem>(e.OriginalSource));

    void OnRowMenuOpening(object s, ContextMenuEventArgs e) { if (Current == null) e.Handled = true; }

    #endregion

    #region 다크 모드 전환

    /// <summary>사이드바 버튼: 라이트면 "다크"(달 아이콘), 다크면 "라이트"(해 아이콘).</summary>
    void UpdateThemeButton()
    {
        ThemeButton.Tag = settings.DarkMode ? "" : "";
        ThemeButton.Content = settings.DarkMode ? "라이트" : "다크";
        ThemeButton.ToolTip = settings.DarkMode ? "라이트 모드로 전환" : "다크 모드로 전환";
    }

    /// <summary>바로 전환하고 저장한다. 버튼은 포커스를 받지 않아 검색창 입력이 이어진다.</summary>
    void OnThemeClick(object s, RoutedEventArgs e)
    {
        settings.DarkMode = !settings.DarkMode;
        Theme.Apply(settings.DarkMode);
        settings.Save();
        UpdateThemeButton();
    }

    #endregion

    #region 모두 삭제

    /// <summary>고정하지 않은 항목을 모두 지운다. 되돌릴 수 없어 확인을 받고, 고정 항목은 남긴다.</summary>
    void OnClearClick(object s, RoutedEventArgs e)
    {
        if (recentItems.Count == 0 && !searching) return;
        var ok = MessageBox.Show(this, "고정하지 않은 항목을 모두 삭제할까요?\n고정한 항목은 그대로 남고, 삭제한 항목은 되돌릴 수 없습니다.",
            "모두 삭제", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (ok == MessageBoxResult.Yes) { store.ClearUnpinned(); Reload(pick: Pick.FirstVisible); }
        Activate();
        Search.Focus();
    }

    #endregion

    #region 끌어서 고정

    const string DragFormat = "ClipPin.Item";
    Point dragStart;     // 최근 목록에서 마우스를 누른 위치
    ClipItem? dragItem;  // 누른 위치의 항목 (끌기 시작 전까지만 기억)

    /// <summary>시각 트리를 올라가며 DataContext가 T인 첫 요소의 값을 찾는다 (행 안의 어느 조각을 눌러도 그 행의 항목).</summary>
    static T? ContextAt<T>(object? source) where T : class
    {
        for (var d = source as DependencyObject; d != null;
             d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement { DataContext: T t }) return t;
        return null;
    }

    void OnRecentDown(object s, MouseButtonEventArgs e)
    {
        dragStart = e.GetPosition(null);
        dragItem = ContextAt<ClipItem>(e.OriginalSource);
    }

    /// <summary>눌린 채로 일정 거리 이상 움직이면 끌기 시작. 고정이 하나도 없으면 놓을 자리를 잠깐 보여 준다.</summary>
    void OnRecentMove(object s, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || dragItem is not { } it) return;
        var d = e.GetPosition(null) - dragStart;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        dragItem = null;

        var empty = pinnedItems.Count == 0;
        if (empty) { PinnedArea.Visibility = Visibility.Visible; DropHint.Visibility = Visibility.Visible; }
        DragDrop.DoDragDrop(RecentList, new DataObject(DragFormat, it), DragDropEffects.Move);
        PinnedArea.Background = Brushes.Transparent;
        DropHint.Visibility = Visibility.Collapsed;
        if (empty && pinnedItems.Count == 0) PinnedArea.Visibility = Visibility.Collapsed;
    }

    void OnPinDragOver(object s, DragEventArgs e)
    {
        var ok = e.Data.GetDataPresent(DragFormat);
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        PinnedArea.Background = ok ? (Brush)FindResource("SelectBrush") : Brushes.Transparent; // 놓을 수 있는 영역 표시
        e.Handled = true;
    }

    void OnPinDragLeave(object s, DragEventArgs e) => PinnedArea.Background = Brushes.Transparent;

    /// <summary>
    /// 놓으면 고정한다. 고정 항목 위나 그룹 머리글 위에 놓으면 그 그룹으로, 빈 곳이면 기본 그룹으로 들어간다.
    /// </summary>
    void OnPinDrop(object s, DragEventArgs e)
    {
        PinnedArea.Background = Brushes.Transparent;
        if (e.Data.GetData(DragFormat) is not ClipItem it) return;

        string? group = ContextAt<ClipItem>(e.OriginalSource)?.GroupName;
        if (ContextAt<CollectionViewGroup>(e.OriginalSource) is { } g)
            group = pinnedItems.FirstOrDefault(i => i.Group == (string)g.Name)?.GroupName;

        store.SetPinned(it.Id, true);
        if (group != null) store.SetGroup(it.Id, group);
        if (settings.CollapsedGroups.Remove(ClipItem.PinnedGroup(group))) settings.Save(); // 접힌 그룹이면 펼쳐서 보이게
        e.Handled = true;
        Dispatcher.BeginInvoke(() => Reload(it.Id));
    }

    #endregion

    #region 키보드 처리

    /// <summary>
    /// 팝업 전체의 키 처리 (검색창에 입력 중에도 먼저 받는다).
    /// 처리한 키는 Handled로 막아 검색창에 글자가 들어가지 않게 하고, 나머지는 그대로 통과시킨다.
    /// </summary>
    void OnKey(object s, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var cur = Current;
        e.Handled = true;

        switch (e.Key)
        {
            case Key.Escape: Hide(); break;
            case Key.Down when !ctrl: Step(1); break;
            case Key.Up when !ctrl: Step(-1); break;
            case Key.Down or Key.Up when cur is { Pinned: true }: // Ctrl+↑↓: 같은 그룹 안에서 고정 항목 순서 변경
                store.MovePin(cur.Id, e.Key == Key.Up ? -1 : 1);
                Reload(cur.Id);
                break;
            case Key.Enter when cur != null: PasteItem(cur); break;
            case Key.P when ctrl && cur != null: TogglePin(cur); break;
            case Key.E when ctrl && cur is { Pinned: true }: EditGroup(cur); break;
            case Key.L when ctrl && cur is { Kind: "text" }: ToggleSecret(cur); break;
            case Key.Delete when ctrl && cur != null: DeleteItem(cur); break;
            // 검색창이 비어 있을 때만 숫자키 = 고정 슬롯 즉시 붙여넣기 (접힌 그룹의 항목도 포함)
            case >= Key.D1 and <= Key.D9 when Search.Text.Length == 0 && !ctrl:
            case >= Key.NumPad1 and <= Key.NumPad9 when Search.Text.Length == 0 && !ctrl:
                var n = e.Key >= Key.NumPad1 ? e.Key - Key.NumPad0 : e.Key - Key.D0;
                if (pinnedItems.FirstOrDefault(i => i.Slot == n) is { } pinned) PasteItem(pinned);
                break;
            default: e.Handled = false; break;
        }
    }

    #endregion
}
