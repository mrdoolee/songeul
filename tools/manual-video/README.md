# 손글 사용법 영상 도구

1~8단계 사용법 영상을 가상 자료로 다시 찍는 스크립트입니다. 9단계(학생 조회)와 설치는 영상이 없고 목차 페이지의 안내만 있습니다.

## 필요한 것

- ffmpeg: `winget install --id Gyan.FFmpeg -e`
- 손글 패키지: `scripts/package.ps1`로 만든 `artifacts/Songeul-<버전>-win-x64/Songeul.exe`
- 가상 자료: `$env:SONGEUL_DEMO_OUT='C:\손글데모자료'; dotnet test tests/Songeul.App.Tests --filter ManualDemoData`
- 6단계를 찍으려면 로그인된 OCR 엔진 하나(Claude 헤드리스·Codex·Gemini API). 12쪽만큼 사용량이 듭니다.

## 찍기

평소 쓰는 손글을 끄고 실행합니다. 영상용 손글은 `C:\손글데모\data`(`SONGEUL_DATA_DIR`)만 씁니다. 실제 자료(`%LOCALAPPDATA%\Songeul`, `문서\Songeul`)는 건드리지 않습니다.

```powershell
.\tools\manual-video\Record-All.ps1 -Engine codex   # 01~08을 차례로(6단계 엔진: claude|codex|gemini)
.\tools\manual-video\clips\04-regions.ps1      # 한 단계만 다시(앞 단계 스냅숏 필요)
.\tools\manual-video\Render.ps1                # 자막·클릭 표시·가림을 입히고 전체 영상과 목차를 만듦
```

- 손글 창은 주 모니터 가운데에 논리 1440×816(정품 인증 표시를 피하려고 높이를 줄임)으로 놓고 그 자리만 녹화합니다. 손글은 시스템 DPI 방식이라 주 모니터에서 찍어야 선명합니다.
- 단계가 끝날 때마다 데이터 폴더를 `artifacts/manual/snapshots/sN-이름`으로 복사합니다. 각 단계는 앞 단계 스냅숏에서 시작합니다.
- 결과물은 `artifacts/manual/`에 생깁니다(git 제외): `raw/`(원본 녹화·이벤트 로그), `NN-이름.mp4`, `손글-사용법-전체.mp4`, `index.html`.

## 배경 음악

```powershell
.\tools\manual-video\Render.ps1 -Music 'C:\손글데모자료\starostin-educational-educational-music-569134.mp3'
```

- 지금 쓰는 곡: Pixabay [Educational - Educational Music](https://pixabay.com/music/corporate-educational-educational-music-569134/)(STAROSTIN, 11:58, Pixabay Content License). **Content ID 등록 곡**이라 YouTube에 올리면 저작권 신고가 들어올 수 있습니다. 다운로드 기록(페이지 주소·파일 이름)을 남겨 두고, 신고가 오면 Pixabay 라이선스로 이의 제기합니다.
- `-MusicDb`(기본 -15)로 원곡(약 -9 LUFS)을 약 -24 LUFS로 낮춥니다. 단계별 영상은 곡 처음부터, 전체 영상은 한 곡이 끝까지 이어지게 깔고, 앞 1.5초·끝 3초는 서서히 키우고 줄입니다.
- 음악 파일은 저장소에 넣지 않습니다(Pixabay는 음원만 따로 나누는 것을 허용하지 않음).

## 안전장치

- 데모는 `C:\손글데모` 아래만 씁니다. 앱 실행·스냅숏 복원(`robocopy /MIR`) 전에 경로가 그 아래인지, 실제 자료 폴더가 아닌지, 정션·링크가 없는지 확인합니다(`Assert-DemoPath`).
- `Connect-DemoApp`은 데모가 띄운 손글(`C:\손글데모\app.pid`)에만 붙습니다.
- 손글의 열기·저장 창은 Windows가 기억한 마지막 폴더(교사의 실제 폴더)로 열립니다. 녹화 전에 `HKCU\...\Explorer\ComDlg32`를 `artifacts/manual/comdlg32-backup.reg`로 백업하고 데모 자료 폴더로 한 번 열어 둡니다. 끝나면 백업을 덮어써 되돌립니다(키를 지우지 않음). 백업 파일에는 실제 폴더 경로가 들어 있으니 나누지 마세요.
- 끝까지 성공한 녹화에만 `raw/<이름>.ok`가 생기고, `Render.ps1`은 그 녹화만 씁니다.
- 6단계의 [계정 확인] 결과 줄은 누르기 전부터 영상 끝까지 불투명하게 덮습니다.
- 녹화는 화면의 그 자리를 그대로 찍습니다. 녹화 중에는 다른 창·알림을 띄우지 마세요(가능하면 집중 모드).

## 확인

`.\tools\manual-video\Test-Scripts.ps1`: 스크립트 문법과 UTF-8 BOM, 둥근 작은따옴표를 확인합니다. PowerShell 5.1은 BOM이 없으면 한글을 깨뜨리고, ‘ ’를 작은따옴표로 읽습니다.

`.\tools\manual-video\Test-Safety.ps1`: 데모 경로 격리, 자막 시각, 빨리 감기 구간 계산을 앱 없이 확인합니다.

완성본은 2초마다 프레임을 뽑아 실제 학생 이름, 교사 이메일, `C:\Users\` 경로, 다른 창이 보이지 않는지 봅니다.
