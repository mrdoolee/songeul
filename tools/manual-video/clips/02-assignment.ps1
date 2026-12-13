# 2단계 과제 만들기
Import-Module (Join-Path $PSScriptRoot '..\Demo.psm1') -Force

Invoke-DemoClip -Name '02-과제-만들기' -From 's1-roster' -To 's2-assignment' -Step 2 -Script {
    Add-Caption '2단계 과제 만들기: 과제 이름·배정일·쪽수와 대상 학생을 정합니다.' -HoldMs 3500
    Invoke-DemoButton '새 과제' -Caption '[새 과제]를 누르면 바로 다음 쪽으로 넘어갑니다.' -CaptionHoldMs 1500
    Invoke-DemoClick -Element (Find-UiNear -Label '과제 이름' -ControlType Edit -Direction Below) -Caption '과제 이름을 적습니다.'
    Send-DemoText '식물 관찰 학습지'
    Clear-AndType -Element (Find-UiElement -AutomationId 'PART_TextBox') -Text '2026-09-10' -Caption '배정일을 적습니다.'
    Select-DemoComboItem -Combo (Find-UiNear -Label '학생당 쪽수' -ControlType ComboBox -Direction Below) -Item '3' `
        -Caption '학생당 쪽수를 고릅니다(1~10쪽). 이 학습지는 3쪽입니다.'
    Invoke-DemoClick -Element (Find-UiNear -Label '인쇄된 학년 (선택)' -ControlType Edit -Direction Below) `
        -Caption '학습지에 학년이 인쇄돼 있으면 적습니다(선택).'
    Send-DemoText '2'
    Invoke-DemoClick -Element (Find-UiElement -Name '2-1' -ControlType CheckBox) `
        -Caption '대상 학급을 고르면 학생이 바로 나옵니다. 내지 않아도 되는 학생은 체크를 풉니다.' -CaptionHoldMs 3500
    Invoke-DemoButton '다음: 3.' -Contains
    Invoke-DemoButton '과제 저장' -Caption '[과제 저장]을 누르면 작업 폴더가 생겨 스캔을 가져올 수 있습니다.' -CaptionHoldMs 3500
}
