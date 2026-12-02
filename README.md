<div align="center">

<img src="ClipPin/logo.png" width="96" alt="ClipPin">

# ClipPin

**복사한 건 전부 기록하고, 자주 쓰는 건 고정해서 숫자 키 한 번으로 붙여넣는 Windows 클립보드 관리자**

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)

[소개 · 다운로드](https://keisoft.kr/clippin/)

<img src="ClipPin/installer/screenshot.png" width="360" alt="라이트 모드"> <img src="ClipPin/installer/screenshot-dark.png" width="360" alt="다크 모드">

</div>

## 왜 ClipPin인가

기본 클립보드 기록(`Win+V`)은 목록이 금방 밀려 나가고, 자주 쓰는 문구를 고정해 두기엔 불편합니다.
ClipPin은 **고정 항목을 중심**으로 만들었습니다. 고정한 항목은 목록 위에 항상 보이고, 번호로 바로 붙여넣습니다.

## 주요 기능

| | |
|---|---|
| 📌 **고정 항목** | `Ctrl+P`로 고정하면 위쪽 영역에 따로 모이고, 아래 목록을 스크롤해도 계속 보입니다. 최근 항목을 **끌어서** 고정할 수도 있습니다. |
| 🔢 **숫자 키 붙여넣기** | 고정 1~9번은 팝업을 열고 숫자 하나만 누르면 바로 붙여넣어집니다. |
| 🗂 **그룹** | 고정 항목을 그룹(업무·개인 등)으로 묶고 접었다 폅니다. 접힘 상태는 저장됩니다. |
| 🖼 **이미지 기록** | 이미지는 PNG로 보관하고, 같은 내용은 중복 없이 맨 위로 올라옵니다. |
| 🔒 **비밀값 보호** | API 키·토큰·카드번호·비밀번호처럼 보이는 텍스트를 자동으로 찾아 가리고, 검색에서 빼고, 일정 시간 뒤 지웁니다. |
| 🌙 **다크 모드** | 사이드바 버튼 한 번으로 전환합니다. |
| 🔠 **글자 크기** | 작게 · 보통 · 크게 · 아주 크게. |
| 🖱 **우클릭 메뉴** | 고정 · 그룹 · 비밀 · 삭제를 마우스로. |
| ⚡ **가벼움** | 변경 감지는 이벤트 방식이라 평소엔 CPU를 쓰지 않고, 복사 처리는 낮은 우선순위 스레드에서 합니다. |

## 설치

[keisoft.kr/clippin](https://keisoft.kr/clippin/)에서 `ClipPin-Setup.msi`를 받아 실행하세요.
현재 사용자 전용 설치라 관리자 권한이 필요 없고, 설정의 "설치된 앱"에서 제거할 수 있습니다.

> 설치 파일에 코드 서명이 없어 Windows가 "알 수 없는 게시자" 경고를 띄울 수 있습니다. "추가 정보 → 실행"으로 진행하세요.

## 사용법

기본 호출 단축키는 **`Ctrl+Shift+V`** 입니다(설정에서 변경). 트레이 아이콘을 눌러도 열립니다.

| 키 | 동작 |
|---|---|
| `↑` `↓` | 선택 이동 (열자마자 가장 최근 항목이 선택돼 있어 `Enter`만 누르면 방금 복사한 것을 붙여넣음) |
| `Enter` · 더블클릭 | 붙여넣기 |
| `1` ~ `9` | 같은 번호의 고정 항목 붙여넣기 (검색창이 비어 있을 때) |
| `Ctrl+P` | 고정 / 해제 |
| `Ctrl+↑` `Ctrl+↓` | 같은 그룹 안에서 고정 항목 순서 변경 |
| `Ctrl+E` | 그룹 지정 (고정 항목) |
| `Ctrl+L` | 비밀로 지정 / 해제 |
| `Ctrl+Del` | 삭제 |
| `Esc` | 닫기 |

## 개인정보와 비밀값

- 기록은 이 PC의 `%APPDATA%\ClipPin`에만 저장되고 **어디로도 전송하지 않습니다.**
- 비밀번호 관리자가 "기록하지 마세요"로 표시한 복사 내용은 저장하지 않습니다.
- 설정에서 **제외 앱**(예: `KeePass`)을 지정할 수 있고, 트레이 메뉴의 **일시정지**로 기록을 멈출 수 있습니다.
- 비밀값 감지는 알려진 형식(개인 키, JWT, AWS·GitHub·Slack·Google·Stripe 키, `password=` 설정, 카드번호(Luhn), 주민등록번호 등)과 "무작위 문자열처럼 생겼는지"를 보는 추정입니다. 틀릴 수 있어 `Ctrl+L`로 직접 고칠 수 있습니다.
- ⚠️ **"가리기"는 화면 표시를 보호하는 기능입니다.** 비밀 항목의 원문은 자동 삭제되기 전까지 기록 파일(SQLite)에 그대로 저장됩니다.

## 소스에서 빌드

필요한 것: Windows, [.NET 10 SDK](https://dotnet.microsoft.com/download). (MSI까지 만들려면 [WiX](https://wixtoolset.org/) 6.0.x)

```powershell
git clone https://github.com/kei-soft/clippin.git
cd clippin

dotnet run --project ClipPin/ClipPin.csproj          # 실행
dotnet build ClipPin/ClipPin.csproj                  # 빌드
powershell -ExecutionPolicy Bypass -File ClipPin/installer/build.ps1   # 설치 파일(MSI)
```

개발 중 옵션: `--show`(시작하자마자 팝업 열기), `--settings`(설정창 열기).
환경 변수 `CLIPPIN_DATA`로 데이터 폴더를 바꿔 실제 기록과 분리해서 시험할 수 있습니다.

## 구조

```
ClipPin/
├─ ClipboardWatcher.cs   클립보드 감지·읽기 (이벤트 → 지연 → 백그라운드 스레드)
├─ Store.cs              SQLite 저장소 (고정·그룹·비밀·만료)
├─ SecretDetector.cs     비밀값 감지와 가리기
├─ PopupWindow.xaml(.cs) 팝업 UI (고정/최근 목록, 끌기, 우클릭 메뉴)
├─ SettingsWindow.xaml   설정창
├─ Theme.cs              라이트/다크 전환
├─ Native.cs · MessageWindow.cs · Paster.cs   Win32 (핫키·클립보드·키 입력)
└─ installer/            WiX 설치 파일 소스와 소개 페이지
_Shared/ZipRushTheme/    공용 색·스타일
```

기술: WPF (.NET 10) · Microsoft.Data.Sqlite · H.NotifyIcon · WiX 6

## 알아둘 점

- 텍스트와 이미지만 기록합니다. 탐색기에서 복사한 파일 목록은 기록하지 않습니다.
- 관리자 권한으로 실행 중인 창에는 자동 `Ctrl+V`가 전달되지 않습니다(클립보드에는 올라가 있으니 직접 붙여넣으면 됩니다).
- Windows 11에서 만들고 확인했습니다. Windows 10은 아직 확인하지 않았습니다.

## 라이선스

[MIT](LICENSE) © 2026 kei-soft
