import { useNavigate } from 'react-router-dom';
import type { OrganisationSummary } from '../types/organisation';
import RoleMfaReminder from '../features/organisations/RoleMfaReminder';
import OrganisationLogo from './OrganisationLogo';

type OrganisationCardProps = {
  isDark: boolean;
  organisation: OrganisationSummary;
};

export default function OrganisationCard({ isDark, organisation }: OrganisationCardProps) {
  const navigate = useNavigate();

  return (
    <article className={`rounded-2xl border p-4 shadow-sm transition duration-200 hover:-translate-y-0.5 hover:border-brand-400 hover:shadow-lg ${isDark ? 'border-slate-800 bg-slate-900' : 'border-slate-200 bg-white'}`}>
      <div className="flex items-start gap-3">
        <OrganisationLogo name={organisation.organisationName} logo={organisation.organisationLogo} sizeClasses="h-12 w-12" />
        <div className="min-w-0 flex-1">
          <h2 className={`truncate text-base font-bold ${isDark ? 'text-white' : 'text-slate-900'}`}>{organisation.organisationName}</h2>
          <span className={`mt-1 inline-block rounded-full px-2 py-1 text-[10px] font-semibold uppercase tracking-[0.12em] ${isDark ? 'bg-brand-500/15 text-brand-300' : 'bg-brand-50 text-brand-700'}`}>
            {organisation.type}
          </span>
        </div>
      </div>
      <p className={`mt-3 line-clamp-2 text-sm leading-5 ${isDark ? 'text-slate-300' : 'text-slate-600'}`}>
        {organisation.organisationDescription || 'No description available.'}
      </p>
      <div className={`mt-4 flex items-center justify-between text-xs ${isDark ? 'text-slate-400' : 'text-slate-500'}`}>
        <span>{organisation.membersCount} members</span>
        <span>★ {organisation.averageRating.toFixed(1)} ({organisation.ratingsCount})</span>
      </div>
      {organisation.isWaitingForMfa && <RoleMfaReminder isDark={isDark} className="mt-4" />}
      <button
        type="button"
        onClick={() => navigate(`/organisations/${organisation.id}`)}
        className="mt-4 w-full rounded-2xl voyra-gradient px-4 py-3 text-sm font-semibold text-white transition hover:brightness-110"
      >
        View
      </button>
    </article>
  );
}