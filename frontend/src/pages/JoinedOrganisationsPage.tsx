import { useEffect, useState } from 'react';
import { useNavigate, useOutletContext } from 'react-router-dom';
import { getJoinedOrganisations } from '../api/organisations';
import { Pagination } from '../components/Pagination';
import RoleMfaReminder from '../features/organisations/RoleMfaReminder';
import { useClientPagedList } from '../hooks/useClientPagedList';
import { formatDate } from '../lib/format';
import { getErrorMessage } from '../lib/http';
import type { LayoutOutletContext } from '../layouts/MainLayout';
import type { JoinedOrganisation } from '../types/organisation';

export default function JoinedOrganisationsPage() {
  const { theme } = useOutletContext<LayoutOutletContext>();
  const isDark = theme === 'dark';
  const navigate = useNavigate();
  const [organisations, setOrganisations] = useState<JoinedOrganisation[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  // Owners belong on My Organisations, not in the joined list.
  const memberOrganisations = organisations.filter((organisation) => organisation.myRole !== 'Owner');
  const paged = useClientPagedList(memberOrganisations, 10);
  useEffect(() => { getJoinedOrganisations().then(setOrganisations).catch((requestError: unknown) => setError(getErrorMessage(requestError, 'Failed to load joined organisations.'))).finally(() => setIsLoading(false)); }, []);

  return <section className="space-y-4" aria-label="Joined organisations page"><div className={`rounded-2xl border p-5 ${isDark ? 'border-slate-800 bg-slate-900' : 'border-slate-200 bg-white'}`}><h1 className={`text-2xl font-black ${isDark ? 'text-white' : 'text-slate-900'}`}>Joined Organisations</h1></div>{isLoading && <p className="text-sm">Loading organisations...</p>}{error && <p className="rounded-2xl border border-rose-200 bg-rose-50 p-4 text-sm text-rose-700">{error}</p>}{!isLoading && !error && memberOrganisations.length === 0 && <p className={`rounded-2xl border p-4 text-sm ${isDark ? 'border-slate-800 bg-slate-900 text-slate-300' : 'border-slate-200 bg-white text-slate-600'}`}>No joined organisations.</p>}<div className="space-y-3">{paged.items.map((organisation) => <div key={organisation.organisationId} className="space-y-2"><button type="button" onClick={() => navigate(`/organisations/${organisation.organisationId}`)} className={`w-full rounded-2xl border p-4 text-left shadow-sm transition hover:-translate-y-0.5 hover:border-brand-400 hover:shadow-md ${isDark ? 'border-slate-800 bg-slate-900' : 'border-slate-200 bg-white'}`}><div className="flex items-center justify-between gap-3"><h2 className={`font-bold ${isDark ? 'text-white' : 'text-slate-900'}`}>{organisation.organisationName}</h2><span className="rounded-full bg-brand-50 px-2 py-1 text-[10px] font-semibold text-brand-700">{organisation.myRole}</span></div><p className={`mt-3 text-sm ${isDark ? 'text-slate-300' : 'text-slate-600'}`}>{organisation.memberCount} members | {organisation.paymentStatus}</p>{organisation.suspendedUntil && <p className={`mt-2 text-sm font-medium ${isDark ? 'text-brand-300' : 'text-brand-700'}`}>Suspended until it gets a new owner, by {formatDate(organisation.suspendedUntil)} at the latest</p>}</button>{organisation.isWaitingForMfa && <RoleMfaReminder isDark={isDark} />}</div>)}</div><Pagination isDark={isDark} page={paged.page} totalPages={paged.totalPages} totalCount={paged.totalCount} onPageChange={paged.setPage} /></section>;
}