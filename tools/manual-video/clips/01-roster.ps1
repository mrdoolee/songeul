# 1단계 학기 · 명단
Import-Module (Join-Path $PSScriptRoot '..\Demo.psm1') -Force

Invoke-DemoClip -Name '01-학기-명단' -From 's0-empty' -To 's1-roster' -Step 1 -Script {
    Add-Caption '1단계 학기 · 명단: 작업할 학기를 고르고 학생 명단을 가져옵니다.' -HoldMs 3500
    Select-DemoComboItem -Combo (Find-UiNear -Label '학기' -ControlType ComboBox -Direction Left) -Item '2' `
        -Caption '처음이면 학년도와 학기를 정하고 [학기 추가]를 누릅니다.'
    Invoke-DemoButton '학기 추가' -CaptionHoldMs 1500
    Invoke-DemoButton '다음: 2.' -Contains -Caption '다음 쪽으로 넘어갑니다.'
    Invoke-DemoHover -Element (Find-UiElement -Name '샘플 XLSX 저장' -ControlType Button) `
        -Caption '명렬표가 없으면 [샘플 XLSX 저장]으로 양식을 받아 학년·반·번호·이름을 채웁니다.' -HoldMs 4000
    Invoke-DemoButton '다음: 3.' -Contains
    Invoke-DemoButton '명단 XLSX 가져오기' -Caption '[명단 XLSX 가져오기]로 명단 파일을 고릅니다.'
    Select-DialogFile -FileName '명단.xlsx'
    Add-Caption '같은 쪽 아래에 미리보기가 나옵니다. 학번은 학년·반·번호로 만듭니다.' -HoldMs 4000
    Invoke-DemoButton '명단 반영' -Caption '확인했으면 [명단 반영]을 누릅니다.' -CaptionHoldMs 1500
    Invoke-DemoButton '다음: 4.' -Contains
    Add-Caption '현재 명단을 확인합니다. 잘못 들어간 학생은 줄 끝의 [수정]·[삭제]로 고칩니다.' -HoldMs 4500
}
