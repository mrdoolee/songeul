# 8단계 누적 · 출력: 과제 결과 XLSX·HWPX → 학생별 누적 → 학기 누적 내보내기
Import-Module (Join-Path $PSScriptRoot '..\Demo.psm1') -Force

Invoke-DemoClip -Name '08-누적-출력' -From 's7-reviewed' -To 's8-done' -Step 8 -Prepare { Open-DemoPage 1 } -Script {
    Add-Caption '8단계 누적 · 출력: 과제 결과와 학생별 누적 답을 XLSX·HWPX로 저장합니다.' -HoldMs 3500
    Invoke-DemoButton 'XLSX로 내보내기' -Caption '이 과제의 결과를 [XLSX로 내보내기]로 저장합니다.'
    Select-DialogFile -FileName '식물 관찰 학습지_결과.xlsx'
    Start-Sleep -Seconds 2
    Invoke-DemoHover -Element (Find-UiElement -Name 'HWPX를 학생당 한 파일로' -Contains -ControlType CheckBox) `
        -Caption 'HWPX는 한 문서로도, 학생당 한 파일로도 만듭니다.' -HoldMs 3000
    Invoke-DemoButton 'HWPX로 내보내기' -Caption '[HWPX로 내보내기]를 누르면 한글 문서로 저장합니다.'
    Select-DialogFile -FileName '식물 관찰 학습지_결과.hwpx'
    Start-Sleep -Seconds 3

    Open-DemoPage 2 -Caption '학생별 누적 확인: 누적 관찰 문항의 답이 학생마다 날짜순으로 모입니다.' -CaptionHoldMs 3500
    Invoke-DemoClick -Element (Find-UiElement -Name '2-1 2103 박가상' -ControlType Text) -Caption '학생을 고르면 그 학생의 누적 답이 나옵니다.' -CaptionHoldMs 3000
    Invoke-DemoHover -Element (Find-UiElement -Name '원본' -ControlType Button) -Caption '[원본]을 누르면 그 답의 스캔 원본이 열립니다.' -HoldMs 3500

    Open-DemoPage 3 -Caption '학기 누적 내보내기: 학기 전체 누적 결과를 XLSX·HWPX로 저장합니다.' -CaptionHoldMs 2500
    Invoke-DemoButton '누적 XLSX로 내보내기'
    Select-DialogFile -FileName '2026학년도 2학기 누적.xlsx'
    Start-Sleep -Seconds 2
    Add-Caption '만든 파일은 학교의 개인정보 지침에 따라 보관하고 나눠 주세요.' -HoldMs 4000
}
