# ClipPin 설치 파일(MSI) 만들기
#   1) 자체 포함 단일 exe로 발행  2) WiX로 MSI 빌드
# 필요: .NET SDK, WiX 도구 (dotnet tool install --global wix --version 6.0.2),
#       WiX UI 확장 (wix extension add -g WixToolset.UI.wixext/6.0.2)
# 결과: installer\ClipPin-Setup.msi
# 옵션: -SkipPublish  이미 발행된 publish\ClipPin.exe를 그대로 쓴다 (설치 파일 구성만 고칠 때)
param([switch]$SkipPublish)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Split-Path -Parent $here

# 버전은 csproj 한 곳에서만 관리
$version = (Select-Xml -Path "$proj\ClipPin.csproj" -XPath '//Version' | Select-Object -First 1).Node.InnerText.Trim()
if (-not $version) { throw "ClipPin.csproj에 <Version>이 없습니다" }
"버전: $version"

if (-not $SkipPublish) {
    dotnet publish "$proj\ClipPin.csproj" -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none `
        -o "$here\publish"
    if ($LASTEXITCODE) { throw "publish 실패" }
}

Push-Location $here
try {
    wix build Package.wxs -arch x64 -d Version=$version -ext WixToolset.UI.wixext/6.0.2 -culture ko-KR -o ClipPin-Setup.msi
    if ($LASTEXITCODE) { throw "wix build 실패" }
}
finally { Pop-Location }

Get-Item "$here\ClipPin-Setup.msi" | Select-Object FullName, @{n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
