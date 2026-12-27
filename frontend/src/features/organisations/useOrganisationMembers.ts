import { useCallback, useEffect } from 'react';
import { getOrganisationMembers } from '../../api/organisations';
import { usePagedQuery } from '../../hooks/usePagedQuery';

const noFilters = {};
const pageSize = 10;

export function useOrganisationMembers(organisationId: number) {
  const loader = useCallback((_: typeof noFilters, page: number, size: number) => getOrganisationMembers(organisationId, page, size), [organisationId]);
  const query = usePagedQuery(noFilters, pageSize, loader);
  const { page, totalPages, setPage } = query;

  // Removing the only member on the last page leaves that page empty.
  useEffect(() => {
    if (totalPages > 0 && page > totalPages) setPage(totalPages);
  }, [page, totalPages, setPage]);

  return query;
}
