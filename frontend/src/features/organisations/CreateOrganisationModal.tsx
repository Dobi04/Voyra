import { useState } from 'react';
import { createOrganisation } from '../../api/organisations';
import Dialog from '../../components/Dialog';
import { useMfaStatus } from '../../hooks/useMfaStatus';
import { getFormClasses } from '../../lib/themeClasses';
import OrganisationForm from './OrganisationForm';
import OwnerMfaNotice from './OwnerMfaNotice';

type Props = {
  isDark: boolean;
  onClose: () => void;
  onCreated: () => void | Promise<void>;
};

export default function CreateOrganisationModal({ isDark, onClose, onCreated }: Props) {
  const [isBusy, setIsBusy] = useState(false);
  const mfa = useMfaStatus();

  return (
    <Dialog isDark={isDark} title="Create organisation" size="large" onClose={onClose} isBusy={isBusy}>
      {mfa.isLoading && <p role="status" className={`text-sm ${getFormClasses(isDark).text}`}>Loading...</p>}
      {mfa.isOff && <OwnerMfaNotice isDark={isDark}>Turn it on first, and then create the organisation.</OwnerMfaNotice>}
      {!mfa.isLoading && !mfa.isOff && <OrganisationForm
        isDark={isDark}
        submitLabel="Create organisation"
        busyLabel="Creating..."
        errorMessage="Failed to create organisation."
        onSubmit={async (data) => { await createOrganisation(data); await onCreated(); }}
        onCancel={onClose}
        onBusyChange={setIsBusy}
      />}
    </Dialog>
  );
}
