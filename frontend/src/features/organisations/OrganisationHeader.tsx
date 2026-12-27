import type { ReactNode } from 'react';
import OrganisationLogo from '../../components/OrganisationLogo';
import { getFormClasses } from '../../lib/themeClasses';
import type { OrganisationDetails } from '../../types/organisation';

type Props = {
  isDark: boolean;
  organisation: OrganisationDetails;
  /** The one highlighted action for the current user, if there is any. */
  action?: ReactNode;
  children?: ReactNode;
};

export default function OrganisationHeader({ isDark, organisation, action, children }: Props) {
  const classes = getFormClasses(isDark);
  const facts = [
    organisation.type === 'NoneAdded' ? null : organisation.type,
    organisation.visibility,
    `${organisation.membersCount} ${organisation.membersCount === 1 ? 'member' : 'members'}`,
  ].filter(Boolean);

  return (
    <header className={classes.card}>
      <div className="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
        <div className="flex min-w-0 items-center gap-3">
          <OrganisationLogo name={organisation.organisationName} logo={organisation.organisationLogo} sizeClasses="h-16 w-16" />
          <div className="min-w-0">
            <h1 className={`text-2xl font-black wrap-anywhere ${classes.title}`}>{organisation.organisationName}</h1>
            <p className={`mt-1 text-sm wrap-anywhere ${classes.text}`}>{facts.join(' · ')}</p>
            {organisation.myRole && <p className="mt-2"><span className={classes.badge}>Your role: {organisation.myRole}</span></p>}
          </div>
        </div>
        {action && <div className="flex shrink-0 flex-col">{action}</div>}
      </div>
      {children}
    </header>
  );
}
