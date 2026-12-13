# 7단계 검토 · 정리: 원본·결과 대조 → 답 고치기 → 확대 → 박스 지정 안내 → 전문 크게 보기 → 파일 정리
Import-Module (Join-Path $PSScriptRoot '..\Demo.psm1') -Force

Invoke-DemoClip -Name '07-검토-정리' -From 's6-ocr' -To 's7-reviewed' -Step 7 -Prepare { Open-DemoPage 1 } -Script {
    Add-Caption '7단계 검토 · 정리: 왼쪽 원본과 오른쪽 OCR 결과를 보며 답을 고칩니다.' -HoldMs 3500
    Invoke-DemoClick -Element (Find-UiElement -Name '제출 건 2' -ControlType Text) `
        -Caption '제출 건을 고르면 원본과 OCR 결과가 나란히 보입니다.' -CaptionHoldMs 3000
    Invoke-DemoClick -Element (Find-UiElement -Name '2쪽' -ControlType Text) -Caption '쪽을 바꿔 가며 봅니다.' -CaptionHoldMs 2500
    $answer = Find-UiNear -Label '관찰 날씨' -ControlType Edit -Direction Below
    Clear-AndType -Element $answer -Text '흐리고 습했다' -Caption '답이 원본과 다르면 오른쪽 칸에서 고쳐 적습니다(이 답은 맞게 읽혀 같은 글자로 보여 드립니다).'
    Invoke-DemoButton '수정 저장' -Caption '[수정 저장]을 누르면 고친 답이 저장됩니다.' -CaptionHoldMs 2500

    $slider = Find-UiNear -Label '확대' -ControlType Slider -Direction Right
    Invoke-DemoClick -Element $slider -Caption '[확대]로 원본을 키운 뒤 끌어서 옮겨 볼 수 있습니다.'
    1..6 | ForEach-Object { Send-DemoKey 0x27 }
    Start-Sleep -Milliseconds 1500
    1..6 | ForEach-Object { Send-DemoKey 0x25 }

    $box = Find-UiElement -Name '박스 지정(다시 읽기)' -ControlType CheckBox
    Invoke-DemoClick -Element $box -Caption 'OCR이 놓친 부분이 있으면 [박스 지정(다시 읽기)]를 켜고 원본 위를 끌어 지정합니다. 그 부분만 다시 읽습니다(영상에서는 켜는 곳만 보여 드립니다).' -CaptionHoldMs 4500
    Invoke-DemoClick -Element $box -CaptionHoldMs 800

    Invoke-DemoButton '전문 크게 보기' -Caption '접혀 있는 전문(페이지 전체 글자)은 [전문 크게 보기]로 원본과 나란히 펼쳐 고칩니다.' -CaptionHoldMs 4500
    Invoke-DemoButton '닫기' -CaptionHoldMs 1000

    Open-DemoPage 2 -Caption '파일 정리는 자동입니다. 연결과 OCR이 끝난 제출 건은 ‘‘처리됨’’ 폴더에 학번_이름_과제명으로 정리됩니다.' -CaptionHoldMs 5000
    Invoke-DemoHover -Element (Find-UiElement -Name '분류안됨 폴더' -ControlType Button) `
        -Caption '확인이 필요한 건은 ‘‘분류안됨’’ 폴더로 갑니다. 폴더 단추로 바로 열어 볼 수 있습니다.' -HoldMs 4500
}
