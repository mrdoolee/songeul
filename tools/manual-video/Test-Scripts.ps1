# 영상 도구 스크립트가 모두 문법상 올바르고 UTF-8 BOM으로 저장됐는지(PowerShell 5.1이 한글을 깨뜨리지 않게) 확인한다.
$ErrorActionPreference = 'Stop'
$bad = @()
Get-ChildItem -LiteralPath $PSScriptRoot -Recurse -File | Where-Object { $_.Extension -in '.ps1', '.psm1' } | ForEach-Object {
    $bytes = [IO.File]::ReadAllBytes($_.FullName)
    if ($bytes.Length -lt 3 -or $bytes[0] -ne 0xEF -or $bytes[1] -ne 0xBB -or $bytes[2] -ne 0xBF) { $bad += "$($_.Name): UTF-8 BOM 없음" }
    $errors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($_.FullName, [ref]$null, [ref]$errors)
    foreach ($e in $errors) { $bad += "$($_.Name):$($e.Extent.StartLineNumber): $($e.Message)" }
    # PowerShell은 둥근 작은따옴표(U+2018, U+2019)도 작은따옴표로 읽어 문자열을 끊는다. 글자로 쓰려면 두 번 겹쳐 쓴다.
    $n = 0
    foreach ($line in [IO.File]::ReadAllLines($_.FullName)) {
        $n++
        if ($line -match "(?<![‘’])[‘’](?![‘’])") { $bad += "$($_.Name):${n}: 둥근 작은따옴표를 한 번만 씀(두 번 써야 함)" }
    }
}
Import-Module (Join-Path $PSScriptRoot 'Demo.psm1') -Force
foreach ($f in 'Start-DemoApp', 'Stop-DemoApp', 'Find-UiElement', 'Invoke-DemoClick', 'Invoke-DemoDrag', 'Send-DemoText',
    'Add-Caption', 'Add-Mask', 'Start-ClipRecording', 'Stop-ClipRecording', 'Save-DemoSnapshot', 'Restore-DemoSnapshot') {
    if (-not (Get-Command $f -ErrorAction SilentlyContinue)) { $bad += "Demo.psm1: $f 없음" }
}
if ($bad) { $bad | ForEach-Object { Write-Output "FAIL $_" }; exit 1 }
Write-Output 'PASS scripts ok'
