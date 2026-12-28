import axios from 'axios';
import { useEffect, useRef, useState } from 'react';
import { Link, useLocation, useNavigate, useOutletContext } from 'react-router-dom';
import { deleteAccount, getDeletionPreview, sendDeletionCode } from '../api/accountDeletion';
import ConfirmIdentityForm from '../features/account/ConfirmIdentityForm';
import { clearChoices, readChoices, saveChoices, type SuccessorChoices } from '../features/account/deletion/savedChoices';
import SuccessorChoice, { type Successor } from '../features/account/deletion/SuccessorChoice';
import { useMfaSetup } from '../hooks/useMfaSetup';
import type { LayoutOutletContext } from '../layouts/MainLayout';
import { formatDate } from '../lib/format';
import { getErrorMessage } from '../lib/http';
import { MFA_SETUP_PATH } from '../lib/mfaSetup';
import { clearSignedInUser } from '../lib/session';
import { getFormClasses } from '../lib/themeClasses';
import type { AccountDeletionPreview } from '../types/accountDeletion';
import type { GoogleLocationState } from '../types/google';
import type { IdentityConfirmation } from '../types/mfa';

const loadError = 'Failed to load what will happen to your account.';

/** Shows what deleting the account means, asks about the organisations, and confirms the identity. */
export default function DeleteAccountPage() {
  const outletContext = useOutletContext<LayoutOutletContext | undefined>();
  const isDark = outletContext?.theme === 'dark';
  const classes = getFormClasses(isDark);
  const navigate = useNavigate();
  const { isRequired: mustSetUpMfa } = useMfaSetup();
  const previousPage = mustSetUpMfa ? MFA_SETUP_PATH : '/account';
  const isConfirmedWithGoogle = (useLocation().state as GoogleLocationState)?.confirmedAction === 'AccountDelete';
  const [preview, setPreview] = useState<AccountDeletionPreview | null>(null);
  // Only a return from Google continues with earlier choices.
  const [choices, setChoices] = useState<SuccessorChoices>(() => (isConfirmedWithGoogle ? readChoices() : {}));
  const [error, setError] = useState('');
  const isDeleted = useRef(false);

  useEffect(() => {
    let isCurrent = true;
    getDeletionPreview()
      .then((data) => { if (isCurrent) setPreview(data); })
      .catch((requestError: unknown) => { if (isCurrent) setError(getErrorMessage(requestError, loadError)); });
    return () => { isCurrent = false; };
  }, []);

  useEffect(() => saveChoices(choices), [choices]);

  // The API has already ended the session. The interface follows after leaving, because this page is only for signed-in users.
  useEffect(() => () => {
    if (isDeleted.current) clearSignedInUser();
  }, []);

  if (error) return <p role="alert" className="rounded-2xl border border-rose-200 bg-rose-50 p-5 text-sm text-rose-700">{error}</p>;
  if (!preview) return <p className={`${classes.card} text-sm ${classes.text}`}>Loading...</p>;

  const { organisations } = preview;
  const deletionDate = formatDate(preview.deletionDate);

  const choose = (organisationId: number, successor: Successor | null) => setChoices((current) => ({ ...current, [organisationId]: successor }));

  const cancel = () => {
    clearChoices();
    void navigate(previousPage);
  };

  const handleDelete = async (confirmation: IdentityConfirmation) => {
    try {
      const date = await deleteAccount(confirmation, organisations.map(({ organisationId, firstCandidate }) => {
        const successorId = choices[organisationId]?.memberId ?? null;
        return { organisationId, successorId, acceptsDeletion: successorId === null && !firstCandidate };
      }));
      clearChoices();
      isDeleted.current = true;
      void navigate('/account/deleted', { replace: true, state: { deletionDate: date } });
    } catch (requestError: unknown) {
      // Something has changed since the page was loaded, so the user must see it before confirming again.
      if (axios.isAxiosError(requestError) && requestError.response?.status === 409) {
        try {
          setPreview(await getDeletionPreview());
          setChoices({});
        } catch (reloadError: unknown) {
          setError(getErrorMessage(reloadError, loadError));
        }
      }
      throw requestError;
    }
  };

  return (
    <section className="space-y-4" aria-label="Delete account page">
      <div className={classes.card}>
        <Link to={previousPage} onClick={clearChoices} className={`text-sm ${classes.link}`}>{mustSetUpMfa ? 'Back to two-factor authentication' : 'Back to my account'}</Link>
        <h1 className={`mt-3 text-2xl font-black ${classes.title}`}>Delete account</h1>
        <ul className={`mt-3 list-disc space-y-2 pl-5 text-sm leading-6 ${classes.text}`}>
          <li>You will be signed out everywhere, and other people will no longer see you.</li>
          <li>Until <strong className={classes.title}>{deletionDate}</strong> you can restore the account: log in as usual and confirm it. Your memberships come back if they still exist.</li>
          <li>On that day your personal data will be deleted permanently. This cannot be undone.</li>
        </ul>
      </div>

      {preview.isLastAdministrator ? (
        <p role="alert" className={`${classes.card} ${classes.error}`}>You are the only administrator, so your account cannot be deleted. Someone else must become an administrator first.</p>
      ) : (
        <>
          {organisations.length > 0 && (
            <div className={classes.card}>
              <h2 className={`text-lg font-bold ${classes.title}`}>Your organisations</h2>
              <p className={`mt-2 text-sm leading-6 ${classes.text}`}>
                They will be suspended until someone takes over: members can only read them, and nobody else sees them. Each person who gets an offer has up to 7 days to answer.
                You lose an organisation as soon as someone accepts. If you restore your account before that, you stay the owner.
              </p>
              {mustSetUpMfa && <p className={`mt-2 text-sm leading-6 ${classes.text}`}>To choose who should take over, turn on two-factor authentication first. Without it, Voyra decides.</p>}
              <ul className="mt-4 space-y-3">
                {organisations.map((organisation) => (
                  <SuccessorChoice key={organisation.organisationId} isDark={isDark} organisation={organisation} deletionDate={preview.deletionDate} canChoose={!mustSetUpMfa} successor={choices[organisation.organisationId] ?? null} onChange={(successor) => choose(organisation.organisationId, successor)} />
                ))}
              </ul>
            </div>
          )}

          <div className={classes.card}>
            <h2 className={`text-lg font-bold ${classes.title}`}>Confirm that it is you</h2>
            <ConfirmIdentityForm
              isDark={isDark}
              codeSource={preview.hasMfa ? 'app' : preview.hasPassword ? 'email' : 'none'}
              onSendCode={sendDeletionCode}
              google={preview.hasPassword ? undefined : { action: 'AccountDelete', isConfirmed: isConfirmedWithGoogle }}
              submitLabel="Delete account"
              isDangerous
              onSubmit={handleDelete}
              onCancel={cancel}
            />
          </div>
        </>
      )}
    </section>
  );
}
