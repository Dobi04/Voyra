import axios from 'axios';
import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useNavigate, useOutletContext, useParams } from 'react-router-dom';
import { getOrganisationById, joinOrganisation } from '../api/organisations';
import EditOrganisationModal from '../features/organisations/EditOrganisationModal';
import OrganisationAbout from '../features/organisations/OrganisationAbout';
import OrganisationHeader from '../features/organisations/OrganisationHeader';
import OrganisationMembers from '../features/organisations/OrganisationMembers';
import OrganisationSettings from '../features/organisations/OrganisationSettings';
import OwnerMfaReminder from '../features/organisations/OwnerMfaReminder';
import { getPermissions } from '../features/organisations/permissions';
import { getErrorMessage } from '../lib/http';
import { formatDate } from '../lib/format';
import { getFormClasses, getNoticeClasses } from '../lib/themeClasses';
import { useAuth } from '../hooks/useAuth';
import type { LayoutOutletContext } from '../layouts/MainLayout';
import type { OrganisationDetails } from '../types/organisation';

/** Answers that mean the user may no longer see the organisation, unlike a failed connection. */
const lostAccessStatuses = [403, 404, 409];

/** The only page of an organisation. What it shows depends on the user's role in that organisation. */
export default function OrganisationDetailsPage() {
  const { theme, openAuth } = useOutletContext<LayoutOutletContext>();
  const { isLogedIn } = useAuth();
  const isDark = theme === 'dark';
  const classes = getFormClasses(isDark);
  const { id = '' } = useParams();
  const navigate = useNavigate();
  const [organisation, setOrganisation] = useState<OrganisationDetails | null>(null);
  const [isJoining, setIsJoining] = useState(false);
  const [isEditOpen, setIsEditOpen] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const requestId = useRef(0);

  /** A refresh keeps the current content on the page until the new one arrives, and also when the connection fails. */
  const load = useCallback(async (isRefresh = false) => {
    const currentRequestId = ++requestId.current;
    try {
      const data = await getOrganisationById(id);
      if (currentRequestId === requestId.current) setOrganisation(data);
    } catch (requestError: unknown) {
      if (currentRequestId !== requestId.current) return;
      const status = axios.isAxiosError(requestError) ? requestError.response?.status : undefined;
      if (isRefresh && !lostAccessStatuses.includes(status ?? 0)) setActionError('The page could not be refreshed. Reload it to see the current details.');
      else setError(getErrorMessage(requestError, 'Failed to load organisation.'));
    }
  }, [id]);

  useEffect(() => {
    setOrganisation(null);
    setError(null);
    setActionError(null);
    setMessage(null);
    setIsEditOpen(false);
    void load();
  }, [load, isLogedIn]);

  const refresh = (text: string) => {
    setMessage(text);
    setActionError(null);
    void load(true);
  };

  const handleJoin = async () => {
    if (!organisation) return;
    setIsJoining(true);
    setMessage(null);
    setActionError(null);
    try {
      await joinOrganisation(id);
      // Payments are not implemented yet.
      refresh(organisation.subscriptionType === 'Free' ? 'You joined.' : 'You joined. Payment is pending.');
    } catch (requestError) {
      setActionError(getErrorMessage(requestError, 'Failed to join organisation.'));
    } finally {
      setIsJoining(false);
    }
  };

  if (error) return <p role="alert" className="rounded-2xl border border-rose-200 bg-rose-50 p-5 text-sm text-rose-700">{error}</p>;
  if (!organisation) return <p className={`${classes.card} text-sm ${classes.text}`}>Loading organisation...</p>;

  const permissions = getPermissions(organisation.myRole, organisation.isWaitingForMfa, organisation.isSuspended);

  let action;
  if (!isLogedIn) action = <button type="button" onClick={() => openAuth('login')} className={classes.primaryButton}>Log in to join organisation</button>;
  else if (!organisation.myRole) action = <button type="button" onClick={handleJoin} disabled={isJoining} className={classes.primaryButton}>{isJoining ? 'Joining...' : 'Join organisation'}</button>;
  else if (permissions.canEdit) action = <button type="button" onClick={() => setIsEditOpen(true)} className={classes.primaryButton}>Edit organisation</button>;

  return (
    <div className="space-y-4">
      <OrganisationHeader isDark={isDark} organisation={organisation} action={action}>
        {message && <p role="status" className={`mt-3 ${classes.success}`}>{message}</p>}
        {organisation.isSuspended && (
          <p role="status" className={`mt-4 ${getNoticeClasses(isDark)}`}>
            <strong>This organisation is suspended until it gets a new owner.</strong> Until then it can only be read, and only by its members.
            If nobody takes over by {formatDate(organisation.suspendedUntil)}, it will be deleted.
          </p>
        )}
        {organisation.myRole === 'Owner' && <OwnerMfaReminder isDark={isDark} className="mt-4" />}
        {organisation.isWaitingForMfa && !organisation.isSuspended && (
          <p className={`mt-4 ${getNoticeClasses(isDark)}`}>
            The role {organisation.myRole} works only with two-factor authentication. Until you turn it on, you can do the same as a participant.{' '}
            <Link to="/account/mfa" className={classes.link}>Set up two-factor authentication</Link>
          </p>
        )}
        {actionError && <p role="alert" className={`mt-3 ${classes.error}`}>{actionError}</p>}
      </OrganisationHeader>
      <OrganisationAbout isDark={isDark} organisation={organisation} />
      {permissions.canViewMembers && (
        // The key reloads the list when the ownership changes, because the roles in it change too.
        <OrganisationMembers key={`${organisation.id}-${organisation.ownerId}`} isDark={isDark} organisationId={organisation.id} permissions={permissions} onChanged={refresh} />
      )}
      {organisation.myRole && (
        <OrganisationSettings
          isDark={isDark}
          organisation={organisation}
          permissions={permissions}
          onTransferred={(newOwner) => refresh(`${newOwner} is now the owner. You are a participant.`)}
          onLeft={() => navigate('/joined-organisations')}
          onDeleted={() => navigate('/my-organisations')}
        />
      )}
      {isEditOpen && <EditOrganisationModal isDark={isDark} organisation={organisation} canEditTerms={permissions.canEditTerms} onClose={() => setIsEditOpen(false)} onSaved={() => { setIsEditOpen(false); refresh('Changes saved.'); }} />}
    </div>
  );
}
