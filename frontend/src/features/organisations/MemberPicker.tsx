import { Pagination } from '../../components/Pagination';
import { getFormClasses } from '../../lib/themeClasses';
import type { OrganisationMember } from '../../types/organisation';
import type { useOrganisationMembers } from './useOrganisationMembers';

type Props = {
  isDark: boolean;
  query: ReturnType<typeof useOrganisationMembers>;
  legend: string;
  selectedId: number | null;
  onSelect: (member: OrganisationMember) => void;
};

/** One member of an organisation, without its owner. */
export default function MemberPicker({ isDark, query, legend, selectedId, onSelect }: Props) {
  const classes = getFormClasses(isDark);
  const candidates = query.items.filter((member) => member.role !== 'Owner');

  return (
    <>
      {query.isLoading && query.items.length === 0 && <p>Loading members...</p>}
      {query.error && <p role="alert" className={classes.error}>{query.error}</p>}
      {candidates.length > 0 && (
        <fieldset>
          <legend className={classes.label}>{legend}</legend>
          <div className="space-y-2">
            {candidates.map((member) => (
              <label key={member.memberId} className={`flex cursor-pointer items-center gap-3 rounded-xl border px-4 py-3 ${isDark ? 'border-slate-700 hover:bg-slate-800' : 'border-slate-200 hover:bg-slate-50'}`}>
                <input type="radio" name="newOwner" checked={selectedId === member.memberId} onChange={() => onSelect(member)} className="h-4 w-4 shrink-0 accent-brand-500" />
                <span className={`min-w-0 font-semibold wrap-anywhere ${classes.title}`}>{member.username}</span>
                <span className={`ml-auto shrink-0 text-xs ${classes.muted}`}>{member.role}</span>
              </label>
            ))}
          </div>
        </fieldset>
      )}
      {query.totalPages > 1 && <Pagination isDark={isDark} page={query.page} totalPages={query.totalPages} totalCount={query.totalCount} onPageChange={query.setPage} />}
    </>
  );
}
