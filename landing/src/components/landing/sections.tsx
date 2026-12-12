import type { ReactNode } from "react";
import {
  BookOpen,
  CircleAlert,
  Download,
  Eraser,
  HardDrive,
  KeyRound,
  Monitor,
  ScanSearch,
  ShieldCheck,
  UserRoundX,
} from "lucide-react";
import { Button } from "@/components/ui/button";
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
} from "@/site";

const wrap = "mx-auto max-w-6xl px-4 sm:px-6";
/** 넓은 화면에서만 끊는 줄. 좁은 화면에서는 단어 단위로 자연스럽게 흐르게 둔다. */
const Br = () => <br className="hidden sm:inline" />;
const ext = { target: "_blank", rel: "noopener noreferrer" } as const;
const link = "text-accent-foreground underline underline-offset-4";

export function SiteHeader() {
  return (
    <header className="sticky top-0 z-30 border-b bg-white/90 backdrop-blur supports-[backdrop-filter]:bg-white/80">
      <div className={`${wrap} flex h-16 items-center gap-6`}>
        <a href="#top" className="flex items-center gap-2.5" aria-label={`${APP_NAME} 처음으로`}>
          <img src="./logo.png" alt="" width={34} height={34} className="rounded-[9px] border" />
          <span className="text-[17px] font-bold text-navy">{APP_NAME}</span>
          <span className="hidden text-xs font-medium text-muted-foreground sm:inline">{APP_NAME_EN}</span>
        </a>
        <nav aria-label="페이지 안내" className="ml-auto hidden items-center gap-1 md:flex">
          {[
            ["#flow", "아홉 단계"],
            ["#engines", "OCR 엔진"],
            ["#privacy", "개인정보 보호"],
          ].map(([href, label]) => (
            <a key={href} href={href} className="rounded-md px-3 py-2 text-sm font-medium text-ink-2 hover:bg-accent hover:text-accent-foreground">
              {label}
            </a>
          ))}
        </nav>
        <Button size="sm" className="ml-auto gap-2 rounded-[9px] font-semibold md:ml-2" asChild>
          <a href={DOWNLOAD_URL || "#download"}>
            <Download className="size-4" /> 내려받기
          </a>
        </Button>
      </div>
    </header>
  );
}

function SectionHead({ id, title, lead, dark }: { id: string; title: ReactNode; lead: ReactNode; dark?: boolean }) {
  return (
    <div className="max-w-2xl">
      <h2 id={id} className={`scroll-mt-24 font-serif text-[1.9rem] leading-[1.3] font-bold sm:text-[2.2rem] ${dark ? "" : "text-navy"}`}>
        {title}
      </h2>
      <p className={`mt-3 text-base leading-[1.75] sm:text-[17px] ${dark ? "text-white/75" : "text-ink-2"}`}>{lead}</p>
    </div>
  );
}

const groups: { name: string; steps: { title: string; body: ReactNode }[] }[] = [
  {
    name: "준비",
    steps: [
      { title: "학기 · 명단", body: <>학기를 고르고 학년·반·번호·이름이 든 명렬표 XLSX를 가져옵니다. 샘플 양식도 앱에서 받을 수 있습니다.</> },
      { title: "과제 만들기", body: <>과제 이름과 학생당 쪽수(1~10쪽), 대상 학급을 정합니다. 쓰던 과제의 설정을 복사해 새로 만들 수도 있습니다.</> },
    ],
  },
  {
    name: "과제 처리",
    steps: [
      { title: "스캔 가져오기", body: <>JPG 파일·폴더나 묶음 PDF를 가져옵니다. 원본은 그대로 두고 사본으로 작업하며, 쪽수에 맞춰 학생 한 명씩 묶습니다.</> },
      { title: "영역 · 문항", body: <>스캔 위에 학번·이름을 읽을 식별 칸과 외부로 보내기 전에 지울 개인정보 영역을 그립니다. 뽑을 문항 자리도 정합니다.</> },
      { title: "학생 연결", body: <>식별 칸을 이 PC 안에서 읽어 명단과 맞춥니다. 맞지 않는 건만 칸 그림을 보며 학번이나 이름으로 찾아 확정합니다.</> },
      { title: "답안 OCR", body: <>개인정보를 지운 제거본을 쪽마다 보고 승인한 뒤, 고른 엔진으로 답을 문항별로 옮겨 적습니다. 멈춰도 끝난 쪽은 다시 보내지 않습니다.</> },
      { title: "검토 · 정리", body: <>원본과 OCR 결과를 나란히 보며 답을 고칩니다. 놓친 부분은 박스로 지정해 다시 읽고, 파일은 학번_이름_과제명으로 정리합니다.</> },
    ],
  },
  {
    name: "결과 활용",
    steps: [
      { title: "누적 · 출력", body: <>학생별 답을 날짜순으로 모아 보고, 과제별·학기 누적 결과를 XLSX와 HWPX로 저장합니다.</> },
      { title: "학생 조회(선택)", body: <>학생이 QR 카드의 링크를 열고 학번을 넣어 자기 제출 여부와 답을 봅니다. 선생님 본인의 Google 계정에 만든 Apps Script로 운영합니다.</> },
    ],
  },
];

export function FlowSection() {
  let n = 0;
  return (
    <section className="border-y bg-white py-16 sm:py-24">
      <div className={wrap}>
        <SectionHead
          id="flow"
          title="스캔에서 답안표까지, 아홉 단계"
          lead={
            <>
              왼쪽 메뉴를 위에서 아래로 따라가면 됩니다.
              <Br /> 학생 연결과 OCR 결과는 앱이 제안하고, 확정은 선생님이 합니다.
            </>
          }
        />
        <div className="mt-12 grid gap-10 lg:grid-cols-[minmax(0,2fr)_minmax(0,5fr)_minmax(0,2fr)] lg:gap-8">
          {groups.map((g) => (
            <div key={g.name}>
              <p className="text-[13px] font-semibold tracking-wide text-muted-foreground">{g.name}</p>
              <ol className="mt-4 flex flex-col gap-6">
                {g.steps.map((s) => {
                  n += 1;
                  return (
                    <li key={s.title} className="flex gap-4">
                      <span className="grid size-9 shrink-0 place-items-center rounded-full border-2 border-primary bg-white font-serif text-base font-bold text-primary">
                        {n}
                      </span>
                      <div>
                        <h3 className="text-[16.5px] font-semibold text-ink">{s.title}</h3>
                        <p className="mt-1.5 text-[14.5px] leading-[1.7] text-ink-2">{s.body}</p>
                      </div>
                    </li>
                  );
                })}
              </ol>
            </div>
          ))}
        </div>
      </div>
    </section>
  );
}

const engines = [
  {
    name: "Claude 헤드리스",
    need: <>Claude 유료 구독(Pro·Max 등)과 <a href={CLAUDE_SETUP_URL} {...ext} className={link}>Claude Code</a></>,
    note: "Claude 데스크톱 앱만으로는 쓸 수 없습니다. 앱의 [설치]·[로그인] 버튼으로 공식 설치와 로그인을 시작합니다.",
    setting: "claude.ai → 설정 → 개인정보에서 모델 개선을 끕니다.",
  },
  {
    name: "GPT 헤드리스",
    need: <>ChatGPT 유료 구독(Plus·Pro 등)과 Codex 앱 또는 <a href={CODEX_SETUP_URL} {...ext} className={link}>Codex CLI</a></>,
    note: "Codex 앱에 로그인해 두었다면 따로 설치할 것이 없습니다. 앱이 없으면 [설치]·[로그인] 버튼을 씁니다.",
    setting: "chatgpt.com → 설정 → 데이터 제어에서 모델 개선을 끕니다.",
  },
  {
    name: "Gemini API",
    need: <>결제 계정이 연결된 Google Cloud 프로젝트의 <a href={GEMINI_KEY_URL} {...ext} className={link}>API 키</a></>,
    note: "API 키는 이 PC의 현재 Windows 사용자만 풀 수 있게 암호화해 저장합니다.",
    setting: "유료(결제) 프로젝트의 API 사용은 제품 개선에 쓰이지 않습니다.",
  },
];

export function EngineSection() {
  return (
    <section className="py-16 sm:py-24">
      <div className={wrap}>
        <SectionHead
          id="engines"
          title={
            <>
              선생님 계정으로,
              <br />
              세 엔진 가운데 하나
            </>
          }
          lead={
            <>
              손글은 중간 서버를 거치지 않고 선생님이 고른 엔진 한 곳에 직접 보냅니다.
              <Br /> 로그인 정보는 각 회사 프로그램이 보관하고, 앱은 읽거나 보관하지 않습니다.
            </>
          }
        />
        <ul className="mt-10 grid gap-5 md:grid-cols-3">
          {engines.map((e) => (
            <li key={e.name} className="flex flex-col rounded-xl border bg-white p-6">
              <h3 className="font-serif text-[18px] font-bold text-navy">{e.name}</h3>
              <p className="mt-3 text-[14.5px] leading-[1.7] text-ink">{e.need}</p>
              <p className="mt-2 text-[14px] leading-[1.7] text-ink-2">{e.note}</p>
              <p className="mt-auto flex gap-2 border-t pt-4 text-[13.5px] leading-[1.65] text-ink-2">
                <ShieldCheck className="mt-0.5 size-4 shrink-0 text-primary" />
                <span>{e.setting}</span>
              </p>
            </li>
          ))}
        </ul>
        <p className="mt-5 text-[13.5px] leading-[1.7] text-ink-2">
          처음 쓰는 계정이면 모델 학습·제품 개선 미사용 설정을 확인했다는 표시를 해야 보낼 수 있습니다.
        </p>
      </div>
    </section>
  );
}

const guards = [
  { icon: HardDrive, title: "자료는 이 PC에만", body: "명렬표, 스캔 사본, 학생 연결, OCR 결과는 선생님 PC에 저장합니다. 제작자는 서버를 운영하지 않고 사용 통계도 모으지 않습니다." },
  { icon: ScanSearch, title: "이름·학번은 PC 안에서 읽기", body: "학생 연결에 쓰는 식별 칸은 앱에 들어 있는 글자 인식 모델로 이 PC 안에서만 읽습니다." },
  { icon: Eraser, title: "승인한 제거본만 전송", body: "개인정보 영역을 지운 그림을 선생님이 쪽마다 보고 승인해야 보냅니다. 영역을 바꾸면 다시 승인해야 하고, 보내기 직전에 그림이 바뀌지 않았는지 확인합니다." },
  { icon: UserRoundX, title: "이름이 섞이면 전송 중단", body: "문항 이름과 판독 규칙에 명단의 이름, 학번, PC 경로가 들어 있으면 보내지 않습니다." },
];

export function PrivacySection() {
  return (
    <section className="bg-navy py-16 text-white sm:py-24">
      <div className={wrap}>
        <div className="grid gap-12 lg:grid-cols-2 lg:gap-16">
          <div>
            <h2 id="privacy" className="scroll-mt-24 font-serif text-[1.9rem] leading-[1.3] font-bold sm:text-[2.2rem]">
              학생 이름과 학번은
              <br />
              OCR로 보내지 않습니다
            </h2>
            <p className="mt-3 max-w-xl text-base leading-[1.75] text-white/75 sm:text-[17px]">
              OCR을 실행할 때만, 개인정보 영역을 지운 그림을
              <Br /> 선생님이 고른 엔진 한 곳에 보냅니다.
            </p>
            <figure className="mt-8 rounded-xl border border-white/12 bg-white/[.06] p-5">
              <figcaption className="text-[13px] font-semibold text-white/60">OCR로 나가는 그림(제거본)</figcaption>
              <div className="mt-4 rounded-lg bg-white p-4 text-[14px] text-ink">
                <div className="flex items-start justify-between gap-4">
                  <span className="font-semibold">식물 관찰 학습지 (1/3)</span>
                  <span className="flex flex-col gap-1 text-[12.5px]">
                    <span className="rounded-sm bg-[#e3e8ef] px-2 py-0.5 text-transparent select-none" aria-hidden="true">학번 2101</span>
                    <span className="rounded-sm bg-[#e3e8ef] px-2 py-0.5 text-transparent select-none" aria-hidden="true">이름 김가상</span>
                    <span className="sr-only">학번과 이름 칸은 지워져 있습니다.</span>
                  </span>
                </div>
                <p className="mt-3 text-[13px] text-ink-2">1. 관찰한 식물의 잎 모양을 쓰시오.</p>
                <p className="mt-1.5 rounded border border-ink/40 px-2 py-1 font-serif">둥글고 가장자리가 톱니 모양이다</p>
              </div>
            </figure>
            <p className="mt-4 max-w-xl text-[13.5px] leading-[1.7] text-white/60">
              학생이 답 칸에 직접 쓴 이름은 앱이 찾아 지우지 못합니다. 승인하기 전에 꼭 확인해 주세요. Claude Code와 Codex는 앱이 넘긴 내용에 계정·환경 정보를 덧붙여 보낼 수 있으니{" "}
              <a href={PRIVACY_URL} className="text-white/85 underline underline-offset-4">개인정보 처리방침</a>을 함께 확인해 주세요.
            </p>
          </div>
          <ul className="grid content-start gap-x-8 gap-y-8 sm:grid-cols-2">
            {guards.map(({ icon: Icon, title, body }) => (
              <li key={title}>
                <span className="grid size-10 place-items-center rounded-[11px] bg-white/10">
                  <Icon className="size-5 text-[#8fb8ee]" />
                </span>
                <h3 className="mt-4 text-[17px] font-semibold">{title}</h3>
                <p className="mt-2 text-[14.5px] leading-[1.7] text-white/72">{body}</p>
              </li>
            ))}
          </ul>
        </div>
      </div>
    </section>
  );
}

export function DownloadSection() {
  return (
    <section className="py-16 sm:py-24">
      <div className={`${wrap} grid gap-12 lg:grid-cols-[minmax(0,7fr)_minmax(0,5fr)] lg:items-start lg:gap-16`}>
        <div>
          <h2 id="download" className="scroll-mt-24 font-serif text-[1.9rem] leading-[1.3] font-bold text-navy sm:text-[2.2rem]">
            {APP_NAME} 내려받기
          </h2>
          <p className="mt-3 max-w-xl text-base leading-[1.75] text-ink-2 sm:text-[17px]">
            설치 파일을 내려받아 두 번 누르고 [다음] → [설치]를 누릅니다.
            <Br /> 시작 메뉴의 "손글"로 실행하고, 왼쪽 메뉴의 1단계부터 따라가면 됩니다.
          </p>
          <div className="mt-8 flex flex-col gap-3 sm:flex-row sm:items-center">
            {DOWNLOAD_URL ? (
              <Button size="lg" className="h-12 gap-3 rounded-[10px] px-6 text-[15px] font-semibold" asChild>
                <a href={DOWNLOAD_URL} download>
                  <Download className="size-4" /> {DOWNLOAD_FILE} 내려받기
                </a>
              </Button>
            ) : (
              <p className="rounded-[10px] border border-dashed border-input bg-white px-4 py-3 text-[14.5px] text-ink-2">
                내려받기 주소를 준비하고 있습니다. 공개되면 이 자리에 {DOWNLOAD_FILE} 파일이 올라옵니다.
              </p>
            )}
            <a href={GUIDE_URL} {...ext} className="flex items-center gap-1.5 text-[14.5px] font-medium whitespace-nowrap text-accent-foreground underline-offset-4 hover:underline">
              <BookOpen className="size-4" /> 사용 안내 읽기
            </a>
          </div>
          <p className="mt-4 text-[13.5px] leading-[1.7] text-ink-2">
            바뀐 내용은 <a href={RELEASES_URL} {...ext} className={`font-medium ${link}`}>GitHub 릴리스</a>에서, 소스 코드는{" "}
            <a href={REPO_URL} {...ext} className={`font-medium ${link}`}>GitHub 저장소</a>에서 볼 수 있습니다(MIT License). 같은 사용 안내가 앱 왼쪽 아래 [사용 설명서]에도 들어 있습니다.
          </p>
        </div>
        <dl className="grid gap-5 rounded-xl border bg-white p-6 text-[14.5px]">
          <div className="flex gap-3">
            <Monitor className="mt-0.5 size-4 shrink-0 text-primary" />
            <div>
              <dt className="font-semibold text-ink">실행 환경</dt>
              <dd className="mt-1 leading-[1.65] text-ink-2">
                Windows 10·11 64비트. 관리자 권한도, .NET 설치도 필요 없습니다. 지워도 학생 자료는 남으므로 필요 없으면 직접 지워 주세요.
              </dd>
            </div>
          </div>
          <div className="flex gap-3">
            <KeyRound className="mt-0.5 size-4 shrink-0 text-primary" />
            <div>
              <dt className="font-semibold text-ink">OCR 엔진</dt>
              <dd className="mt-1 leading-[1.65] text-ink-2">
                Claude 구독(Claude Code), ChatGPT 구독(Codex 앱·CLI), Gemini API 키 가운데 하나가 필요합니다. 학생 연결까지는 엔진 없이도 씁니다.
              </dd>
            </div>
          </div>
          <div className="flex gap-3">
            <CircleAlert className="mt-0.5 size-4 shrink-0 text-primary" />
            <div>
              <dt className="font-semibold text-ink">알아 두세요</dt>
              <dd className="mt-1 leading-[1.65] text-ink-2">
                보조 도구입니다. 학생 연결과 OCR 결과는 선생님이 확인해 주세요.
                <br />
                출력 파일과 스캔은 학교의 개인정보 지침에 따라 보관해 주세요.
                <br />
                OCR 엔진은 선생님 본인 PC에서 본인 계정으로 쓰세요.
              </dd>
            </div>
          </div>
        </dl>
      </div>
    </section>
  );
}

export function SiteFooter() {
  return (
    <footer className="bg-navy text-white/60">
      <div className={`${wrap} flex flex-col gap-3 py-8 text-[13px] sm:flex-row sm:items-center`}>
        <span className="flex items-center gap-2.5">
          <img src="./logo.png" alt="" width={24} height={24} className="rounded-md" />
          <span className="font-semibold text-white">{APP_NAME}</span>
          <span>{APP_TAGLINE}</span>
        </span>
        <span className="sm:ml-auto">버전 {APP_VERSION}</span>
        <a href={REPO_URL} {...ext} className="text-white/80 underline-offset-4 hover:underline">
          GitHub
        </a>
        <a href={PRIVACY_URL} className="text-white/80 underline-offset-4 hover:underline">
          개인정보 처리방침
        </a>
      </div>
    </footer>
  );
}
