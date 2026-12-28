import { apiClient } from './client';
import type { OwnershipOffer } from '../types/organisation';

const baseUrl = '/api/Organisation/offers';

export async function getOwnershipOffers(): Promise<OwnershipOffer[]> {
  return (await apiClient.get<OwnershipOffer[]>(baseUrl)).data;
}

export async function acceptOwnershipOffer(id: number): Promise<void> {
  await apiClient.post(`${baseUrl}/${id}/accept`);
}

export async function declineOwnershipOffer(id: number): Promise<void> {
  await apiClient.post(`${baseUrl}/${id}/decline`);
}

/** For the owner who made the offer. */
export async function withdrawOwnershipOffer(id: number): Promise<void> {
  await apiClient.post(`${baseUrl}/${id}/withdraw`);
}
