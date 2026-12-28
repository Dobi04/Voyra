import type { Successor } from './SuccessorChoice';

export type SuccessorChoices = Record<number, Successor | null>;

const key = 'accountDeletionChoices';

/** Kept while the user confirms with Google, because the browser leaves the page. Only for this tab. */
export function saveChoices(choices: SuccessorChoices) {
  sessionStorage.setItem(key, JSON.stringify(choices));
}

export function readChoices(): SuccessorChoices {
  try {
    return JSON.parse(sessionStorage.getItem(key) ?? '{}') as SuccessorChoices;
  } catch {
    return {};
  }
}

export function clearChoices() {
  sessionStorage.removeItem(key);
}
