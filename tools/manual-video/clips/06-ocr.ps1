# 6단계 답안 OCR: 제거본 만들기 → 승인 → 엔진·계정 확인 → 실행. 실제 OCR 엔진을 쓴다(12쪽 사용량).
param([ValidateSet('claude', 'codex', 'gemini')][string]$Engine = 'codex')
Import-Module (Join-Path $PSScriptRoot '..\Demo.psm1') -Force

$kind = @{ claude = 'Claude'; codex = 'Codex'; gemini = 'Gemini' }[$Engine]
$email = '[\w.+-]+@[\w-]+(\.[\w-]+)+'

Invoke-DemoClip -Name '06-답안-OCR' -From 's5-linked' -To 's6-ocr' -Step 6 -Script {
    Add-Caption '6단계 답안 OCR: 개인정보를 지운 제거본만 외부 OCR로 보냅니다.' -HoldMs 3500
    Invoke-DemoButton '제거본 만들기' -Caption '[제거본 만들기]를 누르면 4단계에서 그린 개인정보 영역을 지운 그림을 만듭니다.'
    [void](Wait-UiText '제거본 승인 0 · 보류 0' -TimeoutSec 120)
    Start-Sleep -Seconds 3
    Open-DemoPage 2 -Caption '쪽마다 이름·학번이 지워졌는지 보고 승인합니다.' -CaptionHoldMs 3500
    Invoke-DemoButton '이 쪽 승인' -Caption '확인한 쪽은 [이 쪽 승인]을 누릅니다.' -CaptionHoldMs 2000
    Invoke-DemoButton '모두 승인' -Caption '실제로는 쪽마다 이렇게 확인합니다(영상에서는 첫 쪽만 보여 드립니다). 이름이 보이면 끌어 더 지우거나 보류하고, 모두 확인했으면 [모두 승인].' -CaptionHoldMs 3500

    # 3쪽의 [찾은 프로그램] 줄에는 이 PC의 사용자 폴더 경로가 나오고, 계정 확인 결과 줄에는 계정 정보가 나온다.
    # 자리는 쪽을 연 뒤에야 알 수 있으므로 3쪽을 누른 순간을 적어 두었다가, 3쪽을 떠날 때 그 순간부터
    # 4쪽을 누른 직후까지 가린다(쪽을 바꾸면 화면이 통째로 바뀐다).
    Open-DemoPage 3 -Caption '엔진·모델·추론 강도를 고릅니다.' -CaptionHoldMs 1500
    $t3 = Get-DemoLastClick
    Select-DemoComboItem -Combo (Find-UiNear -Label '엔진' -ControlType ComboBox -Direction Below) -Item "Kind = $kind," -Contains
    $right = (Find-UiNear -Label '추론 강도' -ControlType ComboBox -Direction Below).Current.BoundingRectangle.Right
    $cliRects = New-Object System.Collections.ArrayList
    $markCli = {
        $el = Find-UiElement -Name '찾은 프로그램' -Contains -ControlType Text -NoThrow -TimeoutSec 2
        if ($el) {
            $r = $el.Current.BoundingRectangle
            [void]$cliRects.Add([pscustomobject]@{ X = $r.Left - 2; Y = $r.Top - 2; Width = [Math]::Max($r.Width, $right - $r.Left) + 4; Height = $r.Height + 4 })
        }
    }
    & $markCli
    if ($kind -ne 'Gemini') {
        if ($cliRects.Count -eq 0) { throw '[찾은 프로그램] 줄을 찾지 못했습니다. 이 엔진의 CLI가 이 PC에 있어야 찍을 수 있습니다.' }
        Add-Caption '아래 줄에 이 PC에서 찾은 프로그램 위치가 나옵니다(영상에서는 가렸습니다).' -HoldMs 3000
        # 단추 위에 머물면 풍선 도움말이 가린 줄 위로 떠 반쯤 가려지므로, 단추를 가리킨 뒤 바로 위 빈칸으로 비켜 둔다.
        $point = {
            param([string]$Name, [string]$Caption, [int]$HoldMs)
            $b = Find-UiElement -Name $Name -ControlType Button
            Invoke-DemoHover -Element $b -Caption $Caption -HoldMs 100
            $r = $b.Current.BoundingRectangle
            Move-MouseSmooth ([int]($r.Left + $r.Width / 2)) ([int]($r.Top - 8)) -DurationMs 150
            Start-Sleep -Milliseconds $HoldMs
        }
        & $point '설치' '프로그램이 없으면 [설치]를 누릅니다. 그 회사의 공식 설치 명령이 PowerShell 창에서 실행됩니다.' 4000
        & $point '로그인' '로그인이 안 되어 있으면 [로그인]을 누릅니다. 브라우저에 그 회사의 로그인 화면이 열립니다. 끝나면 창을 닫고 [계정 확인]을 누릅니다.' 4500
    }
    # 계정 확인 결과 줄: [계정 확인]을 누르기 1초 전부터 3쪽을 떠날 때까지 덮는다. [로그인]·[설치]가 있으면 그 오른쪽부터.
    $btn = Find-UiElement -Name '계정 확인' -ControlType Button
    $br = $btn.Current.BoundingRectangle
    $left = $br.Right
    $last = Find-UiElement -Name '설치' -ControlType Button -NoThrow -TimeoutSec 1
    if ($last -and -not $last.Current.IsOffscreen) { $left = [Math]::Max($left, $last.Current.BoundingRectangle.Right) }
    $tAcct = Get-DemoTime
    Invoke-DemoButton '계정 확인' -Caption '[계정 확인]을 누릅니다. 결과 줄에는 계정 정보가 나오므로 영상에서는 가렸습니다.'
    [void](Wait-UiText '모델 학습 미사용 확인' -TimeoutSec 120)
    # 계정을 확인하면 모델 목록이 바뀌어 칸이 넓어질 수 있다. 넓어진 쪽에 맞춘다.
    $right = [Math]::Max($right, (Find-UiNear -Label '추론 강도' -ControlType ComboBox -Direction Below).Current.BoundingRectangle.Right)
    $acctRect = [pscustomobject]@{ X = $left + 4; Y = $br.Top - 2; Width = [Math]::Max(200, $right - $left - 4); Height = $br.Height + 4 }
    $acct = if ($kind -eq 'Gemini') { Find-UiNear -Label '계정 확인' -ControlType Text -Direction Right -LabelIndex 1 } else { Find-UiNear -Label '설치' -ControlType Text -Direction Right }
    $acctExtra = if ($acct.Current.Name -match $email) { $acct.Current.BoundingRectangle } else { $null }
    $check = Find-UiElement -Name '이 계정에서 입력·출력이' -Contains -ControlType CheckBox
    Invoke-DemoClick -Element $check -Caption '처음 쓰는 계정이면 모델 학습·제품 개선 미사용 설정을 공식 안내에서 확인한 뒤 체크합니다.' -CaptionHoldMs 3500
    Invoke-DemoButton '확인 기록' -CaptionHoldMs 1500
    & $markCli   # 그사이 화면이 굴렀으면 바뀐 자리도 가린다.

    Open-DemoPage 4 -Caption 'OCR 실행: 승인한 쪽을 보냅니다.' -CaptionHoldMs 1500
    $t4 = (Get-DemoLastClick) + 0.3
    foreach ($r in $cliRects) { Add-Mask -Rect $r -At $t3 -Lead 0.05 -DurationSec ($t4 - $t3) }
    Add-Mask -Rect $acctRect -At $tAcct -DurationSec ($t4 - $tAcct)
    if ($acctExtra) { Add-Mask -Rect $acctExtra -At $tAcct -DurationSec ($t4 - $tAcct) }
    Invoke-DemoButton '체크한 쪽(없으면 남은 쪽)으로 시작' -Caption '[체크한 쪽(없으면 남은 쪽)으로 시작]을 누릅니다.'
    Add-Caption '끝난 쪽이 학생과 함께 바로 쌓이고 완료·실패 수가 갱신됩니다(기다리는 부분은 빠르게 돌렸습니다).' -HoldMs 3000
    Add-Speedup
    # 끝나면 'OCR 실행이 끝났습니다' 알림이 뜨고 실행 기록이 '완료 12/12'가 된다(OcrViewModel).
    [void](Wait-UiText '(OCR 실행이 끝났습니다|완료 12 ?/ ?12)' -TimeoutSec 1800)
    Stop-Speedup
    Add-Caption '한도·네트워크 문제로 멈춰도 완료한 쪽은 다시 보내지 않습니다. 미확인·실패한 쪽은 ‘‘미확인 · 실패 쪽 다시 보내기’’에서 다시 보냅니다.' -HoldMs 5000
}
