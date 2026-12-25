namespace Shardwell.Cli;

internal static class ExitCodes
{
    public const int Success = 0;
    public const int Failure = 1;
    public const int Usage = 2;
    public const int Incomplete = 3;
    public const int WrongPassword = 4;
    public const int Locked = 5;
    public const int Damaged = 6;
    public const int Interrupted = 130;
}
