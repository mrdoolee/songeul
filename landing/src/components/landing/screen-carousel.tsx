import { useCallback, useEffect, useRef, useState } from "react";
import { ChevronLeft, ChevronRight } from "lucide-react";

/*
 * 히어로 아래 캐러셀. 영상 매뉴얼용 가상 자료(학생 이름은 모두 가상)로 연 실제 앱 화면이다.
 * 창 제목줄과 맨 아래 꼬리말을 걷어 낸 1440×714 캡처.
 * 가로 스크롤 스냅이라 손가락으로 밀어도 넘어가고, 화살표·단계 버튼·키보드 좌우 키로도 넘긴다. 자동으로 넘어가지 않는다.
 */
const slides = [
  { src: "./screens/regions.png", tab: "영역 그리기", alt: "4단계 영역·문항 화면. 학습지 스캔 위에 학번·이름 식별 칸을 그려 두었다." },
  { src: "./screens/linking.png", tab: "학생 연결", alt: "5단계 학생 연결 화면. PC 안에서 읽은 학번과 이름으로 제출 건 네 개가 학생에게 자동 연결되었다." },
  { src: "./screens/redact.png", tab: "제거본 승인", alt: "6단계 제거본 확인 화면. 이름·학번 칸을 지운 그림을 쪽마다 보고 승인한다." },
  { src: "./screens/review.png", tab: "원본과 대조", alt: "7단계 검토 화면. 원본 그림과 OCR로 옮겨 적은 답을 나란히 보고 고친다." },
  { src: "./screens/accumulate.png", tab: "학생별 누적", alt: "8단계 누적 화면. 학생을 고르면 과제의 답이 날짜순으로 모여 보인다." },
];

export function ScreenCarousel() {
  const track = useRef<HTMLDivElement>(null);
  const [index, setIndex] = useState(0);

  const goTo = useCallback((i: number) => {
    const el = track.current;
    if (!el) return;
    const next = (i + slides.length) % slides.length;
    const reduce = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    el.scrollTo({ left: next * el.clientWidth, behavior: reduce ? "auto" : "smooth" });
  }, []);

  useEffect(() => {
    const el = track.current;
    if (!el) return;
    const onScroll = () => setIndex(Math.round(el.scrollLeft / el.clientWidth));
    el.addEventListener("scroll", onScroll, { passive: true });
    return () => el.removeEventListener("scroll", onScroll);
  }, []);

  return (
    <section
      aria-roledescription="carousel"
      aria-label="손글 앱 화면"
      className="w-full"
      onKeyDown={(e) => {
        if (e.key === "ArrowRight") { e.preventDefault(); goTo(index + 1); }
        if (e.key === "ArrowLeft") { e.preventDefault(); goTo(index - 1); }
      }}
    >
      <div className="relative">
        <div className="overflow-hidden rounded-xl border border-[#d5dee8] bg-white shadow-[0_24px_60px_-24px_rgba(18,48,79,.4)]">
          <div
            ref={track}
            tabIndex={0}
            aria-live="polite"
            className="flex snap-x snap-mandatory overflow-x-auto [scrollbar-width:none] [&::-webkit-scrollbar]:hidden"
          >
            {slides.map((s, i) => (
              <figure
                key={s.src}
                role="group"
                aria-roledescription="slide"
                aria-label={`${i + 1} / ${slides.length}: ${s.tab}`}
                className="m-0 w-full shrink-0 snap-start"
              >
                <img
                  src={s.src}
                  alt={s.alt}
                  width={1440}
                  height={714}
                  loading={i === 0 ? "eager" : "lazy"}
                  draggable={false}
                  className="block aspect-[1440/714] w-full select-none"
                />
              </figure>
            ))}
          </div>
        </div>
        <button
          type="button"
          onClick={() => goTo(index - 1)}
          aria-label="이전 화면"
          className="absolute top-1/2 left-0 grid size-10 -translate-x-1/3 -translate-y-1/2 place-items-center rounded-full border bg-white text-navy shadow-md hover:bg-accent sm:-translate-x-1/2"
        >
          <ChevronLeft className="size-5" />
        </button>
        <button
          type="button"
          onClick={() => goTo(index + 1)}
          aria-label="다음 화면"
          className="absolute top-1/2 right-0 grid size-10 translate-x-1/3 -translate-y-1/2 place-items-center rounded-full border bg-white text-navy shadow-md hover:bg-accent sm:translate-x-1/2"
        >
          <ChevronRight className="size-5" />
        </button>
      </div>
      <ol className="mt-4 grid grid-cols-2 gap-2 sm:grid-cols-5" aria-label="화면 고르기">
        {slides.map((s, i) => (
          <li key={s.src}>
            <button
              type="button"
              onClick={() => goTo(i)}
              aria-current={i === index ? "step" : undefined}
              className={
                "flex w-full items-center gap-2 rounded-lg border px-3 py-2 text-left text-[13px] font-semibold transition-colors " +
                (i === index ? "border-primary bg-white text-blue-strong shadow-sm" : "border-transparent text-ink-2 hover:bg-white/70")
              }
            >
              <span
                className={
                  "grid size-5 shrink-0 place-items-center rounded-full text-[11px] " +
                  (i === index ? "bg-primary text-white" : "bg-[#dfe6ee] text-ink-2")
                }
              >
                {i + 1}
              </span>
              {s.tab}
            </button>
          </li>
        ))}
      </ol>
      <p className="mt-3 text-center text-[12.5px] text-muted-foreground">실제 앱 화면입니다. 학생 이름과 학습지, 답은 모두 가상 예시입니다.</p>
    </section>
  );
}
