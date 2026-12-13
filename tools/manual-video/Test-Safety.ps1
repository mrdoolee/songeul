# 영상 도구의 안전장치 시험. 앱·녹화 없이, 실제 데이터 폴더·레지스트리를 건드리지 않고 돈다.
# 경로 거부 시험은 실제 폴더 이름을 문자열로만 넘긴다(검사 함수만 부름). 복원 거부 시험은 해 없는 가짜 경로를 쓴다.
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'Demo.psm1') -Force
. (Join-Path $PSScriptRoot 'RenderLib.ps1')

$fails = @()
function Check([string]$Name, [scriptblock]$Body) {
    try { & $Body; Write-Output "ok   $Name" }
    catch { $script:fails += $Name; Write-Output "FAIL $Name : $($_.Exception.Message)" }
}
function Throws([scriptblock]$Body, [string]$Like) {
    try { & $Body } catch {
        if ($_.Exception -is [System.Management.Automation.CommandNotFoundException]) { throw "함수가 없습니다: $($_.Exception.Message)" }
        if ($Like -and $_.Exception.Message -notlike "*$Like*") { throw "다른 이유로 실패: $($_.Exception.Message)" }
        return
    }
    throw '예외가 나야 하는데 나지 않았습니다.'
}

# ---- 데모 경로 격리 ----
Check '실제 앱 데이터 폴더는 거부' { Throws { Assert-DemoPath (Join-Path $env:LOCALAPPDATA 'Songeul') } '데모' }
Check '예전 이름 데이터 폴더는 거부' { Throws { Assert-DemoPath (Join-Path $env:LOCALAPPDATA 'OcrMasterpiece') } '데모' }
Check '문서\Songeul 작업 폴더는 거부' { Throws { Assert-DemoPath (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Songeul') } '데모' }
Check '데모 루트 밖으로 나가는 .. 경로는 거부' { Throws { Assert-DemoPath 'C:\손글데모\..\Windows' } '데모' }
Check '데모 루트와 이름만 비슷한 폴더는 거부' { Throws { Assert-DemoPath 'C:\손글데모다른곳\data' } '데모' }
Check '데모 루트 자체는 거부(하위 폴더만 허용)' { Throws { Assert-DemoPath 'C:\손글데모' } '데모' }
Check '데모 루트 아래 폴더는 허용' { Assert-DemoPath 'C:\손글데모\data' }
Check '스냅숏 복원은 데모 루트 밖이면 복사 전에 거부' {
    $fake = 'C:\손글데모_복원거부시험'
    try {
        Throws { Restore-DemoSnapshot -Name 's0-empty' -DataDir $fake } '데모'
        if (Test-Path -LiteralPath $fake) { throw '거부했어야 하는데 폴더를 만들었습니다.' }
    }
    finally { if (Test-Path -LiteralPath $fake) { Remove-Item -LiteralPath $fake -Recurse -Force } }
}
Check '앱 실행은 데모 루트 밖이면 실행 전에 거부' { Throws { Start-DemoApp -DataDir 'C:\손글데모다른곳\data' -ExePath 'C:\없는\Songeul.exe' } '데모' }
Check '데모가 띄우지 않은 손글에는 붙지 않음' { Throws { Connect-DemoApp -PidFile 'C:\손글데모\없는-app.pid' } '데모' }

# ---- 자막 시간 ----
Check 'ASS 시간 0.999초는 0:00:01.00' { $t = Get-AssTime 0.999; if ($t -ne '0:00:01.00') { throw $t } }
Check 'ASS 시간 1800초는 0:30:00.00' { $t = Get-AssTime 1800; if ($t -ne '0:30:00.00') { throw $t } }
Check 'ASS 시간 3599.999초는 1:00:00.00' { $t = Get-AssTime 3599.999; if ($t -ne '1:00:00.00') { throw $t } }
Check 'ASS 시간 61.234초는 0:01:01.23' { $t = Get-AssTime 61.234; if ($t -ne '0:01:01.23') { throw $t } }

# ---- 빨리 감기 짝 ----
function Ev($k, $t) { [pscustomobject]@{ kind = $k; t = $t } }
Check '빨리 감기 한 쌍은 세 구간' {
    $c = Get-SpeedCuts -Events @((Ev speedup_start 10), (Ev speedup_end 20)) -End 30 -Speed 8
    if ($c.Count -ne 3 -or $c[1][2] -ne 8 -or $c[2][1] -ne 30.5) { throw ($c | ConvertTo-Json -Compress) }
}
Check '끝 없는 빨리 감기는 거부' { Throws { Get-SpeedCuts -Events @((Ev speedup_start 10)) -End 30 -Speed 8 } '빨리 감기' }
Check '순서가 뒤집힌 빨리 감기는 거부' { Throws { Get-SpeedCuts -Events @((Ev speedup_end 5), (Ev speedup_start 10)) -End 30 -Speed 8 } '빨리 감기' }

if ($fails) { Write-Output "FAIL $($fails.Count)건"; exit 1 }
Write-Output 'PASS safety ok'
