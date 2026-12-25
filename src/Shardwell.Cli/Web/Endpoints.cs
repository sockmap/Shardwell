using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Shardwell.Core;
using Shardwell.Core.Engine;

namespace Shardwell.Cli.Web;

internal static class Endpoints
{
    public static void Map(IEndpointRouteBuilder routes, Repository repository, JobRunner jobs)
    {
        var api = routes.MapGroup("/api").AddEndpointFilter(TranslateErrorsAsync);
        api.MapGet("/repository", () => Describe(repository));
        api.MapGet("/snapshots", () => ListSnapshots(repository));
        api.MapGet("/snapshots/{id}/entries", (string id, string? path) => ListEntries(repository, id, path ?? ""));
        api.MapPost("/restores", (RestoreBody body) => Results.Accepted(value: StartRestore(repository, jobs, body)));
        api.MapPost("/verifications", (VerifyBody body) => Results.Accepted(value: StartVerify(repository, jobs, body)));
        api.MapGet("/jobs/{id}", (string id) => jobs.Find(id) is { } job ? Results.Ok(job) : Results.NotFound(new ErrorBody("There is no such job.")));
        api.MapDelete("/jobs/{id}", (string id) => jobs.Cancel(id) is { } job ? Results.Ok(job) : Results.NotFound(new ErrorBody("There is no such job.")));
        api.MapFallback("{**path}", () => Results.NotFound(new ErrorBody("There is no such address.")));
    }

    private static async ValueTask<object?> TranslateErrorsAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (RepositoryLockedException exception)
        {
            return Results.Json(new ErrorBody(exception.Message), statusCode: StatusCodes.Status409Conflict);
        }
        catch (DamagedObjectException exception)
        {
            return Results.Json(new ErrorBody($"The repository is damaged. {exception.Message}"), statusCode: StatusCodes.Status500InternalServerError);
        }
        catch (Exception exception) when (exception is ShardwellException or IOException or UnauthorizedAccessException)
        {
            return Results.Json(new ErrorBody(exception.Message), statusCode: StatusCodes.Status400BadRequest);
        }
    }

    private static RepositoryView Describe(Repository repository)
    {
        using var session = repository.OpenForReading();
        return new RepositoryView(Path.GetFileName(repository.Location), repository.Location, repository.Config.Created, session.Measure());
    }

    private static List<SnapshotView> ListSnapshots(Repository repository)
    {
        using var session = repository.OpenForReading();
        return session.ListSnapshots().Reverse().Select(SnapshotView.From).ToList();
    }

    private static List<EntryView> ListEntries(Repository repository, string id, string path)
    {
        using var session = repository.OpenForReading();
        return session.ListFolder(session.FindSnapshot(id), path).Select(EntryView.From).ToList();
    }

    private static JobView StartRestore(Repository repository, JobRunner jobs, RestoreBody body)
    {
        if (string.IsNullOrWhiteSpace(body.Snapshot) || string.IsNullOrWhiteSpace(body.Destination))
        {
            throw new ShardwellException("Choose a snapshot and a folder to restore into.");
        }

        if (!Path.IsPathFullyQualified(body.Destination))
        {
            throw new ShardwellException("Enter the full path of the restore folder, for example C:\\Restored.");
        }

        var request = new RestoreRequest
        {
            Snapshot = body.Snapshot,
            Destination = body.Destination,
            Paths = body.Paths ?? [],
            Overwrite = body.Overwrite,
        };
        return jobs.Start("restore", job => Restore.Run(
            repository,
            request,
            new ImmediateProgress<RestoreProgress>(value => job.Update(value.Files, value.Bytes, value.Current)),
            job.Cancellation));
    }

    private static JobView StartVerify(Repository repository, JobRunner jobs, VerifyBody body) =>
        jobs.Start("verify", job => Verify.Run(
            repository,
            !body.Quick,
            new ImmediateProgress<VerifyProgress>(value => job.Update(value.Packs, value.Bytes, $"{value.Packs} of {value.TotalPacks} packs")),
            job.Cancellation));
}
