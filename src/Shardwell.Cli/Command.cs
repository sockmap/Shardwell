using Shardwell.Core;

namespace Shardwell.Cli;

internal sealed record CommandContext(Arguments Arguments, CancellationToken Cancellation)
{
    public const string RepositoryVariable = "SHARDWELL_REPO";

    public bool Json => Arguments.Has("--json");

    public string RepositoryPath =>
        Arguments.Value("--repo")
        ?? Environment.GetEnvironmentVariable(RepositoryVariable)
        ?? throw new UsageException($"Name the repository with --repo or {RepositoryVariable}.");

    public string ReadPassword(bool confirm = false) =>
        PasswordSource.Read(Arguments.Value("--password-file"), PasswordSource.VariableName, "Repository password: ", confirm);

    public Repository OpenRepository() => Repository.Open(RepositoryPath, ReadPassword());
}

internal sealed class Command
{
    private readonly Func<CommandContext, Task<int>> execute;
    private readonly HashSet<string> valueOptions;
    private readonly HashSet<string> flagOptions;

    public Command(string name, Func<CommandContext, Task<int>> execute, string[] valueOptions, string[] flagOptions)
    {
        Name = name;
        this.execute = execute;
        this.valueOptions = ["--repo", "--password-file", .. valueOptions];
        this.flagOptions = ["--json", .. flagOptions];
    }

    public Command(string name, Func<CommandContext, int> execute, string[] valueOptions, string[] flagOptions)
        : this(name, context => Task.FromResult(execute(context)), valueOptions, flagOptions)
    {
    }

    public string Name { get; }

    public Task<int> RunAsync(IEnumerable<string> tokens, CancellationToken cancellation) =>
        execute(new CommandContext(Arguments.Parse(tokens, valueOptions, flagOptions), cancellation));
}
