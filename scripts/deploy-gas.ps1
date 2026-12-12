# 개발 시험용: 교사가 붙여 넣는 것과 같은 한 파일(gas/Logic.js + gas/Main.js, 교사 토큰 채움)을
# clasp로 시험 Apps Script 프로젝트에 올리고 웹 앱으로 배포한다. 교사용 설치 파일에는 넣지 않는다.
# 먼저 `clasp login`(Chrome에서 계정 선택·승인)이 되어 있어야 한다.
#   powershell -File scripts\deploy-gas.ps1 -Token <43자 토큰> [-DeploymentId <AKfy...>]
# 첫 배포 뒤에는 웹 앱 주소를 브라우저로 한 번 열어 권한을 승인해야 요청을 받는다.
param(
    [Parameter(Mandatory = $true)][string]$Token,
    [string]$ProjectDir = '',
    # 갱신할 웹 앱 배포 ID. 비우면 배포가 하나일 때만 그것을 갱신하고, 없으면 새로 만든다.
    [string]$DeploymentId = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $ProjectDir) { $ProjectDir = Join-Path $root 'artifacts\gas-dev' }
if ($Token -notmatch '^[A-Za-z0-9_-]{32,64}$') { throw '토큰은 영문·숫자·-·_ 32~64자여야 합니다.' }
if (-not (Get-Command clasp -ErrorAction SilentlyContinue)) { throw 'clasp가 없습니다. npm install -g @google/clasp 후 clasp login을 하세요.' }

New-Item -ItemType Directory -Force $ProjectDir | Out-Null
# .NET 파일 쓰기와 PowerShell 경로가 같은 폴더를 가리키도록 절대 경로로 바꾼다.
$ProjectDir = (Resolve-Path -LiteralPath $ProjectDir).ProviderPath
$utf8 = New-Object System.Text.UTF8Encoding($false)
$logic = [IO.File]::ReadAllText((Join-Path $root 'gas\Logic.js')).Replace("`r`n", "`n").TrimEnd()
$main = [IO.File]::ReadAllText((Join-Path $root 'gas\Main.js')).Replace("`r`n", "`n")
if (-not $main.Contains('__SONGEUL_TEACHER_TOKEN__')) { throw 'Main.js에 교사 토큰 자리가 없습니다.' }
$manifest = [IO.File]::ReadAllBytes((Join-Path $root 'gas\appsscript.json'))

$marker = '.songeul-gas-dev'
Push-Location $ProjectDir
try {
    # 이 스크립트가 만든 시험 프로젝트 폴더만 다시 쓴다(다른 프로젝트에 연결된 폴더를 덮어 올리지 않게).
    if ((Test-Path '.clasp.json') -and -not (Test-Path $marker)) { throw "$ProjectDir 폴더는 이 스크립트가 만든 시험 프로젝트가 아닙니다." }
    if (-not (Test-Path '.clasp.json')) {
        # 다른 파일이 든 폴더를 시험 프로젝트로 올리지 않게, 새 프로젝트는 빈 폴더에서만 만든다.
        if (Get-ChildItem -Force | Select-Object -First 1) { throw "$ProjectDir 폴더가 비어 있지 않습니다. 빈 폴더를 지정하세요." }
        clasp create --type standalone --title '손글 학생 조회 (개발 시험)' --rootDir .
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path '.clasp.json')) { throw 'Apps Script 프로젝트를 만들지 못했습니다. Apps Script API 사용 설정과 clasp login을 확인하세요.' }
        [IO.File]::WriteAllText((Join-Path $ProjectDir $marker), 'scripts\deploy-gas.ps1')
    }
    # clasp create가 내려받은 기본 설정을 웹 앱 설정으로 되돌리고, 붙여 넣는 코드와 같은 한 파일을 쓴다.
    [IO.File]::WriteAllBytes((Join-Path $ProjectDir 'appsscript.json'), $manifest)
    [IO.File]::WriteAllText((Join-Path $ProjectDir 'Code.js'), $logic + "`n`n" + $main.Replace('__SONGEUL_TEACHER_TOKEN__', $Token), $utf8)
    # 올리기 전에 갱신할 배포를 정한다. 설명 글(한글)은 콘솔 인코딩에 따라 깨질 수 있어 맞추지 않고 @HEAD가 아닌 배포를 찾는다.
    $listing = clasp deployments 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'clasp deployments failed' }
    $ids = @($listing | Select-String -Pattern '- (AKfy\S+) @\d+(\s|$)' | ForEach-Object { $_.Matches[0].Groups[1].Value })
    $target = $null
    if ($DeploymentId) {
        if ($ids -notcontains $DeploymentId) { throw "배포 $DeploymentId 를 이 프로젝트에서 찾지 못했습니다." }
        $target = $DeploymentId
    } elseif ($ids.Count -gt 1) {
        throw "웹 앱 배포가 여러 개입니다. -DeploymentId 로 갱신할 배포를 고르세요: $($ids -join ', ')"
    } elseif ($ids.Count -eq 1) {
        $target = $ids[0]
    }
    clasp push --force
    if ($LASTEXITCODE -ne 0) { throw 'clasp push failed' }
    if ($target) {
        clasp deploy --deploymentId $target --description '학생 조회'
    } else {
        clasp deploy --description '학생 조회'
    }
    if ($LASTEXITCODE -ne 0) { throw 'clasp deploy failed' }
    clasp deployments
} finally {
    Pop-Location
}
