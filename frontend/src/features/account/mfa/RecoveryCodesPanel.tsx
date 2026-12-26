import { getFormClasses } from '../../../lib/themeClasses';
import CopyButton from './CopyButton';

type Props = { isDark: boolean; codes: string[]; onDone: () => void };

/** The only time the codes are visible: the database stores just their hashes. */
export default function RecoveryCodesPanel({ isDark, codes, onDone }: Props) {
  const classes = getFormClasses(isDark);
  const text = codes.join('\n');

  const download = () => {
    const url = URL.createObjectURL(new Blob([`Voyra recovery codes\nEach code works once.\n\n${text}\n`], { type: 'text/plain' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = 'voyra-recovery-codes.txt';
    link.click();
    URL.revokeObjectURL(url);
  };

  return (
    <div className="mt-4">
      <p className={`text-sm leading-6 ${classes.text}`}>
        Use one of these codes to log in if you lose your phone. Each code works once. Save them now, because they will not be shown again.
      </p>
      <ul aria-label="Recovery codes" className={`mt-4 grid gap-2 rounded-2xl border p-4 font-mono text-sm font-semibold sm:grid-cols-2 ${isDark ? 'border-slate-700 bg-slate-800' : 'border-slate-200 bg-slate-50'} ${classes.title}`}>
        {codes.map((code) => <li key={code}>{code}</li>)}
      </ul>
      <div className="mt-4 flex flex-wrap gap-2">
        <CopyButton text={text} label="Copy" className={classes.secondaryButton} />
        <button type="button" onClick={download} className={classes.secondaryButton}>Download</button>
        <button type="button" onClick={onDone} className={classes.primaryButton}>I have saved the codes</button>
      </div>
    </div>
  );
}
