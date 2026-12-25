using Shardwell.Core.Format;
using Shardwell.Core.Paths;

namespace Shardwell.Core.Storage;

internal sealed class ObjectStore
{
    private const string ConfigName = "config.json";
    private const string LockName = "lock";
    private const string StagingFolder = "staging";
    private const string StagingSuffix = ".tmp";

    private readonly IStoreObserver observer;

    public ObjectStore(string root, IStoreObserver? observer = null)
    {
        Root = FolderRules.Normalize(root);
        this.observer = observer ?? SilentObserver.Instance;
    }

    public string Root { get; }

    public bool HasConfig => File.Exists(Resolve(ConfigName));

    public void CreateLayout()
    {
        if (Directory.Exists(Root) && Directory.EnumerateFileSystemEntries(Root).Any())
        {
            throw new ShardwellException($"The folder '{Root}' is not empty. Choose a new or empty folder for the repository.");
        }

        Directory.CreateDirectory(Root);
        foreach (var folder in new[] { StagingFolder, Folder(ObjectKind.Pack), Folder(ObjectKind.Index), Folder(ObjectKind.Snapshot) })
        {
            Directory.CreateDirectory(Resolve(folder));
        }

        File.Create(Resolve(LockName)).Dispose();
    }

    public byte[] ReadConfig()
    {
        try
        {
            using var stream = new FileStream(Resolve(ConfigName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > RepositoryConfig.MaximumFileSize)
            {
                throw new DamagedObjectException(ConfigName, "the file is far larger than a configuration can be");
            }

            var content = new byte[stream.Length];
            stream.ReadExactly(content);
            return content;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ShardwellException($"There is no Shardwell repository at '{Root}'.", exception);
        }
    }

    public void WriteConfig(byte[] content)
    {
        using var staged = Stage($"config-{Guid.NewGuid():N}{StagingSuffix}", ConfigName);
        staged.Write(content);
        staged.Commit(replace: true);
    }

    public StagedObject Create(ObjectKind kind, Id256 id) => Stage(id + StagingSuffix, RelativePath(kind, id));

    public IDisposable AcquireExclusive() => AcquireLock(FileAccess.ReadWrite, FileShare.None);

    public IDisposable AcquireShared() => AcquireLock(FileAccess.Read, FileShare.Read);

    public IReadOnlyList<Id256> List(ObjectKind kind)
    {
        var folder = Resolve(Folder(kind));
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var depth = kind == ObjectKind.Pack ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        return Directory.EnumerateFiles(folder, "*", depth)
            .Select(path => (Path: path, IsObject: Id256.TryParse(Path.GetFileName(path), out var id), Id: id))
            .Where(item => item.IsObject && FolderRules.Normalize(item.Path).Equals(PathOf(kind, item.Id), FolderRules.Comparison))
            .Select(item => item.Id)
            .Order()
            .ToList();
    }

    public FileStream OpenRead(ObjectKind kind, Id256 id)
    {
        try
        {
            return new FileStream(PathOf(kind, id), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.RandomAccess);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new DamagedObjectException($"{kind.Name()} {id}", "the file is missing", exception);
        }
    }

    public long? SizeOf(ObjectKind kind, Id256 id)
    {
        var information = new FileInfo(PathOf(kind, id));
        return information.Exists ? information.Length : null;
    }

    public void Delete(ObjectKind kind, Id256 id)
    {
        var relativePath = RelativePath(kind, id);
        observer.Reached(StoreStep.Deleting, relativePath);
        File.Delete(Resolve(relativePath));
        observer.Reached(StoreStep.Deleted, relativePath);
    }

    public int DeleteStagingLeftovers()
    {
        var folder = Resolve(StagingFolder);
        if (!Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder);
            return 0;
        }

        var leftovers = Directory.GetFiles(folder, "*" + StagingSuffix);
        foreach (var leftover in leftovers)
        {
            File.Delete(leftover);
        }

        return leftovers.Length;
    }

    private static string Folder(ObjectKind kind) => kind switch
    {
        ObjectKind.Pack => "packs",
        ObjectKind.Index => "indexes",
        ObjectKind.Snapshot => "snapshots",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static string RelativePath(ObjectKind kind, Id256 id)
    {
        var name = id.ToString();
        return kind == ObjectKind.Pack ? Path.Combine(Folder(kind), name[..2], name) : Path.Combine(Folder(kind), name);
    }

    private string PathOf(ObjectKind kind, Id256 id) => Resolve(RelativePath(kind, id));

    private string Resolve(string relativePath) => Path.Combine(Root, relativePath);

    private StagedObject Stage(string stagingName, string relativePath) =>
        new(Resolve(Path.Combine(StagingFolder, stagingName)), Resolve(relativePath), relativePath, observer);

    private FileStream AcquireLock(FileAccess access, FileShare share)
    {
        var path = Resolve(LockName);
        try
        {
            return new FileStream(path, File.Exists(path) ? FileMode.Open : FileMode.OpenOrCreate, access, share, 1);
        }
        catch (IOException exception) when (exception is not (FileNotFoundException or DirectoryNotFoundException))
        {
            throw new RepositoryLockedException(exception);
        }
    }
}
