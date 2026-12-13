import { useEffect, useState, type ReactNode } from "react";
import {
  BookOpen,
  ChevronLeft,
  ChevronRight,
  Download,
  FileImage,
  FileSpreadsheet,
  KeyRound,
  Link2,
  Play,
  ScanSearch,
  ShieldCheck,
  Users,
} from "lucide-react";
import {
  APP_NAME,
  APP_NAME_EN,
  APP_TAGLINE,
  APP_VERSION,
  CLAUDE_SETUP_URL,
  CODEX_SETUP_URL,
  DOWNLOAD_FILE,
  DOWNLOAD_URL,
  GEMINI_KEY_URL,
  GUIDE_URL,
  PRIVACY_URL,
  RELEASES_URL,
  REPO_URL,
  VIDEO_EMBED_URL,
  VIDEO_URL,
} from "@/site";

/*
 * 글자 크기는 13 / 15 / 17 / 20 / 28·36 / 40~56 여섯 단계만 쓴다.
 * 바탕은 어두운 desk 하나와 밝은 canvas 하나, 카드만 흰색. 모서리는 카드 14, 단추·안쪽 칸 10, 작은 표식 6.
 */
const wrap = "mx-auto max-w-6xl px-5 sm:px-8";
const ext = { target: "_blank", rel: "noopener noreferrer" } as const;
const link = "font-medium text-blue-strong underline decoration-blue/40 underline-offset-4 hover:decoration-blue";

export function SiteHeader() {
  return (
    <header className="sticky top-0 z-30 border-b border-white/10 bg-desk text-white">
      <div className={`${wrap} flex h-16 items-center gap-6`}>
        <a href="#top" className="flex items-center gap-2.5" aria-label={`${APP_NAME} 처음으로`}>
          <img src="./logo.png" alt="" width={32} height={32} className="rounded-[8px] bg-white" />
          <span className="text-[17px] font-bold">{APP_NAME}</span>
          <span className="hidden text-[13px] text-white/50 sm:inline">{APP_NAME_EN}</span>
        </a>
        <nav aria-label="페이지 안내" className="ml-auto hidden items-center gap-1 md:flex">
          {[
            ["#flow", "사용 순서"],
            ["#video", "사용법 영상"],
            ["#screens", "실제 화면"],
            ["#privacy", "개인정보"],
            ["#engines", "OCR 엔진"],
          ].map(([href, label]) => (
            <a key={href} href={href} className="rounded-[8px] px-3 py-2 text-[15px] text-white/75 hover:bg-white/8 hover:text-white">
              {label}
            </a>
          ))}
        </nav>
        <a
          href={DOWNLOAD_URL || "#download"}
          className="ml-auto inline-flex h-9 items-center gap-2 rounded-[8px] bg-white px-3.5 text-[15px] font-semibold text-navy hover:bg-[#e6eefa] md:ml-2"
        >
          <Download className="size-4" /> 내려받기
        </a>
      </div>
    </header>
  );
}

function Heading({ id, children, lead, light }: { id: string; children: ReactNode; lead?: ReactNode; light?: boolean }) {
  return (
    <div className="max-w-3xl">
      <h2 id={id} className={`scroll-mt-24 text-[28px] leading-[1.3] font-bold tracking-[-0.03em] sm:text-[36px] ${light ? "text-white" : "text-navy"}`}>
        {children}
      </h2>
      {lead && <p className={`mt-3 text-[17px] leading-[1.7] ${light ? "text-white/70" : "text-ink-2"}`}>{lead}</p>}
    </div>
  );
}

/* ---- 사용 순서: 왼쪽에서 오른쪽으로 흐르는 한 줄 ---- */

const phases: { name: string; from: number; to: number }[] = [
  { name: "준비", from: 0, to: 1 },
  { name: "과제 처리", from: 2, to: 6 },
  { name: "결과 활용", from: 7, to: 8 },
];
const flow: [string, string][] = [
  ["학기 · 명단", "명렬표 XLSX를 가져옵니다."],
  ["과제 만들기", "과제 이름, 쪽수, 대상 학급을 정합니다."],
  ["스캔 가져오기", "JPG·PDF를 넣으면 학생별로 묶습니다."],
  ["영역 · 문항", "식별 칸, 지울 영역, 문항 자리를 그립니다."],
  ["학생 연결", "식별 칸을 PC 안에서 읽어 명단과 맞춥니다."],
  ["답안 OCR", "지운 그림을 승인하고 답을 옮겨 적습니다."],
  ["검토 · 정리", "원본과 대조해 고치고 파일을 정리합니다."],
  ["누적 · 출력", "학생별로 모아 XLSX·HWPX로 저장합니다."],
  ["학생 조회", "학생이 링크로 자기 답을 봅니다(선택)."],
];

export function FlowSection() {
  return (
    <section className="py-20 lg:py-24">
      <div className={wrap}>
        <Heading id="flow" lead="왼쪽 메뉴를 위에서 아래로 따라가면 됩니다. 학생 연결과 OCR 결과는 앱이 제안하고, 확정은 선생님이 합니다.">
          스캔에서 답안표까지 아홉 단계
        </Heading>
      </div>
      <div className="mx-auto mt-12 max-w-6xl overflow-x-auto px-5 pb-2 [scrollbar-width:thin] sm:px-8">
        <div className="min-w-[62rem]">
          <div className="grid grid-cols-9 gap-x-4">
            {phases.map((p) => (
              <div key={p.name} style={{ gridColumn: `${p.from + 1} / ${p.to + 2}` }}>
                <p className="text-[13px] font-semibold text-navy-2">{p.name}</p>
                <span aria-hidden="true" className="mt-2 block h-[2px] rounded-full bg-navy-2/25" />
              </div>
            ))}
          </div>
          <ol className="mt-7 grid grid-cols-9 gap-x-4">
            {flow.map(([title, body], i) => {
              const out = i === 5;
              return (
                <li key={title} className="relative">
                  {i < flow.length - 1 && <span aria-hidden="true" className="absolute top-[17px] right-[-0.6rem] left-[46px] h-px bg-navy-2/25" />}
                  <span
                    aria-hidden="true"
                    className={`grid size-9 place-items-center rounded-full text-[15px] font-semibold tabular-nums ${out ? "bg-blue text-white shadow-[0_6px_16px_-6px_rgba(59,125,216,.9)]" : "bg-white text-navy ring-1 ring-navy/15"}`}
                  >
                    {i + 1}
                  </span>
                  <h3 className="mt-4 text-[15px] font-semibold text-ink">
                    <span className="sr-only">{i + 1}단계 </span>
                    {title}
                  </h3>
                  <p className="mt-1 pr-1 text-[13px] leading-[1.6] text-ink-2">{body}</p>
                </li>
              );
            })}
          </ol>
        </div>
      </div>
      <p className={`${wrap} mt-8 flex items-center gap-2 text-[13px] text-ink-2`}>
        <span aria-hidden="true" className="size-2 shrink-0 rounded-full bg-blue" />
        OCR 엔진으로 그림을 보내는 건 6단계 답안 OCR과 7단계의 박스 다시 읽기뿐입니다. 나머지는 이 PC 안에서 끝납니다.
      </p>
    </section>
  );
}

/* ---- 사용법 영상: 누를 때만 유튜브(개인정보 보호 강화 모드)를 불러온다 ---- */

export function VideoSection() {
  const [playing, setPlaying] = useState(false);
  return (
    <section className="pb-20 lg:pb-24">
      <div className={wrap}>
        <div className="grid gap-10 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.9fr)] lg:items-center lg:gap-14">
          <div>
            <Heading id="video" lead="가상 학급으로 명단 가져오기부터 누적·출력까지 1~8단계를 처음부터 끝까지 따라 합니다.">
              영상으로 따라 하기
            </Heading>
            <a href={VIDEO_URL} {...ext} className={`mt-5 inline-block text-[15px] ${link}`}>
              유튜브에서 보기
            </a>
            <p className="mt-3 text-[13px] leading-[1.6] text-ink-2">재생을 누르면 그때 유튜브(개인정보 보호 강화 모드)에서 영상을 불러옵니다.</p>
          </div>
          <div className="overflow-hidden rounded-[14px] bg-desk shadow-[0_30px_60px_-30px_rgba(13,37,64,.6)] ring-1 ring-line">
            {playing ? (
              <iframe
                src={VIDEO_EMBED_URL}
                title="손글 사용법 영상"
                className="block aspect-video w-full"
                allow="autoplay; encrypted-media; picture-in-picture; fullscreen"
                allowFullScreen
                referrerPolicy="strict-origin-when-cross-origin"
              />
            ) : (
              <button type="button" onClick={() => setPlaying(true)} className="group relative block aspect-video w-full" aria-label="손글 사용법 영상 재생">
                <img src="./screens/review.png" alt="" className="absolute inset-0 h-full w-full object-cover object-top opacity-45 transition-opacity group-hover:opacity-55" />
                <span className="absolute inset-0 bg-[linear-gradient(180deg,rgba(13,37,64,.2),rgba(13,37,64,.75))]" />
                <span className="absolute inset-0 grid place-items-center">
                  <span className="grid size-[72px] place-items-center rounded-full bg-white text-navy shadow-[0_12px_30px_-8px_rgba(0,0,0,.6)] transition-transform group-hover:scale-105">
                    <Play className="ml-1 size-7 fill-current" />
                  </span>
                </span>
                <span className="absolute bottom-5 left-6 text-left text-white">
                  <span className="block text-[13px] text-white/70">손글 사용법</span>
                  <span className="block text-[20px] font-semibold">1~8단계 따라 하기</span>
                </span>
              </button>
            )}
          </div>
        </div>
      </div>
    </section>
  );
}

/* ---- 실제 화면: 저절로 넘어가는 캐러셀 ---- */

const screens = [
  { src: "./screens/regions.png", step: 4, title: "영역 그리기", body: "스캔 위에 학번·이름 칸과 문항 자리를 그립니다.", alt: "4단계 영역·문항 화면. 학습지 스캔 위에 학번·이름 식별 칸이 그려져 있다." },
  { src: "./screens/linking.png", step: 5, title: "학생 연결", body: "PC 안에서 읽은 학번·이름으로 제출 건을 학생과 잇습니다.", alt: "5단계 학생 연결 화면. 제출 건 네 개가 학생에게 자동 연결되었다." },
  { src: "./screens/redact.png", step: 6, title: "지운 그림 승인", body: "보낼 그림을 쪽마다 보고 승인합니다.", alt: "6단계 제거본 확인 화면. 이름·학번 칸을 지운 그림을 쪽마다 보고 승인한다." },
  { src: "./screens/review.png", step: 7, title: "원본과 대조", body: "원본 그림과 옮겨 적은 답을 나란히 보고 고칩니다.", alt: "7단계 검토 화면. 원본 그림과 OCR 결과를 나란히 보고 고친다." },
  { src: "./screens/accumulate.png", step: 8, title: "학생별 누적", body: "학생을 고르면 과제의 답이 날짜순으로 모입니다.", alt: "8단계 누적 화면. 학생을 고르면 답이 날짜순으로 보인다." },
];
const SLIDE_MS = 5000;

export function ScreensSection() {
  const [index, setIndex] = useState(0);
  const [paused, setPaused] = useState(false);
  const [reduce, setReduce] = useState(false);
  useEffect(() => {
    const m = window.matchMedia("(prefers-reduced-motion: reduce)");
    const on = () => setReduce(m.matches);
    on();
    m.addEventListener("change", on);
    return () => m.removeEventListener("change", on);
  }, []);
  const auto = !paused && !reduce;
  useEffect(() => {
    if (!auto) return;
    const t = window.setTimeout(() => setIndex((i) => (i + 1) % screens.length), SLIDE_MS);
    return () => clearTimeout(t);
  }, [index, auto]);
  const go = (i: number) => setIndex((i + screens.length) % screens.length);
  const s = screens[index];

  return (
    <section className="overflow-hidden bg-desk py-20 text-white lg:py-24">
      <div className={wrap}>
        <Heading id="screens" light lead="영상 매뉴얼용 가상 학급으로 연 실제 앱 화면입니다. 학생 이름과 답은 모두 가상입니다.">
          실제 화면
        </Heading>
        <div
          className="relative mt-12"
          aria-roledescription="carousel"
          aria-label="손글 실제 화면"
          onMouseEnter={() => setPaused(true)}
          onMouseLeave={() => setPaused(false)}
          onFocus={() => setPaused(true)}
          onBlur={() => setPaused(false)}
        >
          <div className="flex gap-8 transition-transform duration-700 ease-[cubic-bezier(.65,0,.25,1)]" style={{ transform: `translateX(calc(${-index} * (100% + 2rem)))` }}>
            {screens.map((sc, i) => {
              const on = i === index;
              return (
                <figure
                  key={sc.src}
                  role="group"
                  aria-roledescription="slide"
                  aria-label={`${i + 1} / ${screens.length}: ${sc.title}`}
                  aria-hidden={!on}
                  className={`m-0 w-full shrink-0 transition-[opacity,transform] duration-700 ${on ? "opacity-100" : "scale-[.94] opacity-30"}`}
                >
                  <button
                    type="button"
                    tabIndex={on ? -1 : 0}
                    onClick={() => go(i)}
                    disabled={on}
                    aria-label={on ? undefined : `${sc.title} 화면으로`}
                    className="block w-full cursor-default overflow-hidden rounded-[14px] bg-[#081a2e] p-1.5 shadow-[0_40px_90px_-30px_rgba(0,0,0,.75)] ring-1 ring-white/12 enabled:cursor-pointer"
                  >
                    <img src={sc.src} alt={sc.alt} width={1440} height={714} loading={i < 2 ? "eager" : "lazy"} className="block aspect-[1440/714] w-full rounded-[10px]" />
                  </button>
                </figure>
              );
            })}
          </div>

          <div className="mt-8 grid gap-6 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.1fr)] lg:items-center lg:gap-12">
            <div aria-live={auto ? "off" : "polite"}>
              <p className="text-[13px] font-semibold text-beam">{s.step}단계</p>
              <p className="mt-1 text-[20px] font-semibold">{s.title}</p>
              <p className="mt-1 text-[15px] text-white/65">{s.body}</p>
            </div>
            <div className="flex items-center gap-3">
              <button type="button" onClick={() => go(index - 1)} aria-label="이전 화면" className="grid size-10 shrink-0 place-items-center rounded-full ring-1 ring-white/25 hover:bg-white/10">
                <ChevronLeft className="size-5" />
              </button>
              <ol className="grid flex-1 grid-cols-5 gap-2" aria-label="화면 고르기">
                {screens.map((sc, i) => (
                  <li key={sc.src}>
                    <button type="button" onClick={() => go(i)} aria-current={i === index ? "true" : undefined} aria-label={`${sc.step}단계 ${sc.title}`} className="group block w-full py-2">
                      <span className="relative block h-[3px] overflow-hidden rounded-full bg-white/18 group-hover:bg-white/30">
                        {i < index && <span className="absolute inset-0 bg-white/60" />}
                        {i === index && (
                          <span key={`${index}-${auto}`} className={`absolute inset-0 bg-beam ${auto ? "slide-progress" : ""}`} style={{ ["--slide-ms" as string]: `${SLIDE_MS}ms` }} />
                        )}
                      </span>
                    </button>
                  </li>
                ))}
              </ol>
              <button type="button" onClick={() => go(index + 1)} aria-label="다음 화면" className="grid size-10 shrink-0 place-items-center rounded-full ring-1 ring-white/25 hover:bg-white/10">
                <ChevronRight className="size-5" />
              </button>
            </div>
          </div>
        </div>
      </div>
    </section>
  );
}

/* ---- 개인정보: PC 경계 ---- */

const stays: { icon: typeof Users; title: string; body: string }[] = [
  { icon: Users, title: "명렬표", body: "학번·이름·학급" },
  { icon: FileImage, title: "원본 스캔과 사본", body: "학생이 쓴 그대로의 학습지" },
  { icon: ScanSearch, title: "식별 칸 읽기", body: "앱에 든 글자 인식 모델로" },
  { icon: Link2, title: "학생 연결", body: "어느 학습지가 누구 것인지" },
  { icon: FileSpreadsheet, title: "OCR 결과와 고친 답", body: "출력 파일도 이 PC에" },
  { icon: KeyRound, title: "API 키", body: "이 Windows 사용자만 풀 수 있게 암호화" },
];
const leaves = ["선생님이 승인한 지운 그림", "문항 이름과 자리", "판독 규칙"];
const gates = ["쪽마다 선생님이 승인해야 보냅니다", "문항 이름에 명단의 이름·학번·PC 경로가 있으면 멈춥니다", "보내기 직전 그림이 바뀌지 않았는지 확인합니다"];

export function PrivacySection() {
  return (
    <section className="py-20 lg:py-24">
      <div className={wrap}>
        <Heading id="privacy" lead="제작자는 서버를 운영하지 않습니다. OCR을 실행할 때만 오른쪽 세 가지가 선생님이 고른 엔진 한 곳으로 갑니다.">
          학생 이름과 학번은 PC 밖으로 나가지 않습니다
        </Heading>

        <div className="mt-12 grid items-stretch gap-4 lg:grid-cols-[minmax(0,1.3fr)_5.5rem_minmax(0,1fr)] lg:gap-0">
          <div className="rounded-[14px] bg-white p-7 ring-1 ring-line sm:p-8">
            <p className="text-[20px] font-bold text-navy">이 PC에 남는 것</p>
            <ul className="mt-6 grid gap-x-8 gap-y-5 sm:grid-cols-2">
              {stays.map(({ icon: Icon, title, body }) => (
                <li key={title} className="flex gap-3">
                  <Icon className="mt-0.5 size-[18px] shrink-0 text-navy-2" strokeWidth={1.75} />
                  <div>
                    <p className="text-[15px] font-semibold text-ink">{title}</p>
                    <p className="mt-0.5 text-[13px] leading-snug text-ink-2">{body}</p>
                  </div>
                </li>
              ))}
            </ul>
          </div>

          {/* PC 경계 */}
          <div aria-hidden="true" className="relative flex items-center justify-center py-2 lg:py-0">
            <span className="absolute inset-x-0 top-1/2 border-t-2 border-dashed border-navy/25 lg:inset-x-auto lg:inset-y-3 lg:left-1/2 lg:border-t-0 lg:border-l-2" />
            <span className="relative rounded-[6px] bg-canvas px-2 py-1 text-[13px] font-semibold whitespace-nowrap text-navy-2">PC 경계</span>
          </div>

          <div className="rounded-[14px] bg-desk p-7 text-white sm:p-8">
            <p className="text-[20px] font-bold">OCR 엔진 한 곳으로 가는 것</p>
            <ul className="mt-6 space-y-2.5">
              {leaves.map((l) => (
                <li key={l} className="rounded-[10px] bg-white/[.07] px-4 py-3 text-[15px] ring-1 ring-white/10">
                  {l}
                </li>
              ))}
            </ul>
            <div className="mt-5 flex items-center gap-3 text-[13px] text-white/70">
              <span aria-hidden="true" className="redacted block h-7 w-14 shrink-0 rounded-[6px] ring-1 ring-white/20" />
              학번·이름 칸은 이렇게 지운 채로 나갑니다.
            </div>
          </div>
        </div>

        <ul className="mt-6 grid gap-3 sm:grid-cols-3">
          {gates.map((g) => (
            <li key={g} className="flex gap-2.5 rounded-[10px] bg-white/60 px-4 py-3.5 text-[15px] leading-snug text-ink ring-1 ring-line">
              <ShieldCheck className="mt-0.5 size-[18px] shrink-0 text-blue" strokeWidth={1.75} />
              {g}
            </li>
          ))}
        </ul>

        <p className="mt-6 max-w-3xl text-[13px] leading-[1.7] text-ink-2">
          학생이 답 칸에 직접 쓴 이름은 앱이 찾아 지우지 못하니 승인하기 전에 확인해 주세요. Claude Code와 Codex는 넘긴 내용에 계정·환경 정보를 덧붙여 보낼 수 있습니다. 자세한 내용은{" "}
          <a href={PRIVACY_URL} className={link}>개인정보 처리방침</a>에 있습니다.
        </p>
      </div>
    </section>
  );
}

/* ---- OCR 엔진: 표 ---- */

const engines: { name: string; need: ReactNode; note: string; setting: string }[] = [
  {
    name: "Claude 헤드리스",
    need: <>Claude 유료 구독(Pro·Max 등)과 <a href={CLAUDE_SETUP_URL} {...ext} className={link}>Claude Code</a></>,
    note: "데스크톱 앱만으로는 안 됩니다. 6단계 [설치]·[로그인] 버튼이 공식 명령을 실행합니다.",
    setting: "claude.ai → 설정 → 개인정보 → 모델 개선 끄기",
  },
  {
    name: "GPT 헤드리스",
    need: <>ChatGPT 유료 구독(Plus·Pro 등)과 Codex 앱 또는 <a href={CODEX_SETUP_URL} {...ext} className={link}>Codex CLI</a></>,
    note: "Codex 앱에 로그인해 두었다면 더 설치할 것이 없습니다.",
    setting: "chatgpt.com → 설정 → 데이터 제어 → 모델 개선 끄기",
  },
  {
    name: "Gemini API",
    need: <>결제 계정이 연결된 Google Cloud 프로젝트의 <a href={GEMINI_KEY_URL} {...ext} className={link}>API 키</a></>,
    note: "키는 앱에 넣으면 암호화해 저장합니다.",
    setting: "유료(결제) 프로젝트의 API 사용은 제품 개선에 쓰이지 않음",
  },
];

export function EngineSection() {
  return (
    <section className="pb-20 lg:pb-24">
      <div className={`${wrap}`}>
        <div className="border-t border-line pt-20 lg:pt-24">
          <Heading id="engines" lead="중간 서버 없이 선생님 계정으로 직접 보냅니다. 1~5단계는 엔진 없이도 씁니다.">
            OCR 엔진은 셋 가운데 하나
          </Heading>
        </div>
        <ul className="mt-10 divide-y divide-line border-y-2 border-navy md:hidden">
          {engines.map((e) => (
            <li key={e.name} className="py-6">
              <h3 className="text-[17px] font-bold text-navy">{e.name}</h3>
              <p className="mt-2 text-[15px] leading-[1.7] text-ink">{e.need}</p>
              <p className="mt-1 text-[13px] leading-[1.6] text-ink-2">{e.note}</p>
              <p className="mt-3 flex gap-2 text-[13px] leading-[1.6] text-ink-2">
                <ShieldCheck className="mt-0.5 size-4 shrink-0 text-blue" strokeWidth={1.75} />
                {e.setting}
              </p>
            </li>
          ))}
        </ul>
        <div className="mt-12 hidden overflow-hidden rounded-[14px] bg-white ring-1 ring-line md:block">
          <table className="w-full border-collapse text-left">
            <thead>
              <tr className="border-b border-line bg-[#f7f9fc] text-[13px] text-ink-2">
                <th scope="col" className="w-[18%] px-7 py-3.5 font-semibold">엔진</th>
                <th scope="col" className="w-[44%] py-3.5 pr-8 font-semibold">필요한 것</th>
                <th scope="col" className="py-3.5 pr-7 font-semibold">모델 학습 미사용 설정</th>
              </tr>
            </thead>
            <tbody>
              {engines.map((e) => (
                <tr key={e.name} className="border-b border-line align-top last:border-b-0">
                  <th scope="row" className="px-7 py-6 text-[17px] font-bold text-navy">{e.name}</th>
                  <td className="py-6 pr-8 text-[15px] leading-[1.7] text-ink">
                    {e.need}
                    <p className="mt-1.5 text-[13px] leading-[1.6] text-ink-2">{e.note}</p>
                  </td>
                  <td className="py-6 pr-7 text-[15px] leading-[1.7] text-ink-2">{e.setting}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <p className="mt-4 text-[13px] text-ink-2">처음 쓰는 계정은 이 설정을 확인했다는 표시를 해야 보낼 수 있습니다.</p>
      </div>
    </section>
  );
}

/* ---- 내려받기 ---- */

const install: [string, string][] = [
  ["내려받기", `${DOWNLOAD_FILE}을 받습니다.`],
  ["설치", "두 번 눌러 [다음] → [설치]. 관리자 권한도, .NET 설치도 필요 없습니다."],
  ["시작", "시작 메뉴의 “손글”을 열고 왼쪽 메뉴 1단계부터 따라갑니다."],
];

export function DownloadSection() {
  return (
    <section className="relative overflow-hidden bg-desk py-20 text-white lg:py-24">
      <div aria-hidden="true" className="pointer-events-none absolute inset-0 bg-[radial-gradient(45%_60%_at_12%_30%,rgba(59,125,216,.2),transparent_70%)]" />
      <div className={`${wrap} relative grid gap-12 lg:grid-cols-2 lg:items-center lg:gap-16`}>
        <div>
          <Heading id="download" light lead="Windows 10·11 64비트에서 씁니다. 앱을 지워도 학생 자료는 남으니, 필요 없으면 사용 안내의 ‘데이터 위치’를 보고 지워 주세요.">
            {APP_NAME} 내려받기
          </Heading>
          <div className="mt-8 flex flex-col gap-3 sm:flex-row sm:items-center">
            <a
              href={DOWNLOAD_URL || "#download"}
              download
              className="inline-flex h-12 items-center justify-center gap-2.5 rounded-[10px] bg-blue px-6 text-[15px] font-semibold text-white shadow-[0_10px_30px_-10px_rgba(59,125,216,.9)] hover:bg-[#4a8ae2]"
            >
              <Download className="size-[18px]" /> {DOWNLOAD_FILE}
            </a>
            <a href={GUIDE_URL} {...ext} className="inline-flex h-12 items-center justify-center gap-2 rounded-[10px] px-5 text-[15px] font-semibold text-white/90 ring-1 ring-white/25 hover:bg-white/8">
              <BookOpen className="size-4" /> 사용 안내
            </a>
            <a href={VIDEO_URL} {...ext} className="inline-flex h-12 items-center justify-center gap-2 rounded-[10px] px-5 text-[15px] font-semibold text-white/90 ring-1 ring-white/25 hover:bg-white/8">
              <Play className="size-4" /> 사용법 영상
            </a>
          </div>
          <p className="mt-5 text-[13px] leading-[1.7] text-white/55">
            바뀐 내용은 <a href={RELEASES_URL} {...ext} className="text-white/80 underline underline-offset-4">GitHub 릴리스</a>, 소스 코드는{" "}
            <a href={REPO_URL} {...ext} className="text-white/80 underline underline-offset-4">GitHub 저장소</a>에 있습니다(MIT License).
          </p>
        </div>
        <div>
          <ol className="overflow-hidden rounded-[14px] ring-1 ring-white/12">
            {install.map(([t, b], i) => (
              <li key={t} className="flex gap-4 border-b border-white/10 bg-white/[.04] px-6 py-5 last:border-b-0">
                <span aria-hidden="true" className="grid size-7 shrink-0 place-items-center rounded-full bg-white/10 text-[13px] font-semibold tabular-nums text-beam">
                  {i + 1}
                </span>
                <div>
                  <p className="text-[17px] font-semibold">{t}</p>
                  <p className="mt-1 text-[15px] leading-[1.6] text-white/70">{b}</p>
                </div>
              </li>
            ))}
          </ol>
          <p className="mt-5 text-[13px] leading-[1.7] text-white/60">
            보조 도구입니다. 학생 연결과 OCR 결과는 선생님이 확인하고, 출력 파일과 스캔은 학교 개인정보 지침에 따라 보관해 주세요.
          </p>
        </div>
      </div>
    </section>
  );
}

export function SiteFooter() {
  return (
    <footer className="border-t border-white/10 bg-desk text-white/55">
      <div className={`${wrap} flex flex-col gap-3 py-8 text-[13px] sm:flex-row sm:items-center`}>
        <span className="flex items-center gap-2.5">
          <img src="./logo.png" alt="" width={22} height={22} className="rounded-md bg-white" />
          <span className="font-bold text-white">{APP_NAME}</span>
          <span>{APP_TAGLINE}</span>
        </span>
        <span className="sm:ml-auto">버전 {APP_VERSION}</span>
        <span>만든 사람 두리쌤</span>
        <a href={REPO_URL} {...ext} className="text-white/80 underline-offset-4 hover:underline">GitHub</a>
        <a href={PRIVACY_URL} className="text-white/80 underline-offset-4 hover:underline">개인정보 처리방침</a>
      </div>
    </footer>
  );
}
