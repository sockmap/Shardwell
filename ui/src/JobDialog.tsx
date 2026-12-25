import { CheckCircleIcon, WarningIcon } from "@phosphor-icons/react";
import { useEffect, useRef, useState, type FormEvent } from "react";
import { formatCount, formatSize, type Job, type JobResult, type Send } from "./api";
import { Button } from "./Button";

interface JobDialogProps {
  kind: Job["kind"];
  send: Send;
  snapshot: string;
  paths: string[];
  onClose: () => void;
}

export function JobDialog({ kind, send, snapshot, paths, onClose }: JobDialogProps) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [job, setJob] = useState<Job | null>(null);
  const [error, setError] = useState<string | null>(null);
  const running = job?.state === "running";

  useEffect(() => dialog.current?.showModal(), []);

  useEffect(() => {
    if (job?.state !== "running") {
      return;
    }
    const timer = setTimeout(() => {
      send<Job>("GET", `/jobs/${job.id}`).then(setJob, (reason: Error) => {
        setJob(null);
        setError(reason.message);
      });
    }, 250);
    return () => clearTimeout(timer);
  }, [job, send]);

  function start(path: string, body: unknown) {
    setError(null);
    send<Job>("POST", path, body).then(setJob, (reason: Error) => setError(reason.message));
  }

  function stop() {
    if (job) {
      send<Job>("DELETE", `/jobs/${job.id}`).catch((reason: Error) => setError(reason.message));
    }
  }

  return (
    <dialog
      ref={dialog}
      onClose={onClose}
      onCancel={(event) => running && event.preventDefault()}
      aria-labelledby="job-title"
      className="m-auto w-[min(34rem,calc(100vw-1.5rem))] border border-brass bg-plate p-6 text-ink backdrop:bg-black/75"
    >
      <h2 id="job-title" className="mb-4 text-3xl">
        {kind === "restore" ? "Restore files" : "Check repository"}
      </h2>
      {(error ?? job?.error) && (
        <p role="alert" className="mb-4 text-alarm">
          {error ?? job?.error}
        </p>
      )}
      {job?.state === "cancelled" && <p className="mb-4">Stopped before it finished.</p>}
      {running && (
        <div role="status">
          <p className="mb-4 break-all">
            {formatSize(job.bytes)} so far. {job.current}
          </p>
          <Button onClick={stop}>Stop</Button>
        </div>
      )}
      {job?.state === "done" && job.result && <Summary kind={kind} result={job.result} />}
      {!job && kind === "restore" && (
        <RestoreForm count={paths.length} onSubmit={(destination, overwrite) => start("/restores", { snapshot, paths, destination, overwrite })} />
      )}
      {!job && kind === "verify" && (
        <div className="flex flex-wrap gap-3">
          <Button strong onClick={() => start("/verifications", { quick: false })}>
            Read all data
          </Button>
          <Button onClick={() => start("/verifications", { quick: true })}>Structure only</Button>
        </div>
      )}
      {!running && (
        <Button className="mt-4" onClick={() => dialog.current?.close()}>
          Close
        </Button>
      )}
    </dialog>
  );
}

function RestoreForm({ count, onSubmit }: { count: number; onSubmit: (destination: string, overwrite: boolean) => void }) {
  const [destination, setDestination] = useState("");
  const [overwrite, setOverwrite] = useState(false);

  function submit(event: FormEvent) {
    event.preventDefault();
    onSubmit(destination.trim(), overwrite);
  }

  return (
    <form onSubmit={submit} className="space-y-4">
      <label className="block">
        Folder to restore into
        <input
          required
          value={destination}
          onChange={(event) => setDestination(event.target.value)}
          placeholder="C:\Restored"
          spellCheck={false}
          className="mt-1 h-11 w-full border border-dim bg-vault px-3 placeholder:text-dim"
        />
      </label>
      <label className="flex items-center gap-3">
        <input type="checkbox" checked={overwrite} onChange={(event) => setOverwrite(event.target.checked)} />
        Replace files that already exist
      </label>
      <Button strong type="submit">
        Restore {count === 0 ? "everything" : formatCount(count, "item")}
      </Button>
    </form>
  );
}

function Summary({ kind, result }: { kind: Job["kind"]; result: JobResult }) {
  const notes = [
    ...(result.keptExisting ?? []).map((path) => ({ title: path, detail: "kept the existing file" })),
    ...(result.issues ?? []).map((issue) => ({ title: issue.path, detail: issue.reason })),
    ...(result.problems ?? []).map((problem) => ({ title: problem.item, detail: problem.reason })),
    ...(result.affectedPaths ?? []).map((item) => ({ title: item.path, detail: `affected in snapshot ${item.snapshot.slice(0, 8)}` })),
  ];
  const Symbol = notes.length === 0 ? CheckCircleIcon : WarningIcon;
  const verified = notes.length === 0 ? "No damage found" : "Damage found";
  return (
    <div>
      <p role="status" className="flex items-center gap-2 text-lg">
        <Symbol weight="duotone" size={28} className={notes.length === 0 ? "text-brass" : "text-alarm"} />
        {kind === "restore" ? `Restored ${formatCount(result.files ?? 0, "file")}` : verified}
      </p>
      {notes.length > 0 && (
        <ul className="mt-3 max-h-60 overflow-y-auto border-y border-line text-sm" tabIndex={0} aria-label="Details">
          {notes.map((note) => (
            <li key={note.title + note.detail} className="py-1.5 break-all">
              {note.title} <span className="text-dim">{note.detail}</span>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
