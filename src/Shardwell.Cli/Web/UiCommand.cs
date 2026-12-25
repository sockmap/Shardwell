using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shardwell.Core;

namespace Shardwell.Cli.Web;

internal static class UiCommand
{
    private const int DefaultPort = 41800;
    private const int MaximumBodySize = 1024 * 1024;

    public static async Task<int> RunAsync(CommandContext context)
    {
        context.Arguments.RequirePositionals(0, 0, "no further arguments");
        var port = context.Arguments.Number("--port", DefaultPort, 1024, 65535);
        var pages = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        if (!File.Exists(Path.Combine(pages, "index.html")))
        {
            throw new ShardwellException("The web page is not part of this build. Run 'npm run build' in the ui folder, then build again.");
        }

        using var repository = context.OpenRepository();
        using var jobs = new JobRunner();
        var token = AccessGuard.CreateToken();
        await using var application = Build(repository, jobs, pages, port, token);
        await application.StartAsync(context.Cancellation);
        var address = $"http://127.0.0.1:{port}/#token={token}";
        if (context.Json)
        {
            Terminal.Json(new { address });
        }
        else
        {
            Terminal.Line($"Shardwell is ready at {address}");
            Terminal.Line("The address works until you stop this command with Ctrl+C. Do not share it.");
        }

        await application.WaitForShutdownAsync(context.Cancellation);
        return ExitCodes.Success;
    }

    internal static WebApplication Build(Repository repository, JobRunner jobs, string pages, int port, string token)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, port);
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = MaximumBodySize;
        });
        builder.Logging.ClearProviders();
        builder.Services.AddRoutingCore();
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
        var application = builder.Build();
        var guard = new AccessGuard(port, token);
        application.Use(next => http => guard.InvokeAsync(http, next));
        var files = new PhysicalFileProvider(pages);
        application.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        application.UseStaticFiles(new StaticFileOptions { FileProvider = files });
        application.UseRouting();
        Endpoints.Map(application, repository, jobs);
        return application;
    }
}
