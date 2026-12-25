namespace Shardwell.Cli;

internal static class HelpText
{
    public const string Text = """
        Shardwell - backups that prove themselves

        Usage: shardwell <command> --repo <folder> [options]

        Commands
          init                       create an encrypted repository in a new folder
          backup <folder>...         store a snapshot of one or more folders
          snapshots                  list snapshots
          ls <snapshot> [path]       list a folder inside a snapshot
          restore <snapshot>         restore a snapshot, or parts of it
          verify                     check the repository and everything in it
          forget [snapshot]...       remove snapshots by id or by keep rules
          prune                      delete data that no snapshot needs
          reindex                    rebuild the index from the packs
          stats                      show sizes and deduplication
          password                   change the repository password
          ui                         browse and restore in a local web page
          version                    print the version

        Common options
          --repo <folder>            repository folder, or set SHARDWELL_REPO
          --password-file <file>     read the password from the first line of a file
          --json                     print machine readable results

        backup
          --exclude <pattern>        skip matching names, or paths if the pattern has a slash
          --tag <text>               label the snapshot, can be repeated
          --rescan                   read every file, even if size and time are unchanged

        restore
          --to <folder>              where to restore, required
          --path <path>              restore only this file or folder, can be repeated
          --overwrite                replace files that already exist

        verify
          --quick                    check structure only, do not read all file data

        forget
          --keep-last, --keep-hourly, --keep-daily, --keep-weekly, --keep-monthly, --keep-yearly <n>
          --keep-tag <text>          always keep snapshots with this tag
          --dry-run                  show what would happen
          --prune                    prune after removing snapshots

        prune
          --dry-run                  show what would happen
          --max-waste <percent>      rewrite packs with more unused data than this, default 10

        init
          --iterations <n>           PBKDF2 iterations, default 600000

        password
          --new-password-file <file> read the new password from a file

        ui
          --port <n>                 port on 127.0.0.1, default 41800

        The password is read from --password-file, then SHARDWELL_PASSWORD, then a prompt.
        Exit codes: 0 done, 1 failed, 2 usage, 3 finished with skipped items,
        4 wrong password, 5 repository in use, 6 damage found, 130 interrupted.
        """;
}
