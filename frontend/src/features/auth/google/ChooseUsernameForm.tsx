import { useState } from 'react';
import type { SignedInUser } from '../../../api/auth';
import { registerWithGoogle } from '../../../api/google';
import { getErrorMessage } from '../../../lib/http';
import { getFormClasses } from '../../../lib/themeClasses';
import type { GoogleResult } from '../../../types/google';

type Props = {
  isDark: boolean;
  result: GoogleResult;
  onSignedIn: (user: SignedInUser) => void;
};

const maxNameLength = 100;

/** The last step for a new user. The account is created only when this form is sent. */
export default function ChooseUsernameForm({ isDark, result, onSignedIn }: Props) {
  const [name, setName] = useState(result.name ?? '');
  const [surname, setSurname] = useState(result.surname ?? '');
  const [username, setUsername] = useState(result.suggestedUsername ?? '');
  const [error, setError] = useState('');
  const [isBusy, setIsBusy] = useState(false);
  const classes = getFormClasses(isDark);

  const handleSubmit = async (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setError('');
    setIsBusy(true);
    try {
      onSignedIn(await registerWithGoogle({ name: name.trim(), surname: surname.trim(), username: username.trim() }));
    } catch (requestError: unknown) {
      setError(getErrorMessage(requestError, 'Something went wrong.'));
      setIsBusy(false);
    }
  };

  return (
    <>
      <h1 className={`text-2xl font-black ${classes.title}`}>Finish creating your account</h1>
      <p className={`mt-3 text-sm leading-6 wrap-anywhere ${classes.text}`}>
        Google confirmed <strong className={classes.title}>{result.email}</strong>. Your account is created when you choose a username.
      </p>
      <form onSubmit={handleSubmit} className="mt-5 space-y-4">
        <label className="block">
          <span className={classes.label}>Username</span>
          <input value={username} onChange={(event) => setUsername(event.target.value)} required minLength={3} maxLength={50} autoComplete="username" spellCheck={false} aria-describedby="username-note" className={classes.input} />
          <span id="username-note" className={`mt-2 block text-xs ${classes.muted}`}>3 to 50 characters. Nobody else can have the same one.</span>
        </label>
        <label className="block">
          <span className={classes.label}>Name</span>
          <input value={name} onChange={(event) => setName(event.target.value)} required maxLength={maxNameLength} autoComplete="given-name" className={classes.input} />
        </label>
        <label className="block">
          <span className={classes.label}>Surname</span>
          <input value={surname} onChange={(event) => setSurname(event.target.value)} required maxLength={maxNameLength} autoComplete="family-name" className={classes.input} />
        </label>
        {error && <p role="alert" className={classes.error}>{error}</p>}
        <button type="submit" disabled={isBusy} className={`w-full ${classes.primaryButton}`}>{isBusy ? 'Please wait...' : 'Create account'}</button>
      </form>
    </>
  );
}
