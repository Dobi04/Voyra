import { useEffect, useState } from 'react';
import { useNavigate, useOutletContext } from 'react-router-dom';
import { getOwnedOrganisations } from '../api/organisations';
import { Pagination } from '../components/Pagination';
import { useClientPagedList } from '../hooks/useClientPagedList';
import { getErrorMessage } from '../lib/http';
import type { LayoutOutletContext } from '../layouts/MainLayout';
import type { OrganisationSummary } from '../types/organisation';
import OwnerMfaReminder from '../features/organisations/OwnerMfaReminder';
import OwnershipOffers from '../features/organisations/OwnershipOffers';
import CreateOrganisationModal from '../features/organisations/CreateOrganisationModal';

export default function MyOrganisationsPage() {
  const { theme } = useOutletContext<LayoutOutletContext>();
  const isDark = theme === 'dark';
  const navigate = useNavigate();
  const [organisations, setOrganisations] = useState<OrganisationSummary[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [isCreateOpen, setIsCreateOpen] = useState(false);
  const paged = useClientPagedList(organisations, 10);
  useEffect(() => { getOwnedOrganisations().then(setOrganisations).catch((requestError: unknown) => setError(getErrorMessage(requestError, 'Failed to load your organisations.'))).finally(() => setIsLoading(false)); }, []);

  const reload = async () => {
    setIsLoading(true);
    setError(null);
    try {
      setOrganisations(await getOwnedOrganisations());
    } catch (requestError: unknown) {
      setError(getErrorMessage(requestError, 'Failed to load your organisations.'));
    } finally {
      setIsLoading(false);
    }
  };

  return <section className="space-y-4" aria-label="My organisations page"><div className={`flex flex-col gap-4 rounded-2xl border p-5 sm:flex-row sm:items-center sm:justify-between ${isDark ? 'border-slate-800 bg-slate-900' : 'border-slate-200 bg-white'}`}><h1 className={`text-2xl font-black ${isDark ? 'text-white' : 'text-slate-900'}`}>My Organisations</h1><button type="button" onClick={() => setIsCreateOpen(true)} className="rounded-2xl voyra-gradient px-4 py-3 text-sm font-semibold text-white shadow-md shadow-brand-900/20 transition hover:brightness-110">Create organisation</button></div>{organisations.length > 0 && <OwnerMfaReminder isDark={isDark} />}<OwnershipOffers isDark={isDark} onAccepted={reload} />{isLoading && <p className="text-sm">Loading organisations...</p>}{error && <p className="rounded-2xl border border-rose-200 bg-rose-50 p-4 text-sm text-rose-700">{error}</p>}{!isLoading && !error && organisations.length === 0 && <div className={`flex flex-col items-center rounded-2xl border px-5 py-12 text-center text-sm ${isDark ? 'border-slate-800 bg-slate-900 text-slate-300' : 'border-slate-200 bg-white text-slate-600'}`}><p>You do not own any organisations yet.</p><button type="button" onClick={() => setIsCreateOpen(true)} className="mt-4 rounded-2xl voyra-gradient px-4 py-3 text-sm font-semibold text-white transition hover:brightness-110">Create your first organisation</button></div>}<div className="space-y-3">{paged.items.map((organisation) => <button type="button" key={organisation.id} onClick={() => navigate(`/organisations/${organisation.id}`)} className={`w-full rounded-2xl border p-4 text-left shadow-sm transition hover:-translate-y-0.5 hover:border-brand-400 hover:shadow-md ${isDark ? 'border-slate-800 bg-slate-900' : 'border-slate-200 bg-white'}`}><div className="flex items-center justify-between gap-3"><h2 className={`font-bold ${isDark ? 'text-white' : 'text-slate-900'}`}>{organisation.organisationName}</h2><span className="rounded-full bg-brand-50 px-2 py-1 text-[10px] font-semibold text-brand-700">{organisation.visibility}</span></div><p className={`mt-3 text-sm ${isDark ? 'text-slate-300' : 'text-slate-600'}`}>{organisation.membersCount} members | {organisation.type}</p></button>)}</div><Pagination isDark={isDark} page={paged.page} totalPages={paged.totalPages} totalCount={paged.totalCount} onPageChange={paged.setPage} />{isCreateOpen && <CreateOrganisationModal isDark={isDark} onClose={() => setIsCreateOpen(false)} onCreated={() => { setIsCreateOpen(false); void reload(); }} />}</section>;
}