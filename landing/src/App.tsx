import { Hero } from "@/components/landing/hero";
import {
  DownloadSection,
  EngineSection,
  FlowSection,
  PrivacySection,
  ScreensSection,
  SiteFooter,
  SiteHeader,
} from "@/components/landing/sections";

export default function App() {
  return (
    <>
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:top-3 focus:left-3 focus:z-50 focus:rounded-md focus:bg-white focus:px-4 focus:py-2">
        본문으로 건너뛰기
      </a>
      <SiteHeader />
      <main id="main">
        <div id="top">
          <Hero />
        </div>
        <FlowSection />
        <ScreensSection />
        <PrivacySection />
        <EngineSection />
        <DownloadSection />
      </main>
      <SiteFooter />
    </>
  );
}
