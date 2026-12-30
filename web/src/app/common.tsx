import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { ApiError } from '../lib/api';
import { BookOpen, Check, Play, Quiz } from '../ui/Icons';
import type { CourseProgress, LessonKind } from '../lib/types';
import { relativeDays } from '../lib/format';

/** Loads data, again when a dependency changes or reload() is called. */
export function useLoad<T>(load: (signal: AbortSignal) => Promise<T>, deps: unknown[]) {
  const [state, setState] = useState<{ data?: T; error?: string; loading: boolean }>({ loading: true });
  const [tick, setTick] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    setState((current) => ({ ...current, loading: true }));
    load(controller.signal).then(
      (data) => !controller.signal.aborted && setState({ data, loading: false }),
      (error: unknown) => !controller.signal.aborted && setState({ error: message(error), loading: false }),
    );
    return () => controller.abort();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [...deps, tick]);
  const reload = useCallback(() => setTick((value) => value + 1), []);
  return { ...state, reload, setData: (data: T) => setState({ data, loading: false }) };
}

export function message(error: unknown) {
  if (error instanceof ApiError) return error.message;
  if (error instanceof DOMException && error.name === 'AbortError') return '';
  return 'Something went wrong. Try again.';
}

export const Loading = () => <div className="loading"><div className="spinner" role="status" aria-label="Loading" /></div>;

export function Failed({ error, retry }: { error: string; retry?: () => void }) {
  return (
    <div className="error-box row spread">
      <span>{error}</span>
      {retry && <button type="button" className="btn small" onClick={retry}>Try again</button>}
    </div>
  );
}

export function KindIcon({ kind }: { kind: LessonKind }) {
  return kind === 'Video' ? <Play /> : kind === 'Reading' ? <BookOpen /> : <Quiz />;
}

export function ProgressBadge({ progress, required }: { progress: CourseProgress; required?: boolean }) {
  if (progress.state === 'Completed') return <span className="badge done"><Check /> Completed</span>;
  if (progress.overdue && progress.dueAt) return <span className="badge overdue">Overdue, due {relativeDays(progress.dueAt)}</span>;
  if (required && progress.dueAt) return <span className="badge required">Due {relativeDays(progress.dueAt)}</span>;
  if (required) return <span className="badge required">Required</span>;
  return null;
}

export function initials(name: string) {
  return name.split(/\s+/).filter(Boolean).slice(0, 2).map((part) => part[0]!.toUpperCase()).join('');
}

export function PageHead({ title, sub, children }: { title: string; sub?: ReactNode; children?: ReactNode }) {
  return (
    <div className="page-head">
      <div>
        <h1>{title}</h1>
        {sub && <p className="muted">{sub}</p>}
      </div>
      {children && <div className="row">{children}</div>}
    </div>
  );
}

/** A small subset of Markdown, as the sample lessons and the editor use it: ## headings, lists, paragraphs, **bold**. Text only, never HTML. */
export function Prose({ text }: { text: string }) {
  const blocks = text.replace(/\r/g, '').split(/\n{2,}/).map((block) => block.trim()).filter(Boolean);
  return (
    <div className="reading">
      {blocks.map((block, index) => {
        if (block.startsWith('## ')) return <h2 key={index}>{inline(block.slice(3))}</h2>;
        const lines = block.split('\n');
        if (lines.every((line) => /^[-*] /.test(line))) return <ul key={index}>{lines.map((line, i) => <li key={i}>{inline(line.slice(2))}</li>)}</ul>;
        if (lines.every((line) => /^\d+\. /.test(line))) return <ol key={index}>{lines.map((line, i) => <li key={i}>{inline(line.replace(/^\d+\. /, ''))}</li>)}</ol>;
        if (lines[0]?.startsWith('## ')) {
          return (
            <div key={index}>
              <h2>{inline(lines[0].slice(3))}</h2>
              <p>{inline(lines.slice(1).join(' '))}</p>
            </div>
          );
        }
        return <p key={index}>{inline(lines.join(' '))}</p>;
      })}
    </div>
  );
}

function inline(text: string): ReactNode[] {
  return text.split(/(\*\*[^*]+\*\*)/g).map((part, index) => (part.startsWith('**') && part.endsWith('**') ? <strong key={index}>{part.slice(2, -2)}</strong> : part));
}
