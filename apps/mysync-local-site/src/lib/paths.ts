// The open folder lives in the location hash (`#/docs/sub`), as on the publication page, so Back
// and Forward move between folders. Segments are percent-encoded: a name can hold `#`, `?` or `%`.

export function folderHash(folder: string): string {
  return folder === '' ? '#/' : `#/${folder.split('/').map(encodeURIComponent).join('/')}`;
}

export function folderFromHash(hash: string): string {
  const path = hash.replace(/^#\/?/, '');
  if (path === '') return '';
  try {
    return path
      .split('/')
      .filter((segment) => segment !== '')
      .map(decodeURIComponent)
      .join('/');
  } catch {
    return '';
  }
}
