/** The hub's viewing socket. It is on the page's own address, and encrypted when the page is. */
export function hubSocketUrl(): string {
  const url = new URL('/live/view', window.location.href);
  url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
  return url.href;
}
