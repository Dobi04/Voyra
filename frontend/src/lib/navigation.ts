/** Leaves the application. A function of its own, because tests cannot replace window.location. */
export function openExternalPage(url: string) {
  window.location.assign(url);
}
