# ClipPin

복사한 텍스트와 이미지를 기록하고, 자주 쓰는 항목은 고정해 숫자 키 한 번으로 붙여넣는 Windows 클립보드 관리자.
WPF · .NET 10 · SQLite. 소개와 설치 파일: https://keisoft.kr/clippin/

## 주요 기능
고정 항목(1~9 슬롯, 그룹, 끌어서 고정) · 이미지 기록 · 비밀값 자동 감지·가리기·자동 삭제 · 다크 모드 · 글자 크기 · 우클릭 메뉴

## 구성
- `ClipPin/` 앱 소스 (`ClipPin.csproj`가 `../_Shared/ZipRushTheme`의 공용 테마를 링크로 가져옴)
- `ClipPin/installer/` WiX 6 설치 파일 소스와 소개 페이지 (`build.ps1`로 MSI 생성)
- `_Shared/ZipRushTheme/` 공용 색·스타일

## 빌드
```powershell
dotnet build ClipPin/ClipPin.csproj
powershell -ExecutionPolicy Bypass -File ClipPin/installer/build.ps1   # MSI (WiX 6.0.2 필요)
```
