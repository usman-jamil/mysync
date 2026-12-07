export interface BreadcrumbsProps {
  /** The open folder, `/`-separated; empty for the root. */
  folder: string;
  rootLabel: string;
  /** The link to a folder (`#/docs`). */
  href: (folder: string) => string;
}

/** Where you are in a folder tree: the root, then each folder, the last one current. */
export function Breadcrumbs({ folder, rootLabel, href }: BreadcrumbsProps) {
  const segments = folder === '' ? [] : folder.split('/');
  const crumbs = [{ label: rootLabel, path: '' }, ...segments.map((label, i) => ({ label, path: segments.slice(0, i + 1).join('/') }))];

  return (
    <nav className="breadcrumbs" aria-label="Folder">
      <ol>
        {crumbs.map((crumb, i) => {
          const current = i === crumbs.length - 1;
          return (
            <li key={crumb.path}>
              {current ? <span aria-current="page">{crumb.label}</span> : <a href={href(crumb.path)}>{crumb.label}</a>}
            </li>
          );
        })}
      </ol>
    </nav>
  );
}
