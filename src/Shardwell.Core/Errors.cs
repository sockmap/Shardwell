namespace Shardwell.Core;

public class ShardwellException : Exception
{
    public ShardwellException(string message)
        : base(message)
    {
    }

    public ShardwellException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

public sealed class WrongPasswordException : ShardwellException
{
    public WrongPasswordException()
        : base("The password does not unlock this repository.")
    {
    }
}

public sealed class RepositoryLockedException : ShardwellException
{
    public RepositoryLockedException(Exception inner)
        : base("Another Shardwell process is using this repository. Try again when it has finished.", inner)
    {
    }
}

public sealed class DamagedObjectException : ShardwellException
{
    public DamagedObjectException(string objectName, string reason)
        : base($"{objectName}: {reason}")
    {
        ObjectName = objectName;
        Reason = reason;
    }

    public DamagedObjectException(string objectName, string reason, Exception inner)
        : base($"{objectName}: {reason}", inner)
    {
        ObjectName = objectName;
        Reason = reason;
    }

    public string ObjectName { get; }

    public string Reason { get; }
}
