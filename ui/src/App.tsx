import { ArrowLineDownIcon, KeyIcon, ShieldCheckIcon, VaultIcon } from "@phosphor-icons/react";
import { useCallback, useMemo, useState, type ReactNode } from "react";
import { createSend, formatCount, formatDate, formatSize, formatTime, useLoad, type Job, type RepositoryInfo, type Send, type Snapshot } from "./api";
import { Button } from "./Button";
import { Dial } from "./Dial";
import { Files } from "./Files";
import { JobDialog } from "./JobDialog";

export function App({ token }: { token: string | null }) {
  const send = useMemo(() => (token ? createSend(token) : null), [token]);
  return (
    <div className="mx-auto max-w-7xl px-4 pb-10">
      <div className="flex items-center gap-3 py-4">
        <img src="/logo.svg" alt="" className="size-12" />
        <h1 className="text-3xl tracking-wide">Shardwell</h1>
      </div>
      <div className="engraved pt-6">
        {send ? (
          <Loader send={send} />
        ) : (
          <Message icon={<KeyIcon weight="duotone" size={44} />} title="This page needs its key">
            Open the full address that “shardwell ui” printed, including the part after the # sign.
          </Message>
        )}
      </div>
    </div>
  );
}

function Message({ icon, title, children }: { icon: ReactNode; title: string; children: ReactNode }) {
  return (
    <main className="max-w-xl space-y-3 py-8 text-brass">
      {icon}
      <h2 className="text-2xl">{title}</h2>
      <div className="space-y-3 text-ink">{children}</div>
    </main>
  );
}

function Loader({ send }: { send: Send }) {
  const load = useCallback(() => Promise.all([send<RepositoryInfo>("GET", "/repository"), send<Snapshot[]>("GET", "/snapshots")]), [send]);
  const [{ data, error }, retry] = useLoad(load);
  if (error) {
    return (
      <Message icon={<VaultIcon weight="duotone" size={44} />} title="The repository did not open">
        <p role="alert">{error}</p>
        <Button onClick={retry}>Try again</Button>
      </Message>
    );
  }
  if (!data) {
    return (
      <p role="status" className="py-8 text-dim">
        Opening repository
      </p>
    );
  }
  const [repository, [newest, ...older]] = data;
  if (!newest) {
    return (
      <Message icon={<VaultIcon weight="duotone" size={44} />} title="No snapshots yet">
        <p>Run “shardwell backup” with a folder to store the first one.</p>
        <Button onClick={retry}>Look again</Button>
      </Message>
    );
  }
  return <Workspace send={send} repository={repository} snapshots={[newest, ...older]} />;
}

function Workspace({ send, repository, snapshots }: { send: Send; repository: RepositoryInfo; snapshots: [Snapshot, ...Snapshot[]] }) {
  const [selected, setSelected] = useState<Snapshot>(snapshots[0]);
  const [path, setPath] = useState("");
  const [chosen, setChosen] = useState<ReadonlySet<string>>(new Set());
  const [dialog, setDialog] = useState<Job["kind"] | null>(null);

  function select(snapshot: Snapshot) {
    setSelected(snapshot);
    setPath("");
    setChosen(new Set());
  }

  function toggle(item: string) {
    const next = new Set([...chosen].filter((other) => other !== item && !other.startsWith(`${item}/`)));
    setChosen(chosen.has(item) ? next : next.add(item));
  }

  return (
    <div className="grid gap-8 lg:grid-cols-[20rem_1fr] lg:gap-12">
      <aside aria-label="Snapshots" className="min-w-0">
        <Dial snapshots={snapshots} selected={selected} onSelect={select} />
        <ol className="mt-4 max-h-72 overflow-y-auto border-y border-line">
          {snapshots.map((snapshot) => (
            <li key={snapshot.id}>
              <button
                type="button"
                aria-current={snapshot === selected}
                onClick={() => select(snapshot)}
                className="flex w-full justify-between gap-3 border-b border-line/60 px-3 py-2 text-left -outline-offset-2 hover:bg-recess aria-[current=true]:bg-recess aria-[current=true]:text-gilt"
              >
                <span>
                  {formatDate(snapshot.created)} {formatTime(snapshot.created)}
                  <span className="block text-sm text-dim">{snapshot.tags.join(", ") || snapshot.id.slice(0, 8)}</span>
                </span>
                <span className="text-right">
                  {formatSize(snapshot.totals.bytes)}
                  <span className="block text-sm text-dim">+{formatSize(snapshot.totals.addedBytes)}</span>
                </span>
              </button>
            </li>
          ))}
        </ol>
      </aside>
      <main className="min-w-0 space-y-5">
        <div>
          <h2 className="text-4xl">{formatCount(selected.totals.files, "file")}</h2>
          <p className="mt-2 break-all text-dim">
            {selected.sources.join(", ")} on {selected.host}
          </p>
          <p className="text-dim">
            {repository.name} protects {formatSize(repository.statistics.logicalBytes)} in {formatSize(repository.statistics.storedBytes)}
          </p>
        </div>
        <div className="flex flex-wrap gap-3">
          <Button strong onClick={() => setDialog("restore")} className="flex items-center gap-2">
            <ArrowLineDownIcon weight="duotone" size={20} /> Restore {chosen.size > 0 ? formatCount(chosen.size, "item") : "everything"}
          </Button>
          <Button onClick={() => setDialog("verify")} className="flex items-center gap-2">
            <ShieldCheckIcon weight="duotone" size={20} /> Check repository
          </Button>
        </div>
        {selected.issues.length > 0 && (
          <ul aria-label="Skipped during this backup" className="max-h-40 overflow-y-auto border border-alarm/60 p-3 text-sm">
            {selected.issues.map((issue) => (
              <li key={issue.path + issue.reason} className="break-all">
                {issue.path}: {issue.reason}
              </li>
            ))}
          </ul>
        )}
        <Files send={send} snapshot={selected.id} path={path} chosen={chosen} onOpen={setPath} onToggle={toggle} />
      </main>
      {dialog && <JobDialog kind={dialog} send={send} snapshot={selected.id} paths={[...chosen]} onClose={() => setDialog(null)} />}
    </div>
  );
}
