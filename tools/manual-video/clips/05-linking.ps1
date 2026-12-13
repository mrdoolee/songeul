# 5단계 학생 연결
Import-Module (Join-Path $PSScriptRoot '..\Demo.psm1') -Force

Invoke-DemoClip -Name '05-학생-연결' -From 's4-regions' -To 's5-linked' -Step 5 -Script {
    Add-Caption '5단계 학생 연결: 식별 칸을 읽어 누구 학습지인지 정합니다.' -HoldMs 3500
    Invoke-DemoButton '식별 칸 읽기' -Caption '[식별 칸 읽기]를 누릅니다. 이 PC 안에서만 읽습니다.'
    Wait-UiElement '자동 연결 4' -TimeoutSec 120
    Add-Caption '읽은 칸이 모두 한 학생과 맞으면 자동으로 연결합니다.' -HoldMs 3500
    Open-DemoPage 2 -Caption '확인 필요 건 확정: 칸 그림을 보며 연결을 확인합니다.' -CaptionHoldMs 3000
    Invoke-DemoClick -Element (Find-UiElement -Name '제출 건 3' -ControlType Text) -Caption '제출 건을 고르면 오른쪽에 읽은 칸이 나옵니다.' -CaptionHoldMs 2500
    $search = Find-UiNear -Label '학번 또는 이름으로 찾기' -ControlType Edit -Direction Below
    Invoke-DemoClick -Element $search -Caption '자동으로 연결되지 않은 건은 학번이나 이름을 입력해 찾습니다(여기서는 이미 연결된 건으로 보여 드립니다).'
    Send-DemoText '박가상' -PerCharMs 150
    Add-Caption '비슷한 학생부터 나옵니다. Enter를 누르면 맨 위 학생으로 확정하고 다음 건으로 넘어갑니다.' -HoldMs 3500
    Send-DemoKey 0x0D
    Add-Caption '모든 제출 건이 연결되면 6단계 답안 OCR로 넘어갑니다.' -HoldMs 3500
}
