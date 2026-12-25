using Shardwell.Cli;

using var interruption = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArguments) =>
{
    eventArguments.Cancel = true;
    interruption.Cancel();
};
Console.OutputEncoding = System.Text.Encoding.UTF8;
return await CommandLine.RunAsync(args, interruption.Token);
