import { useEffect, useState, type CSSProperties } from "react";
import { Download } from "lucide-react";
import { APP_VERSION, DOWNLOAD_URL } from "@/site";

/*
 * 첫 화면 장면: 한 반의 학습지가 한 장씩 스캐너를 지나 답안표의 한 줄이 된다.
 *   ① 묶음에서 한 장이 스캐너로 들어오고 스캔 빛이 지나간다
 *   ② 학번·이름 칸을 PC 안에서 읽어 표의 첫 칸으로 보내고, 그 칸을 빗금으로 지운다. 문항 자리를 표시한다
 *   ③ 지운 그림만 OCR로 간다. 옮겨 적은 답이 OCR을 지나 표의 칸으로 들어간다
 *   ④ 학습지는 접혀 그 줄로 들어가고 다음 학생이 들어온다
 * 네 명을 마치면 잠시 멈췄다가 처음부터 다시 돈다. 움직임 줄이기를 켜면 마지막 장면만 보인다.
 */

type Student = { id: string; name: string; leaf: string; weather: string };
const students: Student[] = [
  { id: "2101", name: "김가상", leaf: "둥글고 톱니 모양", weather: "흐리고 습했다" },
  { id: "2102", name: "이가상", leaf: "길쭉하고 뾰족하다", weather: "맑고 바람이 불었다" },
  { id: "2103", name: "박가상", leaf: "다섯 갈래로 갈라짐", weather: "구름이 많았다" },
  { id: "2104", name: "최가상", leaf: "하트 모양이다", weather: "비 온 뒤 축축했다" },
];

// 한 장 안의 단계와 시작 시각(ms)
const ENTER = 1, READ = 2, IDFLY = 3, AREAS = 4, OCR = 5, FLY = 6, FILL = 7, EXIT = 8;
const AT = [0, 60, 1100, 1180, 1750, 2250, 2450, 3050, 3400];
const NEXT = 3750;
const HOLD = 2800;

const captions = ["묶음에서 한 장씩", "PC 안에서 읽고 지움", "지운 그림만 OCR", "문항별 답안표"];

function useMedia(query: string) {
  const [on, setOn] = useState(() => typeof window !== "undefined" && window.matchMedia(query).matches);
  useEffect(() => {
    const m = window.matchMedia(query);
    const f = () => setOn(m.matches);
    f();
    m.addEventListener("change", f);
    return () => m.removeEventListener("change", f);
  }, [query]);
  return on;
}

/** cur: 지금 스캐너에 있는 학생(4면 모두 끝남), phase: 그 학생의 단계, run: 되풀이 회차 */
function usePipeline(reduce: boolean) {
  const [state, setState] = useState({ cur: reduce ? students.length : 0, phase: reduce ? EXIT : 0, run: 0, resetting: false });
  const { cur, run } = state;
  useEffect(() => {
    if (reduce) {
      setState({ cur: students.length, phase: EXIT, run: 0, resetting: false });
      return;
    }
    const timers: number[] = [];
    const later = (ms: number, f: () => void) => timers.push(window.setTimeout(f, ms));
    if (cur >= students.length) {
      later(HOLD, () => setState((s) => ({ cur: 0, phase: 0, run: s.run + 1, resetting: true })));
    } else {
      later(40, () => setState((s) => ({ ...s, resetting: false })));
      for (let p = ENTER; p <= EXIT; p++) later(AT[p], () => setState((s) => ({ ...s, phase: p })));
      later(NEXT, () => setState((s) => ({ ...s, cur: s.cur + 1, phase: 0 })));
    }
    return () => timers.forEach(clearTimeout);
  }, [cur, run, reduce]);
  return state;
}

type Pt = { x: number; y: number };
type Box = Pt & { r?: number; s?: number; o?: number };

/*
 * 장면 배치. 단위는 장면 폭의 %(세로도 폭 기준). h는 장면 높이.
 * 넓은 화면: 묶음 | 스캐너 | OCR | 답안표가 한 줄. 좁은 화면: 스캐너 위, 답안표 아래.
 * 답안표 높이는 제목 11 + 머리줄 6 + 줄 9×4 = 53(표 폭의 %)으로 고정해 칩이 날아갈 자리를 계산한다.
 */
function layout(compact: boolean) {
  return compact
    ? {
        h: 146,
        sheet: { x: 23, y: 3, w: 54 },
        stack: (k: number): Box => ({ x: 4 + k * 1.6, y: 8 + k * 1.2, r: -6 + k * 2.5, s: 0.78 }),
        table: { x: 0, y: 90, w: 100 },
        rowY: (i: number) => 90 + 17 + i * 9,
        cols: [4.5, 28.2, 64.6],
        idAt: { x: 54.6, y: 7.4 },
        ansAt: [{ x: 26.8, y: 26.5 }, { x: 26.8, y: 39.7 }],
        node: { x: 50, y: 83 },
        fs: 1.3,
      }
    : {
        h: 40,
        sheet: { x: 30, y: 3, w: 22 },
        stack: (k: number): Box => ({ x: 1.5 + k * 1.2, y: 6.5 - k * 0.5, r: -6 + k * 2.5, s: 0.86 }),
        table: { x: 62, y: 7.9, w: 38 },
        rowY: (i: number) => 7.9 + 17 * 0.38 + i * 9 * 0.38,
        cols: [63.7, 72.7, 86.5],
        idAt: { x: 42.9, y: 5 },
        ansAt: [{ x: 31.5, y: 12.3 }, { x: 31.5, y: 17.6 }],
        node: { x: 57, y: 17.9 },
        fs: 1,
      };
}

function Sheet({ st, phase, active }: { st: Student; phase: number; active: boolean }) {
  const redacted = phase >= IDFLY;
  return (
    <div className="@container paper-grid relative aspect-[1/1.36] w-full overflow-hidden rounded-[0.8cqw] shadow-[0_24px_48px_-16px_rgba(0,0,0,.55)]">
      <div className="h-full bg-paper/75 px-[7cqw] pt-[7cqw]">
        <div className="flex items-start justify-between gap-[3cqw]">
          <p className="pt-[1cqw] text-[5cqw] leading-tight font-bold text-ink">식물 관찰 학습지</p>
          <div className="relative w-[40%] shrink-0 text-[3.4cqw] text-ink-2">
            <p className="flex items-baseline gap-[1.6cqw] border border-b-0 border-ink/45 px-[1.8cqw] py-[0.8cqw]">
              학번 <span className="font-hand text-[6cqw] leading-none text-graphite">{st.id}</span>
            </p>
            <p className="flex items-baseline gap-[1.6cqw] border border-ink/45 px-[1.8cqw] py-[0.8cqw]">
              이름 <span className="font-hand text-[6cqw] leading-none text-graphite">{st.name}</span>
            </p>
            <span
              aria-hidden="true"
              className={`redacted absolute -inset-[1.2cqw] rounded-[0.8cqw] transition-[clip-path] delay-200 duration-300 ease-out ${redacted ? "[clip-path:inset(0_0_0_0)]" : "[clip-path:inset(0_100%_0_0)]"}`}
            />
          </div>
        </div>
        {[
          ["1. 관찰한 식물의 잎 모양을 쓰시오.", st.leaf],
          ["2. 관찰한 날의 날씨를 쓰시오.", st.weather],
        ].map(([q, a], i) => (
          <div key={q} className="relative mt-[8cqw]">
            <p className="text-[3.9cqw] text-ink-2">{q}</p>
            <p className="mt-[2.2cqw] border-b border-graphite/30 pb-[1cqw] font-hand text-[7.6cqw] leading-none text-graphite">{a}</p>
            <span
              aria-hidden="true"
              className={`absolute -inset-x-[2.6cqw] -inset-y-[2.2cqw] rounded-[1.4cqw] border-[0.55cqw] border-dashed border-blue bg-blue/[.07] transition-opacity duration-300 ${phase >= AREAS ? "opacity-100" : "opacity-0"}`}
              style={{ transitionDelay: `${i * 160}ms` }}
            />
          </div>
        ))}
      </div>
      {active && phase >= ENTER && phase < FLY && <span key={st.id} aria-hidden="true" className="sheet-beam" />}
    </div>
  );
}

function Pipeline() {
  const reduce = useMedia("(prefers-reduced-motion: reduce)");
  const compact = useMedia("(max-width: 767px)");
  const { cur, phase, resetting } = usePipeline(reduce);
  const L = layout(compact);
  const done = cur >= students.length;
  const st = students[Math.min(cur, students.length - 1)];
  const top = (y: number) => `${(y / L.h) * 100}%`;
  const at = (p: Pt): CSSProperties => ({ left: `${p.x}%`, top: top(p.y) });

  const boxFor = (i: number): Box => {
    if (i > cur || (i === cur && phase < ENTER)) {
      const k = students.length - 1 - (i - Math.min(cur, students.length - 1)); // 다음에 들어갈 장이 맨 위
      return { ...L.stack(k), o: k >= students.length - 3 ? 1 : 0 };
    }
    if (i === cur && phase < EXIT) return { x: L.sheet.x, y: L.sheet.y, r: 0, s: 1, o: 1 };
    return { x: L.table.x + 3, y: L.rowY(i), r: 0, s: 0.08, o: 0 }; // 표의 그 줄로 접혀 들어간다
  };
  const filled = (i: number, what: "id" | "answers") => {
    if (done || i < cur) return true;
    if (i > cur) return false;
    return what === "id" ? phase >= AREAS : phase >= FILL;
  };
  const stage = done ? 3 : phase >= FILL ? 3 : phase >= OCR ? 2 : phase >= READ ? 1 : 0;
  const ocrLive = !done && phase >= OCR && phase < FILL;
  const chip =
    "pointer-events-none absolute z-20 rounded-[6px] px-2 py-1 text-[13px] font-semibold whitespace-nowrap shadow-[0_8px_20px_-6px_rgba(0,0,0,.6)] transition-[left,top] duration-[600ms] ease-[cubic-bezier(.6,0,.3,1)]";
  const sheetH = L.sheet.w * 1.36;
  const rowChipY = (i: number) => L.rowY(i) + (compact ? 1.6 : 0.7);

  return (
    <div>
      <div className="@container relative w-full" style={{ aspectRatio: `100 / ${L.h}`, ["--fs" as string]: L.fs }}>
        {/* 스캐너 틀 */}
        <div
          aria-hidden="true"
          className="scanner-frame absolute"
          style={{ left: `${L.sheet.x - 1}%`, top: top(L.sheet.y - 1), width: `${L.sheet.w + 2}%`, height: `${((sheetH + 2) / L.h) * 100}%` }}
        />

        {/* 스캐너 → OCR → 답안표 길 */}
        <svg aria-hidden="true" className="pointer-events-none absolute inset-0 h-full w-full" viewBox={`0 0 100 ${L.h}`} preserveAspectRatio="none">
          {(compact
            ? [
                [L.node.x, L.sheet.y + sheetH + 1, L.node.x, L.node.y - 2.6],
                [L.node.x, L.node.y + 2.6, L.node.x, L.table.y],
              ]
            : [
                [L.sheet.x + L.sheet.w + 1, L.node.y, L.node.x - 3.4, L.node.y],
                [L.node.x + 3.4, L.node.y, L.table.x, L.node.y],
              ]
          ).map(([x1, y1, x2, y2], k) => (
            <line
              key={k}
              x1={x1}
              y1={y1}
              x2={x2}
              y2={y2}
              className={ocrLive ? "flow-dash" : ""}
              stroke={ocrLive ? "rgba(127,178,242,.95)" : "rgba(127,178,242,.35)"}
              strokeWidth={2}
              strokeDasharray="5 5"
              vectorEffect="non-scaling-stroke"
            />
          ))}
        </svg>
        <div className="absolute z-10 -translate-x-1/2 -translate-y-1/2" style={at(L.node)}>
          <span
            className={`block rounded-[8px] px-3 py-1.5 text-[13px] font-semibold whitespace-nowrap transition-colors duration-300 ${
              ocrLive ? "ocr-live bg-blue text-white" : "bg-[#173a60] text-white/70 ring-1 ring-white/15"
            }`}
          >
            OCR 엔진
          </span>
        </div>

        {/* 학습지들 */}
        {students.map((s, i) => {
          const b = boxFor(i);
          return (
            <div
              key={s.id}
              className={`absolute origin-top-left ${resetting ? "" : "transition-[left,top,transform,opacity] duration-[900ms] ease-[cubic-bezier(.65,0,.25,1)]"}`}
              style={{
                width: `${L.sheet.w}%`,
                left: `${b.x}%`,
                top: top(b.y),
                transform: `rotate(${b.r ?? 0}deg) scale(${b.s ?? 1})`,
                opacity: b.o ?? 1,
                zIndex: i === cur ? 5 : 4 - Math.abs(i - cur),
              }}
            >
              <Sheet st={s} phase={i < cur || done ? EXIT : i === cur ? phase : 0} active={i === cur && !done} />
            </div>
          );
        })}

        {/* PC 안에서 읽은 학번·이름이 표의 첫 칸으로 */}
        {!done && phase >= READ && phase < AREAS && (
          <span key={`id-${st.id}`} className={`${chip} bg-white text-navy ring-2 ring-beam`} style={phase === READ ? at(L.idAt) : at({ x: L.cols[0], y: rowChipY(cur) })}>
            {st.id} {st.name}
          </span>
        )}
        {/* OCR이 옮겨 적은 답이 표의 칸으로 */}
        {!done &&
          phase >= OCR &&
          phase < FILL &&
          [st.leaf, st.weather].map((t, k) => (
            <span
              key={`a-${st.id}-${k}`}
              className={`${chip} bg-blue text-white`}
              style={{ ...(phase === OCR ? at(L.ansAt[k]) : at({ x: L.cols[k + 1], y: rowChipY(cur) })), transitionDelay: `${k * 90}ms` }}
            >
              {t}
            </span>
          ))}

        {/* 답안표 */}
        <div
          className="@container absolute overflow-hidden rounded-[14px] bg-white text-ink shadow-[0_30px_60px_-24px_rgba(0,0,0,.6)]"
          style={{ left: `${L.table.x}%`, top: top(L.table.y), width: `${L.table.w}%` }}
        >
          <div className="flex h-[11cqw] items-center justify-between px-[4.5cqw]">
            <p className="text-[calc(4.2cqw*var(--fs))] font-bold text-navy">답안표</p>
            <p className="text-[calc(2.9cqw*var(--fs))] text-ink-3">식물 관찰 학습지</p>
          </div>
          <div className="grid h-[6cqw] grid-cols-[26%_40%_34%] items-center border-y border-line bg-canvas px-[4.5cqw] text-[calc(2.8cqw*var(--fs))] font-semibold text-ink-3">
            <span>학생</span>
            <span>잎 모양</span>
            <span>관찰 날씨</span>
          </div>
          {students.map((s, i) => {
            const idOn = filled(i, "id");
            const ansOn = filled(i, "answers");
            return (
              <div
                key={`${s.id}-${idOn}-${ansOn}`}
                className={`grid h-[9cqw] grid-cols-[26%_40%_34%] items-center border-b border-line px-[4.5cqw] text-[calc(3.1cqw*var(--fs))] whitespace-nowrap last:border-b-0 ${i === cur && !done ? "bg-blue/[.06]" : ""}`}
              >
                <span className={idOn ? "cell-in font-semibold text-navy" : "invisible"}>
                  {s.id} {s.name}
                </span>
                <span className={ansOn ? "cell-in" : "invisible"}>{s.leaf}</span>
                <span className={ansOn ? "cell-in" : "invisible"} style={{ animationDelay: "120ms" }}>
                  {s.weather}
                </span>
              </div>
            );
          })}
        </div>

        {/* 단계 이름: 각 장면 아래(넓은 화면) */}
        {!compact &&
          [11, L.sheet.x + L.sheet.w / 2, L.node.x, L.table.x + L.table.w / 2].map((x, i) => (
            <p
              key={captions[i]}
              aria-hidden="true"
              className={`absolute -translate-x-1/2 text-center text-[13px] whitespace-nowrap transition-colors duration-300 ${stage === i ? "text-white" : "text-white/45"}`}
              style={{ left: `${x}%`, top: top(35) }}
            >
              <span className={`mr-1.5 inline-block size-[18px] rounded-full text-center text-[11px] leading-[18px] font-semibold ${stage === i ? "bg-beam text-desk" : "bg-white/12 text-white/70"}`}>{i + 1}</span>
              {captions[i]}
            </p>
          ))}
      </div>

      {/* 단계 이름: 좁은 화면 */}
      {compact && (
        <ol aria-hidden="true" className="mt-5 grid grid-cols-2 gap-x-4 gap-y-2.5 text-[13px]">
          {captions.map((c, i) => (
            <li key={c} className={`flex items-center gap-2 ${stage === i ? "text-white" : "text-white/50"}`}>
              <span className={`inline-block size-[18px] shrink-0 rounded-full text-center text-[11px] leading-[18px] font-semibold ${stage === i ? "bg-beam text-desk" : "bg-white/12 text-white/70"}`}>{i + 1}</span>
              {c}
            </li>
          ))}
        </ol>
      )}
      <p className="sr-only">
        스캔한 학습지가 한 장씩 스캐너를 지나며 학번·이름 칸은 PC 안에서 읽힌 뒤 지워지고, 지운 그림만 OCR 엔진으로 보내져 답이 답안표의 문항별 칸에 옮겨 적힙니다.
      </p>
    </div>
  );
}

export function Hero() {
  return (
    <section className="relative overflow-hidden bg-desk text-white">
      <div aria-hidden="true" className="pointer-events-none absolute inset-0 bg-[radial-gradient(50%_45%_at_50%_72%,rgba(59,125,216,.22),transparent_70%)]" />
      <div className="relative mx-auto max-w-6xl px-5 pt-12 pb-14 sm:px-8 lg:pt-14 lg:pb-16">
        <h1 className="text-[40px] leading-[1.18] font-bold tracking-[-0.035em] sm:text-[48px] lg:text-[56px]">
          손글씨는 그대로,
          <br className="lg:hidden" /> 이름은 지우고,
          <br className="lg:hidden" /> 답은 표로.
        </h1>
        <div className="mt-6 flex flex-col gap-7 lg:flex-row lg:items-end lg:justify-between lg:gap-12">
          <p className="max-w-[38rem] text-[17px] leading-[1.75] text-white/75">
            한 학급이 낸 같은 학습지를 스캔하면 학생별로 묶고, 이름·학번을 지운 그림만 OCR에 보내 답을 문항별로 옮겨 적습니다. 확정은 선생님이 원본과 대조해서 합니다.
          </p>
          <div className="shrink-0">
            <div className="flex flex-col gap-3 sm:flex-row">
              <a
                href={DOWNLOAD_URL || "#download"}
                className="inline-flex h-12 items-center justify-center gap-2.5 rounded-[10px] bg-blue px-6 text-[15px] font-semibold text-white shadow-[0_10px_30px_-10px_rgba(59,125,216,.9)] transition-colors hover:bg-[#4a8ae2]"
              >
                <Download className="size-[18px]" /> Windows용 내려받기
              </a>
              <a href="#flow" className="inline-flex h-12 items-center justify-center rounded-[10px] px-5 text-[15px] font-semibold text-white/90 ring-1 ring-white/25 hover:bg-white/8">
                사용 순서 보기
              </a>
            </div>
            <p className="mt-3 text-[13px] text-white/50 sm:text-right">Windows 10·11 64비트, 버전 {APP_VERSION}, 관리자 권한 없이 설치</p>
          </div>
        </div>
        <div className="mt-12">
          <Pipeline />
        </div>
      </div>
    </section>
  );
}
