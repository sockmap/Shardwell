using System.Globalization;
using Shardwell.Core;
using Shardwell.Core.Engine;
using Shardwell.CrashHost;

var operation = args[0];
var repositoryPath = args[1];
var password = args[2];
var stopAt = int.Parse(args[3], CultureInfo.InvariantCulture);
using var repository = Repository.Open(repositoryPath, password, new PausingObserver(stopAt));
switch (operation)
{
    case "backup":
        Backup.Run(repository, new BackupRequest { Sources = [args[4]] });
        break;
    case "prune":
        Prune.Run(repository, wasteLimit: 0);
        break;
    case "password":
        repository.ChangePassword(password, args[4]);
        break;
    case "reindex":
        Prune.RebuildIndex(repository);
        break;
    default:
        return 2;
}

Console.Out.WriteLine("completed");
return 0;
