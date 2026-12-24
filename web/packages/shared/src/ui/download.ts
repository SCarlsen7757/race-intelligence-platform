const KEEP_MS = 10_000;

/** Gives the browser a file to save. */
export function download(name: string, type: string, text: string): void {
  const url = URL.createObjectURL(new Blob([text], { type }));
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  link.click();
  // Not at once, because some browsers have not read it yet.
  setTimeout(() => URL.revokeObjectURL(url), KEEP_MS);
}
