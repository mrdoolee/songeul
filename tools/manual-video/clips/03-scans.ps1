# 3단계 스캔 가져오기: 묶음 PDF(박가상 2쪽 빠짐) → 경계 바로잡기 → 늦게 찾은 쪽 붙이기
Import-Module (Join-Path $PSScriptRoot '..\Demo.psm1') -Force

function Get-PageButton([int]$Sequence, [string]$Name) {
    $card = Find-UiElement -Name "Sequence = $Sequence," -Contains -ControlType DataItem -IncludeOffscreen -TimeoutSec 1
    Find-UiElement -Root $card -Name $Name -ControlType Button -IncludeOffscreen
}

Invoke-DemoClip -Name '03-스캔-가져오기' -From 's2-assignment' -To 's3-scans' -Step 3 -PickAssignmentOnCamera -Script {
    Add-Caption '3단계 스캔 가져오기: JPG 파일·폴더나 묶음 PDF를 가져옵니다. 파일 탐색기에서 끌어다 놓아도 됩니다.' -HoldMs 4000
    Select-DemoAssignment -Caption '3단계부터는 오른쪽 위 ‘‘과제’’ 칸에서 작업할 과제를 고릅니다.'
    Invoke-DemoButton 'JPG·PDF 파일 가져오기' -Caption '학급 전체를 스캔한 묶음 PDF를 고릅니다.'
    Select-DialogFile -FileName '식물관찰-묶음.pdf'
    Wait-UiElement '스캔 11쪽을 가져왔습니다' -Contains -TimeoutSec 60
    Add-Caption '원본은 그대로 두고 과제의 ‘‘처리전’’ 폴더에 사본을 만듭니다.' -HoldMs 3000
    Open-DemoPage 2 -Caption '가져온 결과를 확인합니다.' -CaptionHoldMs 2500
    Open-DemoPage 3 -Caption '한 학생의 쪽이 한 줄로 묶였는지 봅니다.' -CaptionHoldMs 2500

    $warn = { Find-UiElement -Name 'Warning = 쪽 수가 과제 설정보다 적습니다' -Contains -ControlType ListItem -IncludeOffscreen -TimeoutSec 1 }
    Invoke-DemoHover -Element (Show-UiElement $warn -WheelAt Center) -Caption '4번 제출 건이 2쪽뿐입니다. 박가상이 2쪽을 빠뜨려 3번부터 묶음이 밀렸습니다.' -HoldMs 4000
    $split = Show-UiElement { Get-PageButton 9 '여기서 새 제출 건' } -WheelAt Center
    Invoke-DemoClick -Element $split -Caption '최가상의 1쪽에서 [여기서 새 제출 건]을 누릅니다.' -CaptionHoldMs 3000

    Open-DemoPage 1 -Caption '나중에 따로 스캔한 박가상의 2쪽을 가져옵니다.'
    Invoke-DemoButton 'JPG·PDF 파일 가져오기'
    Select-DialogFile -FileName '박가상-2쪽.jpg'
    Wait-UiElement '스캔 1쪽을 가져왔습니다' -Contains -TimeoutSec 60
    Open-DemoPage 3
    Invoke-DemoClick -Element (Show-UiElement { Find-UiNear -Label '누락 쪽을 붙일 제출 건 번호' -ControlType Edit -Direction Right } -WheelAt Center) `
        -Caption '붙일 제출 건 번호(3)와 몇 쪽 자리인지(2)를 적습니다.'
    Send-DemoText '3'
    Invoke-DemoClick -Element (Find-UiNear -Label '몇 쪽 자리' -ControlType Edit -Direction Right)
    Send-DemoText '2'
    $attach = Show-UiElement { Get-PageButton 12 '누락 쪽으로 붙이기 / 떼기' } -WheelAt Center
    Invoke-DemoClick -Element $attach -Caption '가져온 쪽에서 [누락 쪽으로 붙이기 / 떼기]를 누릅니다.' -CaptionHoldMs 2000
    $third = Show-UiElement { Find-UiElement -Name 'Index = 3,' -Contains -ControlType ListItem -IncludeOffscreen -TimeoutSec 1 } -WheelAt Center
    Invoke-DemoHover -Element $third -Caption '박가상의 제출 건이 1·2·3쪽 순서로 맞춰졌습니다.' -HoldMs 4000
}
