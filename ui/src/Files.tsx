import { FileIcon, FolderIcon, LinkIcon } from "@phosphor-icons/react";
import { useCallback } from "react";
import { formatDate, formatSize, useLoad, type Entry, type Send } from "./api";
import { Button } from "./Button";

const icons = { file: FileIcon, directory: FolderIcon, link: LinkIcon };

interface FilesProps {
  send: Send;
  snapshot: string;
  path: string;
  chosen: ReadonlySet<string>;
  onOpen: (path: string) => void;
  onToggle: (path: string) => void;
}

export function Files({ send, snapshot, path, chosen, onOpen, onToggle }: FilesProps) {
  const [{ data, error }, retry] = useLoad(
    useCallback(() => send<Entry[]>("GET", `/snapshots/${snapshot}/entries?path=${encodeURIComponent(path)}`), [send, snapshot, path]),
  );
  const parts = path.split("/").filter(Boolean);
  return (
    <section aria-label="Files in this snapshot">
      <nav aria-label="Folder" className="flex flex-wrap gap-2 border-b border-line pb-3">
        {["All folders", ...parts].map((name, index) => (
          <button
            key={`${index}${name}`}
            type="button"
            aria-current={index === parts.length ? "page" : undefined}
            onClick={() => onOpen(parts.slice(0, index).join("/"))}
            className="break-all text-brass hover:text-gilt aria-[current=page]:text-ink"
          >
            {name}
            {index < parts.length && " /"}
          </button>
        ))}
      </nav>
      {error && (
        <div role="alert" className="space-y-3 py-6">
          <p className="text-alarm">{error}</p>
          <Button onClick={retry}>Try again</Button>
        </div>
      )}
      {!data && !error && (
        <p role="status" className="py-6 text-dim">
          Opening folder
        </p>
      )}
      {data?.length === 0 && <p className="py-6 text-dim">This folder was empty when the snapshot was taken.</p>}
      <ul>
        {data?.map((entry) => (
          <Row key={entry.name} entry={entry} path={path ? `${path}/${entry.name}` : entry.name} chosen={chosen} onOpen={onOpen} onToggle={onToggle} />
        ))}
      </ul>
    </section>
  );
}

type RowProps = Pick<FilesProps, "path" | "chosen" | "onOpen" | "onToggle"> & { entry: Entry };

function Row({ entry, path, chosen, onOpen, onToggle }: RowProps) {
  const Symbol = icons[entry.kind];
  const covered = [...chosen].some((item) => path.startsWith(`${item}/`));
  return (
    <li className="flex items-center gap-3 border-b border-line/60 px-2 hover:bg-recess">
      <input type="checkbox" checked={covered || chosen.has(path)} disabled={covered} onChange={() => onToggle(path)} aria-label={`Select ${entry.name}`} />
      <Symbol weight="duotone" size={22} className="shrink-0 text-brass" />
      {entry.kind === "directory" ? (
        <button type="button" onClick={() => onOpen(path)} className="min-w-0 flex-1 truncate py-3 text-left font-semibold hover:text-gilt">
          {entry.name}
        </button>
      ) : (
        <span className="min-w-0 flex-1 truncate py-3" title={entry.name}>
          {entry.name}
        </span>
      )}
      {entry.kind === "file" && <span className="tabular-nums">{formatSize(entry.size)}</span>}
      <span className="hidden w-28 text-right text-dim sm:block">{formatDate(entry.modified)}</span>
    </li>
  );
}
