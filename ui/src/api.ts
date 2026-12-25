import { useCallback, useEffect, useState } from "react";

export interface Issue {
  path: string;
  reason: string;
}

export interface RepositoryInfo {
  name: string;
  statistics: { logicalBytes: number; storedBytes: number };
}

export interface Snapshot {
  id: string;
  created: string;
  host: string;
  sources: string[];
  tags: string[];
  totals: { files: number; bytes: number; addedBytes: number };
  issues: Issue[];
}

export interface Entry {
  name: string;
  kind: "file" | "directory" | "link";
  size: number;
  modified: string;
}

export interface JobResult {
  files?: number;
  keptExisting?: string[];
  issues?: Issue[];
  problems?: { item: string; reason: string }[];
  affectedPaths?: { snapshot: string; path: string }[];
}

export interface Job {
  id: string;
  kind: "restore" | "verify";
  state: "running" | "done" | "failed" | "cancelled";
  bytes: number;
  current: string;
  result: JobResult | null;
  error: string | null;
}

export type Send = <T>(method: string, path: string, body?: unknown) => Promise<T>;

const storageKey = "shardwell-token";

export function takeToken(): string | null {
  const token = new URLSearchParams(location.hash.slice(1)).get("token");
  if (token) {
    sessionStorage.setItem(storageKey, token);
    history.replaceState(null, "", location.pathname);
  }
  return token ?? sessionStorage.getItem(storageKey);
}

export function createSend(token: string): Send {
  return async <T>(method: string, path: string, body?: unknown) => {
    const response = await fetch(`/api${path}`, {
      method,
      headers: { Authorization: `Bearer ${token}`, "Content-Type": "application/json" },
      body: body === undefined ? null : JSON.stringify(body),
    }).catch(() => {
      throw new Error("Shardwell is not answering. Check that 'shardwell ui' is still running.");
    });
    const content = (await response.json().catch(() => ({}))) as T & { error?: string };
    if (!response.ok) {
      throw new Error(content.error ?? `The request failed with status ${response.status}.`);
    }
    return content;
  };
}

export type Loaded<T> = { data?: T; error?: string };

export function useLoad<T>(load: () => Promise<T>): [Loaded<T>, () => void] {
  const [state, setState] = useState<Loaded<T>>({});
  const [attempt, setAttempt] = useState(0);
  useEffect(() => {
    let current = true;
    setState({});
    load().then(
      (data) => current && setState({ data }),
      (reason: Error) => current && setState({ error: reason.message }),
    );
    return () => {
      current = false;
    };
  }, [load, attempt]);
  return [state, useCallback(() => setAttempt((count) => count + 1), [])];
}

export function formatSize(bytes: number): string {
  const units = ["B", "KiB", "MiB", "GiB", "TiB"];
  const unit = bytes < 1024 ? 0 : Math.min(units.length - 1, Math.floor(Math.log2(bytes) / 10));
  return `${(bytes / 1024 ** unit).toLocaleString("en", { maximumFractionDigits: 1 })} ${units[unit]}`;
}

export function formatCount(count: number, noun: string): string {
  return `${count.toLocaleString("en")} ${noun}${count === 1 ? "" : "s"}`;
}

export function formatDate(value: string): string {
  return new Date(value).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" });
}

export function formatTime(value: string): string {
  return new Date(value).toLocaleTimeString("en-GB", { hour: "2-digit", minute: "2-digit" });
}
