# 배포용 설치 파일 하나를 만든다: artifacts\Songeul-<버전>-Setup.exe
# self-contained(win-x64)라 다른 PC에 .NET 설치가 필요 없다. 설치 파일은 Inno Setup 6(ISCC.exe)으로 만든다.
#   Inno Setup이 없으면: winget install --id JRSoftware.InnoSetup -e --scope user
param([string]$Configuration = 'Release', [string]$Iscc = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

& (Join-Path $PSScriptRoot 'fetch-rhwp.ps1')

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = $props.Project.PropertyGroup.Version
$out = Join-Path $root "artifacts\Songeul-$version-win-x64"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

dotnet publish src\Songeul.App\Songeul.App.csproj -c $Configuration -r win-x64 --self-contained true `
    -p:PublishReadyToRun=false -p:DebugType=none -o $out
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

foreach ($required in @('Songeul.exe', 'Models\korean_PP-OCRv5_mobile_rec\rec.onnx', 'tools\rhwp\rhwp.exe')) {
    if (-not (Test-Path (Join-Path $out $required))) { throw "missing $required" }
}

# 안내 문서(학생 조회 Apps Script는 앱 안에 들어 있어 9단계 [코드 복사]로 받는다)
Copy-Item THIRD_PARTY_NOTICES.md $out
Copy-Item 'docs\guide\사용 안내.md' (Join-Path $out '사용 안내.md')
Copy-Item 'docs\privacy-policy.md' (Join-Path $out '개인정보 처리방침.md')

# Inno Setup 컴파일러 찾기
if (-not $Iscc) {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'))
    $Iscc = $candidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $Iscc) { $Iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source }
}
if (-not $Iscc) { throw 'Inno Setup 6(ISCC.exe)을 찾을 수 없습니다. winget install --id JRSoftware.InnoSetup -e --scope user' }

$artifacts = Join-Path $root 'artifacts'
& $Iscc /Q "/DAppVersion=$version" "/DSourceDir=$out" "/DOutputDir=$artifacts" (Join-Path $root 'installer\Songeul.iss')
if ($LASTEXITCODE -ne 0) { throw 'installer build failed' }

$setup = Join-Path $artifacts "Songeul-$version-Setup.exe"
if (-not (Test-Path $setup)) { throw "missing $setup" }
$size = [math]::Round((Get-ChildItem $out -Recurse | Measure-Object Length -Sum).Sum / 1MB, 1)
$setupSize = [math]::Round((Get-Item $setup).Length / 1MB, 1)
Write-Host "app folder: $out ($size MB)"
Write-Host "installer:  $setup ($setupSize MB)"
