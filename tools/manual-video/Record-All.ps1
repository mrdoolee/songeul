# 1~8단계 영상을 차례로 찍는다. -From으로 중간부터 시작할 수 있다(앞 단계 스냅숏 필요).
# 파일 대화 상자 기록은 처음에 백업하고, 끝나면(실패해도) 되돌린다.
param(
    [ValidateSet('01', '02', '03', '04', '05', '06', '07', '08')][string]$From = '01',
    [ValidateSet('01', '02', '03', '04', '05', '06', '07', '08')][string]$To = '08',
    # 6단계에서 쓸 OCR 엔진(claude|codex|gemini).
    [string]$Engine = 'codex'
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'Demo.psm1') -Force

$clips = [ordered]@{
    '01' = '01-roster.ps1'; '02' = '02-assignment.ps1'; '03' = '03-scans.ps1'; '04' = '04-regions.ps1'
    '05' = '05-linking.ps1'; '06' = '06-ocr.ps1'; '07' = '07-review.ps1'; '08' = '08-accumulate.ps1'
}

try {
    # 열기·저장 창이 데모 자료 폴더에서 열리게 한 번 맞춘다(녹화하지 않음, 앱 상태는 버림).
    Restore-DemoSnapshot -Name 's0-empty' -DataDir 'C:\손글데모\data'
    [void](Start-DemoApp -DataDir 'C:\손글데모\data' -ExePath (Get-DemoExe))
    try { Set-DialogFolder } finally { Stop-DemoApp }

    foreach ($k in $clips.Keys) {
        if ($k -lt $From -or $k -gt $To) { continue }
        $script = Join-Path $PSScriptRoot "clips\$($clips[$k])"
        Write-Output "== $k $($clips[$k])"
        if ($k -eq '06') { & powershell -NoProfile -ExecutionPolicy Bypass -File $script -Engine $Engine }
        else { & powershell -NoProfile -ExecutionPolicy Bypass -File $script }
        if ($LASTEXITCODE -ne 0) { throw "$k 단계 녹화 실패" }
    }
}
finally {
    Restore-DialogHistory
}
