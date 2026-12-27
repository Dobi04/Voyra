import { useState } from 'react';
import { deleteOrganisation } from '../../api/organisations';
import ConfirmDialog from '../../components/ConfirmDialog';
import { getFormClasses } from '../../lib/themeClasses';
import type { OrganisationDetails } from '../../types/organisation';

type Props = {
  isDark: boolean;
  organisation: OrganisationDetails;
  onClose: () => void;
  onDeleted: () => void;
};

// Browsers show repeated spaces as one, so the owner could not see that the name contains more.
const normalise = (value: string) => value.trim().replace(/\s+/g, ' ');

export default function DeleteOrganisationDialog({ isDark, organisation, onClose, onDeleted }: Props) {
  const classes = getFormClasses(isDark);
  const [typedName, setTypedName] = useState('');
  const name = normalise(organisation.organisationName);

  const handleConfirm = async () => {
    await deleteOrganisation(organisation.id);
    onDeleted();
  };

  return (
    <ConfirmDialog isDark={isDark} title="Delete organisation" confirmLabel="Delete permanently" busyLabel="Deleting..." errorMessage="Failed to delete the organisation." canConfirm={normalise(typedName) === name} onConfirm={handleConfirm} onClose={onClose}>
      <div>
        <p>This permanently deletes:</p>
        <ul className="mt-2 list-disc space-y-1 pl-5">
          <li>the organisation and its details</li>
          <li>all memberships ({organisation.membersCount}), including yours</li>
          <li>all its excursions and notifications</li>
        </ul>
        <p className={`mt-3 font-semibold ${classes.title}`}>This cannot be undone. To keep the organisation, transfer it to another member instead.</p>
      </div>
      <div>
        <label htmlFor="deleteName" className={classes.label}>Type <strong className={`wrap-anywhere ${classes.title}`}>{name}</strong> to confirm</label>
        <input id="deleteName" autoComplete="off" value={typedName} onChange={(event) => setTypedName(event.target.value)} className={classes.input} />
      </div>
    </ConfirmDialog>
  );
}
