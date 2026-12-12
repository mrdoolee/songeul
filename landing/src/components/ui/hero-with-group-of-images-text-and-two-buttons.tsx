import { Download, ListChecks } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { ScreenCarousel } from "@/components/landing/screen-carousel";
import { APP_VERSION, DOWNLOAD_URL } from "@/site";

/*
 * 21st.dev "hero with group of images, text and two buttons" 구조를 따른다.
 * 위: 배지·제목·설명·버튼 두 개. 아래: 앱 화면이 가로로 넓어서 캐러셀을 한 줄 전체로 둔다.
 */
function Hero() {
  const downloadHref = DOWNLOAD_URL || "#download";
  return (
    <div className="w-full py-14 sm:py-20 lg:py-24">
      <div className="mx-auto max-w-6xl px-4 sm:px-6">
        <div className="grid grid-cols-1 items-end gap-8 lg:grid-cols-[minmax(0,1fr)_minmax(0,0.9fr)] lg:gap-14">
          <div className="flex flex-col gap-6">
            <div>
              <Badge variant="outline" className="border-primary/30 bg-card px-3 py-1 text-[13px] font-semibold text-accent-foreground">
                같은 학습지를 낸 한 학급 분량을 한 번에
              </Badge>
            </div>
            <h1 className="text-left font-serif text-[2.5rem] leading-[1.25] font-bold tracking-[-0.02em] text-navy sm:text-5xl xl:text-[3.2rem]">
              <span className="sm:whitespace-nowrap">스캔한 학습지 묶음이</span>
              <br />
              <span className="sm:whitespace-nowrap">학생별 답안표가 됩니다</span>
            </h1>
          </div>
          <div className="flex flex-col gap-5">
            <p className="text-left text-[17px] leading-[1.75] text-ink-2 sm:text-lg">
              학습지를 스캔해 넣으면 학생별로 묶고, 이름·학번을 지운 그림만 OCR에 보내 답을 문항별로 옮겨 적습니다.
              <br className="hidden sm:inline" /> 옮겨 적은 답은 선생님이 원본과 나란히 보고 확인합니다.
            </p>
            <div className="flex flex-col gap-3 sm:flex-row">
              <Button size="lg" className="h-12 gap-3 rounded-[10px] px-6 text-[15px] font-semibold" asChild>
                <a href={downloadHref}>
                  <Download className="size-4" /> Windows용 내려받기
                </a>
              </Button>
              <Button size="lg" variant="outline" className="h-12 gap-3 rounded-[10px] bg-card px-6 text-[15px] font-semibold text-accent-foreground" asChild>
                <a href="#flow">
                  <ListChecks className="size-4" /> 아홉 단계 보기
                </a>
              </Button>
            </div>
            <p className="text-[13px] leading-5 text-muted-foreground">
              Windows 10·11 64비트용 설치 파일입니다(버전 {APP_VERSION}). 관리자 권한 없이 설치합니다.
              <br />
              OCR은 선생님의 Claude·ChatGPT 구독이나 Gemini API 키로 씁니다.
            </p>
          </div>
        </div>
        <div className="mx-auto mt-12 w-full max-w-5xl">
          <ScreenCarousel />
        </div>
      </div>
    </div>
  );
}

export { Hero };
