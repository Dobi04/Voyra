import { useState } from 'react';
import { createOrganisation } from '../../api/organisations';
import Dialog from '../../components/Dialog';
import OrganisationForm from './OrganisationForm';

type Props = {
  isDark: boolean;
  onClose: () => void;
  onCreated: () => void | Promise<void>;
};

export default function CreateOrganisationModal({ isDark, onClose, onCreated }: Props) {
  const [isBusy, setIsBusy] = useState(false);

  return (
    <Dialog isDark={isDark} title="Create organisation" size="large" onClose={onClose} isBusy={isBusy}>
      <OrganisationForm
        isDark={isDark}
        submitLabel="Create organisation"
        busyLabel="Creating..."
        errorMessage="Failed to create organisation."
        onSubmit={async (data) => { await createOrganisation(data); await onCreated(); }}
        onCancel={onClose}
        onBusyChange={setIsBusy}
      />
    </Dialog>
  );
}
