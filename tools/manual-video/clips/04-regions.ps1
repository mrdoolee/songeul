# 4단계 영역 · 문항: 식별 칸·개인정보 영역 그리기(확대 포함) → 모든 제출 건 확인 → 문항 3개 → 저장
Import-Module (Join-Path $PSScriptRoot '..\Demo.psm1') -Force

$root = [System.Windows.Automation.AutomationElement]::RootElement

function Select-RegionKind([string]$Label, [string]$Caption) {
    $combo = Show-UiElement { Find-UiNear -Label '그릴 영역' -ControlType ComboBox -Direction Right -TimeoutSec 1 }
    Select-DemoComboItem -Combo $combo -Item "Label = $Label }" -Contains -Caption $Caption
}

function Select-SheetPage([int]$Page, [string]$Caption) {
    $combo = Show-UiElement { Find-UiNear -Label '쪽' -ControlType ComboBox -Direction Right -TimeoutSec 1 }
    Select-DemoComboItem -Combo $combo -Item "$Page" -Caption $Caption
    Start-Sleep -Milliseconds 800
}

function Show-Scan { [void](Show-UiElement { Find-UiElement -AutomationId 'View' }) }

function Add-Question([double]$Y1, [double]$Y2, [string]$Name, [string]$Caption, [string]$Accumulate) {
    Show-Scan
    Invoke-DemoBox 0.04 $Y1 0.965 $Y2 -Caption $Caption
    Start-Sleep -Milliseconds 1500
    $last = (Get-UiCount -Name '문항 이름' -ControlType Text) - 1
    $nameBox = Find-UiNear -Label '문항 이름' -LabelIndex $last -ControlType Edit -Direction Below
    Clear-AndType -Element $nameBox -Text $Name -Caption '인쇄된 문항 제목을 읽어 이름을 채웁니다. 짧게 고쳐 적어도 됩니다.'
    if ($Accumulate) {
        $last = (Get-UiCount -Name '누적 관찰 문항으로 이어 붙이기' -ControlType CheckBox) - 1
        Invoke-DemoClick -Element (Find-UiElement -Name '누적 관찰 문항으로 이어 붙이기' -ControlType CheckBox -Index $last) `
            -Caption '‘‘누적 관찰 문항으로 이어 붙이기’’에 체크하면 8단계에서 학생마다 날짜순으로 모입니다.' -CaptionHoldMs 2500
        $n = 0
        while (Find-UiElement -AutomationId 'PART_EditableTextBox' -Index $n -TimeoutSec 0 -NoThrow) { $n++ }
        $edit = Find-UiElement -AutomationId 'PART_EditableTextBox' -Index ($n - 1)
        Invoke-DemoClick -Element $edit -Caption '새 이름을 적으면 새 누적 관찰 문항이 됩니다.'
        Send-DemoText $Accumulate
    }
    Invoke-DemoButton '확인' -Caption '학생 이름이 섞이지 않았는지 보고 [확인]을 누릅니다.' -CaptionHoldMs 1500
}

Invoke-DemoClip -Name '04-영역-문항' -From 's3-scans' -To 's4-regions' -Step 4 -Script {
    Add-Caption '4단계 영역 · 문항: 가져온 스캔 위에 식별 칸과 개인정보 영역을 끌어서 그립니다.' -HoldMs 4000
    Show-Scan
    Add-Caption '식별 칸은 학번·이름 등을 이 PC 안에서만 읽는 자리입니다.' -HoldMs 3000
    $p = Get-PagePoint 0.75 0.15
    Invoke-DemoWheel -X $p.X -Y $p.Y -Notches 3 -Ctrl -Caption '작은 칸은 스캔 위에서 Ctrl을 누른 채 휠을 돌려 확대해서 그립니다.'
    Start-Sleep -Milliseconds 1000
    Invoke-DemoBox 0.54 0.122 0.96 0.176 -Caption '그릴 영역 ‘‘학번’’을 고른 채 학번 칸을 끌어 그립니다.'
    Select-RegionKind '이름' -Caption '그릴 영역을 ‘‘이름’’으로 바꾸고 이름 칸도 그립니다.'
    Invoke-DemoBox 0.54 0.172 0.96 0.226
    $a = Get-PagePoint 0.45 0.40; $b = Get-PagePoint 0.45 0.30
    Invoke-DemoDrag -FromX $a.X -FromY $a.Y -ToX $b.X -ToY $b.Y -Right -Caption '확대한 뒤에는 오른쪽 단추를 누른 채 끌어 화면을 옮깁니다.'
    Start-Sleep -Milliseconds 1000
    Invoke-DemoButton '맞춤' -Caption '[맞춤]을 누르면 쪽 전체가 다시 보입니다.' -CaptionHoldMs 1500
    Select-RegionKind '개인정보(지울 영역)' -Caption '개인정보 영역은 외부 OCR로 보내기 전에 지울 자리입니다.'
    Invoke-DemoBox 0.53 0.07 0.975 0.235 -Caption '반·학번·이름 칸을 모두 덮게 그립니다.'
    Select-SheetPage 3 -Caption '3쪽의 확인 서명 자리도 개인정보 영역으로 그립니다.'
    Show-Scan
    Invoke-DemoBox 0.04 0.835 0.74 0.905
    Select-SheetPage 1
    Invoke-DemoButton '›' -Caption '[‹] [›]로 다른 학생 쪽을 넘겨 보며 자리가 맞는지 확인합니다.' -CaptionHoldMs 1500
    Invoke-DemoButton '›' -CaptionHoldMs 1500

    Open-DemoPage 2 -Caption '모든 학생의 같은 쪽에 영역을 겹쳐 봅니다. 비켜난 쪽을 누르면 그리기 화면에서 열립니다.' -CaptionHoldMs 4000
    Invoke-DemoClick -Element (Find-UiElement -Name '개인정보를 지운 모습으로 보기' -Contains -ControlType CheckBox) `
        -Caption '‘‘개인정보를 지운 모습으로 보기’’를 켜면 외부 OCR로 나가는 모습 그대로 보입니다.' -CaptionHoldMs 4000

    Open-DemoPage 3 -Caption '추출할 문항: 스캔 위에서 문항 하나(제목과 답 칸)를 끌어서 감싸면 문항이 추가됩니다.' -CaptionHoldMs 2000
    Add-Question 0.285 0.42 '잎 모양' '1쪽의 1번 문항을 감쌉니다.'
    Select-SheetPage 2 -Caption '2쪽으로 넘겨 2번 문항을 감쌉니다.'
    Add-Question 0.085 0.225 '관찰 날씨' $null
    Select-SheetPage 3 -Caption '3쪽의 3번 문항도 감쌉니다.'
    Add-Question 0.085 0.225 '느낀 점' $null '식물 관찰 소감'
    Add-Caption '문항을 하나라도 정하면 정한 문항만 뽑아 출력합니다.' -HoldMs 3000

    Open-DemoPage 4 -Caption '그린 영역과 문항을 한눈에 확인하고 저장합니다.' -CaptionHoldMs 3000
    Invoke-DemoButton '영역 · 문항 저장' -Caption '[영역 · 문항 저장]을 누릅니다.' -CaptionHoldMs 3000
}
