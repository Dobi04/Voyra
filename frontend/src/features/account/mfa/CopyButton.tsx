import { useState } from 'react';

type Props = { text: string; label: string; className: string };

/** Hidden where the browser has no clipboard, which it offers only over HTTPS and on localhost. */
export default function CopyButton({ text, label, className }: Props) {
  const [result, setResult] = useState<'copied' | 'failed' | null>(null);

  if (typeof navigator.clipboard?.writeText !== 'function') return null;

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(text);
      setResult('copied');
    } catch {
      setResult('failed');
    }
  };

  return (
    <button type="button" onClick={copy} className={className}>
      <span aria-live="polite">{result === 'copied' ? 'Copied' : result === 'failed' ? 'Copying failed' : label}</span>
    </button>
  );
}
