/**
 * 랜딩 페이지에서 바뀌는 값. 새 버전을 낼 때는 APP_VERSION만 바꾸고,
 * GitHub 릴리스 태그(v{APP_VERSION})에 같은 이름의 설치 파일을 올린다.
 * DOWNLOAD_URL을 비우면 내려받기 버튼은 페이지 아래 [내려받기] 안내로 이동한다.
 */
export const APP_NAME = "손글";
export const APP_NAME_EN = "Songeul";
export const APP_TAGLINE = "학습지 스캔 정리 · 답안 OCR";
export const APP_VERSION = "0.1.0";
export const DOWNLOAD_FILE = `Songeul-${APP_VERSION}-Setup.exe`;
export const SITE_URL = "https://songeul-trdoolee.vercel.app";
export const REPO_URL = "https://github.com/mrdoolee/songeul";
export const RELEASES_URL = `${REPO_URL}/releases`;
export const DOWNLOAD_URL = `${RELEASES_URL}/download/v${APP_VERSION}/${DOWNLOAD_FILE}`;
export const GUIDE_URL = `${REPO_URL}/blob/main/docs/guide/%EC%82%AC%EC%9A%A9%20%EC%95%88%EB%82%B4.md`;
export const PRIVACY_URL = "./privacy.html";
/** 유튜브에 올린 사용법 영상(1~8단계). 페이지에서는 누를 때만 개인정보 보호 강화 모드로 불러온다. */
export const VIDEO_ID = "dJodgFRHIAA";
export const VIDEO_URL = `https://youtu.be/${VIDEO_ID}`;
export const VIDEO_EMBED_URL = `https://www.youtube-nocookie.com/embed/${VIDEO_ID}?autoplay=1&rel=0`;
/** 공식 설치 안내. 앱의 [설치]·[로그인] 버튼도 같은 회사의 공식 명령을 쓴다. */
export const CLAUDE_SETUP_URL = "https://code.claude.com/docs/en/setup";
export const CODEX_SETUP_URL = "https://developers.openai.com/codex/cli";
export const GEMINI_KEY_URL = "https://aistudio.google.com/apikey";
