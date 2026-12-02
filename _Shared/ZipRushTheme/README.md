# ZipRushTheme — 내 프로그램 공용 WPF 테마

ZipRush 스타일: **어두운 남색 사이드바 + 주황 포인트 + 연한 라벤더 배경 + 둥근 흰 카드**.
원본은 `ZipRushTheme.xaml` 한 파일이며, 각 프로그램은 복사하지 않고 **링크**로 가져다 쓴다.
(색을 바꾸면 이 파일만 고치고 각 프로그램을 다시 빌드)

## 새 WPF 프로그램에 붙이는 법

1. `.csproj`에 링크 추가 (경로는 프로그램 위치에 맞게):

   ```xml
   <ItemGroup>
     <Page Include="..\_Shared\ZipRushTheme\ZipRushTheme.xaml" Link="ZipRushTheme.xaml" />
   </ItemGroup>
   ```

2. `App.xaml`에서 라이트 고정 + 병합:

   ```xml
   <Application ... ThemeMode="Light">
     <Application.Resources>
       <ResourceDictionary>
         <ResourceDictionary.MergedDictionaries>
           <ResourceDictionary Source="ZipRushTheme.xaml" />
         </ResourceDictionary.MergedDictionaries>
       </ResourceDictionary>
     </Application.Resources>
   </Application>
   ```

   `ThemeMode`는 .NET 10에서 아직 experimental(WPF0001)이라 `.csproj`에 `<NoWarn>$(NoWarn);WPF0001</NoWarn>`가 필요하다.

3. 각 창에 배경·글꼴 지정:

   ```xml
   <Window Background="{StaticResource BgBrush}" FontFamily="{StaticResource UiFont}"
           Foreground="{StaticResource InkBrush}" ...>
   ```

## 제공하는 키

| 종류 | 키 | 용도 |
|---|---|---|
| 색 | `NavyBrush` `NavyHoverBrush` `NavyTextBrush` | 사이드바 배경 / 호버 / 글자 |
| 색 | `AccentBrush` `AccentHoverBrush` | 주황 포인트 |
| 색 | `BgBrush` `CardBrush` `LineBrush` | 창 배경 / 카드 / 테두리 |
| 색 | `InkBrush` `MutedBrush` | 본문·제목 / 보조 글자 |
| 색 | `HoverBrush` `SelectBrush` | 행 호버 / 선택 |
| 글꼴 | `UiFont` `IconFont` | 본문(Segoe UI → Malgun Gothic) / 아이콘 글리프(Segoe Fluent Icons) |
| 스타일 | `Field` | TextBox: 둥근 흰 박스, 포커스 시 주황 테두리 |
| 스타일 | `RailButton` | 사이드바 버튼. `Tag`=아이콘 글리프, `Content`=라벨 |
| 스타일 | `PrimaryButton` `GhostButton` | 주황 주 버튼 / 흰색 보조 버튼 |
| 스타일 | `CloseButton` | 테두리 없는 창의 X 버튼 (32×32, 호버 시 붉은 톤). 글리프는 스타일에 내장 |
| 스타일 | `RowItem` | ListBoxItem: 호버·선택 행 (`ItemContainerStyle`에 지정) |
| 스타일 | `GroupExpander` | 접었다 펴는 그룹 머리글(Expander). `ListBox.GroupStyle`의 `GroupItem` 템플릿 안에서 사용 |

기본 컨트롤은 건드리지 않는다. 위 스타일은 `Style="{StaticResource ...}"`로 **명시한 곳에만** 적용된다.

## 기본 레이아웃 (ClipPin 참고)

```
Grid ColumnDefinitions="84, *"
├─ Border(NavyBrush): 로고 / RailButton 여러 개 / 설정·버전
└─ Grid(Margin 22,20): 제목(24 Bold) / 보조 문구 / 검색 Field / 카드(CardBrush, CornerRadius 12) / 안내
```

사이드바 아이콘 글리프(Segoe Fluent Icons): 고정 `&#xE718;` · 편집 `&#xE70F;` · 삭제 `&#xE74D;` · 설정 `&#xE713;` · 열기 `&#xE8B7;`

## 쓰고 있는 프로그램
- ClipPin (`D:\Claude code\ClipPin`)
- AutoSub (`D:\Claude code\AutoSub`)
