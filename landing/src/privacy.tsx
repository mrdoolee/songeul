import { StrictMode, type ReactNode } from "react";
import { createRoot } from "react-dom/client";
import "./index.css";
import policy from "../../docs/privacy-policy.md?raw";
import { SiteFooter } from "@/components/landing/sections";
import { APP_NAME } from "@/site";

const linkClass = "text-blue-strong underline underline-offset-4";

/** **굵게**, [글](주소), `코드`, 맨 주소만 해석한다. 처리방침에 쓰는 만큼이다. */
function inline(s: string): ReactNode[] {
  return s.split(/(\*\*[^*]+\*\*|\[[^\]]+\]\([^)\s]+\)|`[^`]+`|https?:\/\/[^\s,)]+)/g).map((part, i) => {
    if (part.startsWith("**")) return <strong key={i}>{part.slice(2, -2)}</strong>;
    const md = /^\[([^\]]+)\]\(([^)\s]+)\)$/.exec(part);
    if (md) return <a key={i} href={md[2]} target="_blank" rel="noopener noreferrer" className={linkClass}>{md[1]}</a>;
    if (/^`[^`]+`$/.test(part)) return <code key={i} className="rounded bg-canvas px-1 py-0.5 text-[0.92em]">{part.slice(1, -1)}</code>;
    if (/^https?:\/\//.test(part)) return <a key={i} href={part} target="_blank" rel="noopener noreferrer" className={linkClass}>{part}</a>;
    return part;
  });
}

const cells = (row: string) => row.trim().replace(/^\|/, "").replace(/\|$/, "").split("|").map((c) => c.trim());

/** 앱과 같은 개인정보 처리방침 원문을 그대로 보여 준다. 제목, 목록, 표, 문단만 해석한다. */
function renderMarkdown(md: string): ReactNode[] {
  const out: ReactNode[] = [];
  let list: string[] = [];
  let para: string[] = [];
  let table: string[] = [];
  const flush = () => {
    if (para.length) {
      out.push(<p key={out.length} className="mt-4 leading-[1.8] text-ink-2">{inline(para.join(" "))}</p>);
      para = [];
    }
    if (list.length) {
      out.push(
        <ul key={out.length} className="mt-4 list-disc space-y-2 pl-5 leading-[1.75] text-ink-2">
          {list.map((li, i) => <li key={i}>{inline(li)}</li>)}
        </ul>,
      );
      list = [];
    }
    if (table.length) {
      const [head, , ...body] = table;
      out.push(
        <div key={out.length} className="mt-4 overflow-x-auto rounded-lg border bg-white">
          <table className="w-full min-w-[36rem] border-collapse text-left text-[14px] leading-[1.65]">
            <thead className="bg-canvas">
              <tr>{cells(head).map((c, i) => <th key={i} scope="col" className="border-b px-3 py-2 font-semibold text-ink">{inline(c)}</th>)}</tr>
            </thead>
            <tbody>
              {body.map((row, r) => (
                <tr key={r} className="border-b last:border-b-0">
                  {cells(row).map((c, i) => <td key={i} className="px-3 py-2 align-top text-ink-2">{inline(c)}</td>)}
                </tr>
              ))}
            </tbody>
          </table>
        </div>,
      );
      table = [];
    }
  };
  for (const raw of md.split(/\r?\n/)) {
    const line = raw.trimEnd();
    if (!line.trim()) { flush(); continue; }
    if (line.trimStart().startsWith("|")) { if (!table.length) flush(); table.push(line); continue; }
    if (table.length) flush();
    if (line.startsWith("# ")) { flush(); out.push(<h1 key={out.length} className="font-display text-3xl font-bold text-navy sm:text-[2.2rem]">{line.slice(2)}</h1>); continue; }
    if (line.startsWith("## ")) { flush(); out.push(<h2 key={out.length} className="mt-10 font-display text-xl font-bold text-navy">{line.slice(3)}</h2>); continue; }
    if (line.startsWith("### ")) { flush(); out.push(<h3 key={out.length} className="mt-6 text-base font-semibold text-ink">{line.slice(4)}</h3>); continue; }
    if (/^\s*[-*] /.test(line)) { if (para.length) { const l = list; list = []; flush(); list = l; } list.push(line.replace(/^\s*[-*] /, "")); continue; }
    if (list.length) flush();
    para.push(line.trim());
  }
  flush();
  return out;
}

function PrivacyPage() {
  return (
    <>
      <header className="bg-desk text-white">
        <div className="mx-auto flex h-16 max-w-3xl items-center gap-2.5 px-4 sm:px-6">
          <a href="./" className="flex items-center gap-2.5">
            <img src="./logo.png" alt="" width={30} height={30} className="rounded-lg bg-white" />
            <span className="font-display font-bold">{APP_NAME}</span>
          </a>
          <a href="./" className="ml-auto text-sm text-white/80 underline-offset-4 hover:text-white hover:underline">처음 화면으로</a>
        </div>
      </header>
      <main className="mx-auto max-w-3xl px-4 py-12 text-[15px] sm:px-6 sm:py-16">{renderMarkdown(policy)}</main>
      <SiteFooter />
    </>
  );
}

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <PrivacyPage />
  </StrictMode>,
);
