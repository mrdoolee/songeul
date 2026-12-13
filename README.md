# 손글 (Songeul)

학습지 스캔 정리 · 답안 OCR. 한 학급이 낸 같은 학습지를 스캔해 학생별로 정리하고, 이름·학번을 지운 그림만 외부 OCR에 보내 답안을 문항별로 옮겨 적는 교사용 Windows 앱입니다.

- 버전 0.1.0
- 소개·내려받기: https://songeul-trdoolee.vercel.app
- Windows 10·11 64비트에서 `Songeul-0.1.0-Setup.exe`로 설치합니다. 관리자 권한도, .NET 설치도 필요 없습니다.
- 공개된 설치 파일은 [GitHub 릴리스](https://github.com/mrdoolee/songeul/releases/latest)에서 받을 수 있습니다.
- 사용법: [사용 안내](docs/guide/사용%20안내.md) (앱 왼쪽 아래 [사용 설명서]와 같은 글)
- 사용법 영상: [1~8단계 따라 하기(유튜브)](https://youtu.be/dJodgFRHIAA) (앱 왼쪽 아래 [영상으로 보기])

## 주요 기능

왼쪽 메뉴의 아홉 단계를 위에서 아래로 따라갑니다.

| 묶음 | 단계 | 하는 일 |
| --- | --- | --- |
| 준비 | 1 학기 · 명단 | 명렬표 XLSX를 가져옵니다. 학번 열 형식과 학년·반·번호 형식을 모두 받습니다. |
| | 2 과제 만들기 | 과제 이름, 학생당 쪽수(1~10쪽), 대상 학급을 정합니다. |
| 과제 처리 | 3 스캔 가져오기 | JPG 파일·폴더나 묶음 PDF를 가져와 쪽수에 맞춰 학생 한 명씩 묶습니다. 원본은 그대로 두고 사본으로 작업합니다. |
| | 4 영역 · 문항 | 스캔 위에 식별 칸(학번·이름 등)과 지울 개인정보 영역, 뽑을 문항 자리를 그립니다. |
| | 5 학생 연결 | 식별 칸을 이 PC 안에서 읽어 명단과 맞춥니다. 맞지 않는 건은 선생님이 확정합니다. |
| | 6 답안 OCR | 개인정보를 지운 제거본을 쪽마다 승인한 뒤, 고른 엔진으로 답을 문항별로 옮겨 적습니다. |
| | 7 검토 · 정리 | 원본과 OCR 결과를 나란히 보며 고치고, 파일을 `학번_이름_과제명`으로 정리합니다. |
| 결과 활용 | 8 누적 · 출력 | 학생별 답을 날짜순으로 모아 보고, 과제별·학기 누적 결과를 XLSX·HWPX로 저장합니다. |
| | 9 학생 조회(선택) | 학생이 QR 카드 링크와 학번으로 자기 제출 여부와 답을 봅니다. 선생님 본인의 Google 계정에 만든 Apps Script로 운영합니다. 제출 현황표는 XLSX·HWPX로 저장합니다. |

- **여러 쪽 학습지**: 묶음 경계가 어긋나거나 빠진 쪽을 나중에 가져와도 제출 건을 나누고 붙여 바로잡습니다.
- **멈춰도 이어서**: 사용량 한도·네트워크 문제로 멈춰도 끝난 쪽은 다시 보내지 않고, 결과가 안 온 쪽만 골라 다시 보냅니다.
- **박스로 다시 읽기**: 놓친 부분만 원본 위에 지정해 다시 읽습니다.

## OCR 엔진 연결

아래 셋 가운데 하나를 연결합니다. 1~5단계(명단·과제·스캔·영역·학생 연결)는 엔진 없이 씁니다.

| 엔진 | 필요한 것 | 모델 학습 미사용 설정 |
| --- | --- | --- |
| Claude 헤드리스 | Claude 유료 구독(Pro·Max 등)과 [Claude Code](https://code.claude.com/docs/en/setup). Claude 데스크톱 앱만으로는 안 됩니다. | claude.ai → 설정 → 개인정보 → 모델 개선 끄기 |
| GPT 헤드리스 | ChatGPT 유료 구독(Plus·Pro 등)과 Codex 앱 또는 [Codex CLI](https://developers.openai.com/codex/cli). Codex 앱에 로그인해 두었다면 따로 설치할 것이 없습니다. | chatgpt.com → 설정 → 데이터 제어 → 모델 개선 끄기 |
| Gemini API | 결제 계정이 연결된 Google Cloud 프로젝트의 API 키 | 유료(결제) 프로젝트의 API 사용은 제품 개선에 쓰이지 않음 |

Claude·GPT는 6단계의 [설치]·[로그인] 버튼으로 각 회사의 공식 설치 명령과 로그인 명령을 PowerShell 창에서 실행합니다. 로그인 정보는 각 프로그램이 저장하며 앱은 읽거나 보관하지 않습니다. 처음 쓰는 계정이면 모델 학습·제품 개선 미사용 설정을 확인했다는 표시를 해야 보낼 수 있습니다.

## 개인정보 보호

- 명렬표, 스캔 사본, 학생 연결, OCR 결과는 선생님 PC에만 저장합니다. 제작자는 서버를 운영하지 않고 사용 통계도 모으지 않습니다.
- 학생 연결에 쓰는 식별 칸은 앱에 들어 있는 글자 인식 모델로 이 PC 안에서만 읽습니다.
- 외부 OCR에는 개인정보 영역을 지운 제거본 중 선생님이 승인한 것만 보냅니다. 영역을 바꾸면 다시 승인해야 하고, 보내기 직전에 그림이 바뀌지 않았는지 확인합니다.
- 문항 이름과 판독 규칙에 명단의 이름, 학번, PC 경로가 들어 있으면 보내지 않습니다.
- API 키와 학생 조회용 토큰은 현재 Windows 사용자만 풀 수 있게 암호화(DPAPI)해 저장합니다.
- 학생이 답 칸에 직접 쓴 이름은 앱이 찾아 지우지 못합니다. 제거본을 승인하기 전에 확인해 주세요.
- Claude Code와 Codex는 앱이 넘긴 내용에 계정·환경 정보를 덧붙여 보낼 수 있습니다. 앱은 이들을 임시 폴더에서 도구·웹 검색·세션 저장을 끈 채로 실행해 이런 정보를 줄입니다.

자세한 내용은 [개인정보 처리방침](docs/privacy-policy.md)을 확인해 주세요.

## 저장소 구성

```
src/Songeul.Core            도메인 규칙(명단, 과제, 묶음, 학생 대조, OCR 상태·재시도, 현재 제출본, 일괄 정정)
src/Songeul.Infrastructure  SQLite 저장, XLSX, PC 안 식별 칸 인식(ONNX), 제거본, OCR 엔진·실행기, 파일 보관, XLSX·HWPX 내보내기, 학생 조회 연동
src/Songeul.App             WPF 화면(.NET 10)
gas/                        학생 조회 Apps Script(Logic.js + Main.js)와 Node 테스트
tests/                      xUnit 테스트
installer/                  Inno Setup 설치 프로그램 정의
landing/                    배포용 랜딩 페이지 (Vite, React, Tailwind CSS)
docs/                       사용 안내, 개인정보 처리방침, 설계·계획 기록
```

## 개발

.NET 10 SDK가 필요합니다.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\fetch-rhwp.ps1   # HWPX 변환기(rhwp v0.9.1, SHA-256 고정)
dotnet test                                                       # 전체 테스트
node --test gas/test                                              # Apps Script 로직 테스트
$env:SONGEUL_LIVE = '1'; dotnet test --filter LiveEngineTests        # 로그인된 Claude·Codex CLI로 합성 학습지 실제 확인
```

실제 엔진 호출 시험(`LiveEngineTests`)은 사용량과 네트워크가 들어 기본 실행에서 빠집니다. 테스트는 코드로 만든 합성 학습지와 가상 학생만 씁니다.

학생 조회 Apps Script는 앱이 `Logic.js`와 `Main.js`를 한 파일로 합치고 교사 토큰을 채워 9단계 [코드 복사]로 내줍니다. 개발 시험 배포는 `scripts\deploy-gas.ps1 -Token <토큰>`(clasp)으로 합니다.

설치 파일:

```powershell
winget install --id JRSoftware.InnoSetup -e --scope user   # 처음 한 번
powershell -ExecutionPolicy Bypass -File scripts\package.ps1
```

`artifacts\Songeul-<버전>-Setup.exe`가 생깁니다. 현재 사용자 설치 프로그램이며 시작 메뉴·바탕 화면 바로 가기와 ‘설치된 앱’ 제거 항목을 만들고, 제거할 때 학생 자료는 남깁니다. 설치 폴더에는 `사용 안내.md`, `개인정보 처리방침.md`, `THIRD_PARTY_NOTICES.md`가 함께 들어갑니다.

랜딩 페이지:

```bash
cd landing
npm ci
npm run dev
npm run build        # → landing/dist/
```

## 알아 두세요

- 보조 도구입니다. 학생 연결과 OCR 결과는 선생님이 직접 확인해 주세요.
- 출력 파일과 스캔은 학교의 개인정보 지침에 따라 보관하고 파기해 주세요.
- 앱을 지워도 학생 자료는 남습니다. 지우는 방법은 사용 안내의 ‘데이터 위치’를 보세요.
- OCR 엔진은 선생님 본인 PC에서 본인 계정으로 쓰세요.

## 만든 사람

- 제작: 두리쌤 · [Instagram](https://www.instagram.com/trdoolee) · [Blog](https://blog.naver.com/trdoolee)

## 라이선스

[MIT License](LICENSE)로 배포합니다. 사용·복사·수정·재배포가 자유롭고, 배포할 때 저작권 표시와 라이선스 전문을 함께 넣어 주세요. 앱은 아무런 보증 없이 "있는 그대로" 제공됩니다.

- 식별 칸 인식 모델(PaddleOCR korean_PP-OCRv5_mobile_rec의 ONNX 변환본)은 Apache License 2.0을 따릅니다.
- 앱에 포함된 오픈소스 구성 요소의 전체 고지는 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)에 있습니다.
