import { useState } from 'react';
import { updateOrganisation } from '../../api/organisations';
import Dialog from '../../components/Dialog';
import type { OrganisationDetails } from '../../types/organisation';
import OrganisationForm from './OrganisationForm';

type Props = {
  isDark: boolean;
  organisation: OrganisationDetails;
  canEditTerms: boolean;
  onClose: () => void;
  onSaved: () => void;
};

export default function EditOrganisationModal({ isDark, organisation, canEditTerms, onClose, onSaved }: Props) {
  const [isBusy, setIsBusy] = useState(false);

  return (
    <Dialog isDark={isDark} title="Edit organisation" size="large" onClose={onClose} isBusy={isBusy}>
      <OrganisationForm
        isDark={isDark}
        organisation={organisation}
        canEditTerms={canEditTerms}
        submitLabel="Save changes"
        busyLabel="Saving..."
        errorMessage="Failed to save the changes."
        onSubmit={async (data) => { await updateOrganisation(organisation.id, data); onSaved(); }}
        onCancel={onClose}
        onBusyChange={setIsBusy}
      />
    </Dialog>
  );
}
