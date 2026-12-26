import { useState } from 'react';
import { updateAccount } from '../../api/account';
import { getErrorMessage } from '../../lib/http';
import type { Account } from '../../types/account';

type Props = {
  isDark: boolean;
  account: Account;
  onSaved: (account: Account) => void;
};

const maxLength = 100;

export default function ProfileForm({ isDark, account, onSaved }: Props) {
  const [name, setName] = useState(account.name);
  const [surname, setSurname] = useState(account.surname);
  const [isSaving, setIsSaving] = useState(false);
  const [isSaved, setIsSaved] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const trimmedName = name.trim();
  const trimmedSurname = surname.trim();
  const canSave = !isSaving && Boolean(trimmedName && trimmedSurname)
    && (trimmedName !== account.name || trimmedSurname !== account.surname);

  const labelClasses = `mb-2 block text-sm font-medium ${isDark ? 'text-slate-300' : 'text-slate-700'}`;
  const inputClasses = `w-full rounded-xl border px-4 py-3 text-sm outline-none transition focus:border-brand-500 focus:ring-2 focus:ring-brand-500/30 ${
    isDark ? 'border-slate-700 bg-slate-800 text-white' : 'border-slate-200 bg-white text-slate-900'
  }`;

  const handleSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!canSave) return;
    setIsSaving(true);
    setIsSaved(false);
    setError(null);
    try {
      const saved = await updateAccount({ name: trimmedName, surname: trimmedSurname });
      setName(saved.name);
      setSurname(saved.surname);
      setIsSaved(true);
      onSaved(saved);
    } catch (requestError: unknown) {
      setError(getErrorMessage(requestError, 'Failed to save your details.'));
    } finally {
      setIsSaving(false);
    }
  };

  const edit = (update: (value: string) => void) => (event: React.ChangeEvent<HTMLInputElement>) => {
    update(event.target.value);
    setIsSaved(false);
  };

  return (
    <form onSubmit={handleSubmit} className="mt-4 space-y-4">
      <label className="block">
        <span className={labelClasses}>Name</span>
        <input value={name} onChange={edit(setName)} required maxLength={maxLength} disabled={isSaving} autoComplete="given-name" className={inputClasses} />
      </label>
      <label className="block">
        <span className={labelClasses}>Surname</span>
        <input value={surname} onChange={edit(setSurname)} required maxLength={maxLength} disabled={isSaving} autoComplete="family-name" className={inputClasses} />
      </label>
      {error && <p role="alert" className={`text-sm font-medium ${isDark ? 'text-rose-300' : 'text-rose-700'}`}>{error}</p>}
      {isSaved && <p role="status" className={`text-sm font-medium ${isDark ? 'text-emerald-300' : 'text-emerald-700'}`}>Your details are saved.</p>}
      <button type="submit" disabled={!canSave} className="w-full rounded-2xl voyra-gradient px-4 py-3 text-sm font-semibold text-white transition enabled:hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-50">
        {isSaving ? 'Saving...' : 'Save changes'}
      </button>
    </form>
  );
}
