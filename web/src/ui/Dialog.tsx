import { useEffect, useRef, type ReactNode } from 'react';
import { Close } from './Icons';

interface Props {
  title: string;
  onClose: () => void;
  children: ReactNode;
  footer?: ReactNode;
  /** A side panel instead of a centred dialog. */
  drawer?: boolean;
  labelledBy?: string;
}

/** A modal that traps focus, closes on Escape and on a click outside, and gives focus back on close. */
export function Dialog({ title, onClose, children, footer, drawer }: Props) {
  const panel = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null;
    const first = panel.current?.querySelector<HTMLElement>('input, select, textarea, button:not([data-close])');
    (first ?? panel.current)?.focus();
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') onClose();
      if (event.key !== 'Tab' || !panel.current) return;
      const items = [...panel.current.querySelectorAll<HTMLElement>('a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])')];
      const [head, tail] = [items[0], items[items.length - 1]];
      if (event.shiftKey && document.activeElement === head) { tail?.focus(); event.preventDefault(); }
      else if (!event.shiftKey && document.activeElement === tail) { head?.focus(); event.preventDefault(); }
    };
    document.addEventListener('keydown', onKey);
    document.body.style.overflow = 'hidden';
    return () => {
      document.removeEventListener('keydown', onKey);
      document.body.style.overflow = '';
      opener?.focus?.();
    };
  }, [onClose]);

  return (
    <div className={drawer ? 'overlay drawer-overlay' : 'overlay'} onMouseDown={(event) => event.target === event.currentTarget && onClose()}>
      <div ref={panel} className={drawer ? 'drawer' : 'dialog'} role="dialog" aria-modal="true" aria-label={title} tabIndex={-1}>
        <header>
          <h2>{title}</h2>
          <button type="button" className="btn ghost icon-btn" onClick={onClose} aria-label="Close" data-close>
            <Close />
          </button>
        </header>
        <div className="body">{children}</div>
        {footer && <footer>{footer}</footer>}
      </div>
    </div>
  );
}
