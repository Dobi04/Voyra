import { useState } from 'react';
import ConfirmDialog from '../../../components/ConfirmDialog';
import { formatDate } from '../../../lib/format';
import { getFormClasses } from '../../../lib/themeClasses';
import type { OrganisationToTransfer } from '../../../types/accountDeletion';
import type { OrganisationMember } from '../../../types/organisation';
import MemberPicker from '../../organisations/MemberPicker';
import { useOrganisationMembers } from '../../organisations/useOrganisationMembers';

export type Successor = { memberId: number; username: string };

type Props = {
  isDark: boolean;
  organisation: OrganisationToTransfer;
  deletionDate: string;
  /** The list of members is not available before a required setup of two-factor authentication. */
  canChoose: boolean;
  /** Null means that Voyra decides. */
  successor: Successor | null;
  onChange: (successor: Successor | null) => void;
};

/** Who is asked first to take over one organisation. */
export default function SuccessorChoice({ isDark, organisation, deletionDate, canChoose, successor, onChange }: Props) {
  const classes = getFormClasses(isDark);
  const [isChoosing, setIsChoosing] = useState(false);
  const { organisationName, otherMembersCount, firstCandidate } = organisation;
  const strong = (text: string) => <strong className={`wrap-anywhere ${classes.title}`}>{text}</strong>;
  const willBeDeleted = !successor && !firstCandidate;

  return (
    <li className={`rounded-2xl border p-4 ${isDark ? 'border-slate-700' : 'border-slate-200'}`}>
      <h3 className={`text-sm font-bold wrap-anywhere ${classes.title}`}>{organisationName}</h3>
      {willBeDeleted ? (
        <p className={`mt-2 rounded-xl border p-3 text-sm leading-6 ${isDark ? 'border-rose-500/30 bg-rose-500/10 text-rose-200' : 'border-rose-200 bg-rose-50 text-rose-700'}`}>
          {otherMembersCount === 0 ? 'You are the only member. ' : 'There is no Manager who could take over. '}
          <strong>This organisation and everything in it will be deleted on {formatDate(deletionDate)}</strong>, unless you restore your account before that.
        </p>
      ) : (
        <p className={`mt-2 text-sm leading-6 ${classes.text}`}>
          {successor
            ? <>{strong(successor.username)} gets the first offer to take over. If they do not accept it, the Managers are next.</>
            : <>Voyra decides: {strong(firstCandidate!)} gets the first offer, then the other Managers, by how long they have been members.</>}
        </p>
      )}
      {canChoose && otherMembersCount > 0 && (
        <div className="mt-3 flex flex-wrap gap-2">
          <button type="button" onClick={() => setIsChoosing(true)} aria-label={`Choose a member of ${organisationName}`} className={classes.secondaryButton}>{successor ? 'Choose someone else' : 'Choose a member'}</button>
          {successor && <button type="button" onClick={() => onChange(null)} aria-label={`Let Voyra decide about ${organisationName}`} className={classes.secondaryButton}>Let Voyra decide</button>}
        </div>
      )}
      {isChoosing && (
        <SuccessorDialog isDark={isDark} organisation={organisation} current={successor} onClose={() => setIsChoosing(false)} onChosen={(member) => { setIsChoosing(false); onChange(member); }} />
      )}
    </li>
  );
}

type DialogProps = { isDark: boolean; organisation: OrganisationToTransfer; current: Successor | null; onClose: () => void; onChosen: (member: Successor) => void };

function SuccessorDialog({ isDark, organisation, current, onClose, onChosen }: DialogProps) {
  const query = useOrganisationMembers(organisation.organisationId);
  const [member, setMember] = useState<Successor | null>(current);

  const select = ({ memberId, username }: OrganisationMember) => setMember({ memberId, username });

  return (
    <ConfirmDialog isDark={isDark} title="Who should take over?" confirmLabel="Choose" busyLabel="Choose" errorMessage="" isDangerous={false} canConfirm={member !== null} onConfirm={async () => { if (member) onChosen(member); }} onClose={onClose}>
      <p>The member you choose gets an offer and can accept or decline it. You stay the owner until someone accepts.</p>
      <MemberPicker isDark={isDark} query={query} legend={`Members of ${organisation.organisationName}`} selectedId={member?.memberId ?? null} onSelect={select} />
    </ConfirmDialog>
  );
}
