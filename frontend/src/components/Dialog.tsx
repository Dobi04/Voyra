import { useEffect, useId, useRef } from 'react';
import type { ReactNode } from 'react';

type Props = {
  isDark: boolean;
  title: string;
  onClose: () => void;
  /** While a request is running, the dialog cannot be closed. */
  isBusy?: boolean;
  size?: 'small' | 'large';
  children: ReactNode;
};

const focusable = 'button:not(:disabled), input:not(:disabled):not([type="file"]), select:not(:disabled), textarea:not(:disabled), a[href], [tabindex="0"]';

export default function Dialog({ isDark, title, onClose, isBusy = false, size = 'small', children }: Props) {
  const titleId = useId();
  const panelRef = useRef<HTMLElement>(null);

  // Moves the focus into the dialog, and returns it when the dialog closes.
  useEffect(() => {
    const previous = document.activeElement as HTMLElement | null;
    panelRef.current?.focus();
    return () => previous?.focus();
  }, []);

  useEffect(() => {
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && !isBusy) onClose();
      if (event.key !== 'Tab' || !panelRef.current) return;

      const items = [...panelRef.current.querySelectorAll<HTMLElement>(focusable)];
      const active = document.activeElement;
      const isOutside = !panelRef.current.contains(active) || active === panelRef.current;
      if (event.shiftKey && (isOutside || active === items[0])) {
        event.preventDefault();
        items.at(-1)?.focus();
      } else if (!event.shiftKey && (isOutside || active === items.at(-1))) {
        event.preventDefault();
        items[0]?.focus();
      }
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [onClose, isBusy]);

  return (
    <div
      className="fixed inset-0 z-50 flex items-end justify-center bg-slate-950/75 p-0 backdrop-blur-md sm:items-center sm:p-4"
      // Not onClick: selecting text and releasing the mouse outside would close the dialog.
      onMouseDown={(event) => { if (event.target === event.currentTarget && !isBusy) onClose(); }}
    >
      <section
        ref={panelRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        tabIndex={-1}
        className={`max-h-[calc(100dvh-1rem)] w-full overflow-y-auto rounded-t-[28px] border p-5 shadow-2xl outline-none sm:rounded-[28px] ${size === 'large' ? 'max-w-3xl' : 'max-w-lg'} ${isDark ? 'border-slate-800 bg-slate-900 shadow-black/40' : 'border-slate-200 bg-white shadow-slate-900/10'}`}
      >
        <div className="mb-5 flex items-center justify-between gap-4">
          <h1 id={titleId} className={`min-w-0 text-2xl font-black wrap-anywhere ${isDark ? 'text-white' : 'text-slate-900'}`}>{title}</h1>
          <button type="button" onClick={onClose} disabled={isBusy} aria-label="Close modal" className={`flex h-9 w-9 shrink-0 items-center justify-center rounded-full text-xl transition disabled:cursor-not-allowed disabled:opacity-50 ${isDark ? 'bg-slate-800 text-slate-200 hover:bg-slate-700' : 'bg-slate-100 text-slate-700 hover:bg-slate-200'}`}>×</button>
        </div>
        {children}
      </section>
    </div>
  );
}
