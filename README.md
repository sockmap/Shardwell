<img src="ui/public/logo.svg" width="72" alt="">

# Shardwell

**Backups that prove themselves.** Shardwell stores encrypted, deduplicated snapshots of local folders and can check and restore every one of them.

> Shardwell has had no independent security audit. Do not make it the only copy of data you cannot lose.

- Content-defined chunks, so an insertion in a large file stores only the changed part
- AES-256-GCM encryption, with a random data key protected by your password
- Brotli compression
- Restore of whole snapshots or single paths, without replacing existing files unless you ask
- `verify` names the files that damage affects
- Keep rules and a prune that can be killed at any point
- A local web page for browsing snapshots, restoring and checking
- No third-party .NET packages in the program

## Build

You need the .NET 8 SDK and Node.js 22 or newer on Windows. Build the page first, it becomes part of the program.

```
npm --prefix ui ci
npm --prefix ui run build
dotnet publish src/Shardwell.Cli -c Release -o publish
```

## Use

```
set SHARDWELL_REPO=D:\Vault
publish\shardwell init
publish\shardwell backup C:\Projects --exclude node_modules --tag daily
publish\shardwell snapshots
publish\shardwell ls latest Projects
publish\shardwell restore latest --path Projects/notes --to C:\Restored
publish\shardwell verify
publish\shardwell forget --keep-daily 7 --keep-weekly 4 --prune
publish\shardwell ui
```

The password comes from `--password-file`, then `SHARDWELL_PASSWORD`, then a prompt. `shardwell help` lists every option and exit code, and `--json` gives machine readable output.

`ui` listens on 127.0.0.1 only and prints an address with a new random token for each run. Requests without the token, or from another host name or origin, are refused.

Real output for 204 generated files, then the same folder after 14 bytes were inserted near the start of one 128 MiB file and another 128 MiB file was copied:

```
Snapshot c2e954e7677f saved
  204 files, 3 folders, 522.51 MiB
  0 unchanged files not read again, 513.75 MiB added to the repository

Snapshot 3ccb64511fef saved
  205 files, 3 folders, 650.51 MiB
  203 unchanged files not read again, 1.04 MiB added to the repository
```

On that data the first backup took 4.0 s, a full `verify` 0.6 s and a full restore 1.5 s. This was a single run on a shared 24-core machine with files already in the system cache, so expect slower results from a cold disk.

## Test

```
dotnet test -c Release
npm --prefix ui run lint
npm --prefix ui run e2e
```

The last command drives the published program in Microsoft Edge.

The .NET suite takes about two minutes and uses only generated folders under the temp directory. It includes:

- byte-exact round trips with empty, large (210 MiB), Unicode and 1,400 character paths
- every single bit of a config, data pack, folder pack, index and snapshot flipped and detected
- a child process killed at every storage step of backup, prune, reindex and password change, followed by a full verify and restore
- the real program killed during backup and prune
- forged snapshots with traversal names and unsafe links
- a second reader written from [the format description](docs/FORMAT.md)

## Threat model

**Protected.** Someone who gets the repository, for example on a lost drive or a file server, cannot read contents, names, times, tags or folder paths without the password. Changed, swapped, renamed or shortened objects are detected when read.

**Visible without the password.** Number, size and time of repository files, key settings and chunk sizes. Compression happens before encryption, so sizes hint at how compressible the data is. Chunk boundaries depend on a secret key, which makes recognising known files by size harder but not impossible.

**Not protected.**

- A weak password. PBKDF2 with 600,000 rounds slows guessing but is not memory-hard.
- Deletion, or replacing the repository with an older copy of itself. Shardwell cannot tell that newer snapshots are gone.
- A computer that is already compromised. Malware can read the files, the password and the keys in memory.
- Another program changing the restore folder during a restore, for example swapping a folder for a link.
- Old copies of `config.json` after a password change. They still open with the old password, and the data key stays the same.

There is no password recovery.

## Limits

- Tested on Windows 11 and NTFS only.
- Access rules, alternate data streams, hard links and sparse files are not preserved.
- There is no volume snapshot. Files locked by other programs are skipped, and files that change while being read are reported. Both give exit code 3.
- Files with the same size and time as in the last snapshot are not read again. Use `--rescan` if a program changes files without changing their time.
- Links are never followed. Links with absolute targets, or that lead outside the restore folder, are reported and not restored. Creating links needs a Windows privilege that the test machine did not have, so successful link creation is untested.
- Killed processes are tested, power loss is not.
- The repository must be a local folder. Locking on network shares is untested.
- The index is held in memory.
- The web page cannot start backups, forget or prune. It shows a whole folder at once, so folders with many thousands of files are slow to draw.
