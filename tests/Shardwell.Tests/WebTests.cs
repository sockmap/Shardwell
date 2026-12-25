using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Shardwell.Cli.Web;
using Shardwell.Core;
using Shardwell.Core.Engine;
using Shardwell.Tests.Support;

namespace Shardwell.Tests;

public sealed class WebTests : IAsyncLifetime
{
    private const int Port = 41811;
    private const string Token = "test-token";
    private readonly TestFolder folder = new();
    private readonly JobRunner jobs = new();
    private readonly HttpClient client = new() { BaseAddress = new Uri($"http://127.0.0.1:{Port}") };
    private Repository repository = null!;
    private WebApplication application = null!;

    public async Task InitializeAsync()
    {
        folder.Write("a.txt", [1, 2, 3]);
        folder.Write(Path.Combine("deep", "ü.txt"), Sample.Prose(1, 20_000));
        repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        Backup.Run(repository, new BackupRequest { Sources = [folder.Source], Tags = ["first"] });
        Directory.CreateDirectory(folder.At("pages"));
        await File.WriteAllTextAsync(folder.At("pages", "index.html"), "<!doctype html><title>page</title>");
        application = UiCommand.Build(repository, jobs, folder.At("pages"), Port, Token);
        await application.StartAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await application.DisposeAsync();
        jobs.Dispose();
        repository.Dispose();
        folder.Dispose();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Bearer wrong")]
    [InlineData("Bearer ")]
    [InlineData("Basic test-token")]
    [InlineData("test-token")]
    public async Task Requests_without_the_token_are_refused(string? authorization)
    {
        foreach (var path in new[] { "/api/repository", "/api/snapshots", "/api/unknown", "/API/snapshots", "/api/snapshots?token=test-token" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(client.BaseAddress!, path));
            if (authorization is not null)
            {
                request.Headers.TryAddWithoutValidation("Authorization", authorization);
            }

            using var anonymous = new HttpClient();
            using var response = await anonymous.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("Host", "evil.example")]
    [InlineData("Host", "evil.example:41811")]
    [InlineData("Host", "127.0.0.1:80")]
    [InlineData("Origin", "http://evil.example")]
    [InlineData("Origin", "null")]
    [InlineData("Origin", "https://127.0.0.1:41811")]
    public async Task Other_hosts_and_origins_are_refused_even_with_the_token(string header, string value)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/repository");
        request.Headers.TryAddWithoutValidation(header, value);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task The_page_is_served_with_protective_headers()
    {
        using var response = await client.GetAsync("/");
        Assert.Contains("page", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains("default-src 'none'", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Theory]
    [InlineData("/../config.json")]
    [InlineData("/..%2f..%2frepository/config.json")]
    [InlineData("/%5c..%5crepository%5cconfig.json")]
    public async Task Static_files_do_not_leave_the_page_folder(string path)
    {
        using var response = await client.GetAsync(new Uri(client.BaseAddress + path[1..], new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true }));
        Assert.DoesNotContain("wrappedKey", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False(response.IsSuccessStatusCode);
    }

    [Fact]
    public void Only_the_loopback_address_is_bound() => Assert.Equal([$"http://127.0.0.1:{Port}"], application.Urls);

    [Fact]
    public async Task Snapshots_and_folders_can_be_browsed()
    {
        var snapshot = (await GetAsync("/api/snapshots"))[0];
        Assert.Equal("first", snapshot.GetProperty("tags")[0].GetString());
        var id = snapshot.GetProperty("id").GetString();
        Assert.Equal("source", (await GetAsync($"/api/snapshots/{id}/entries"))[0].GetProperty("name").GetString());
        var entries = await GetAsync($"/api/snapshots/{id}/entries?path=source/deep");
        Assert.Equal("ü.txt", entries[0].GetProperty("name").GetString());
        Assert.Equal("file", entries[0].GetProperty("kind").GetString());
        Assert.Equal(1, (await GetAsync("/api/repository")).GetProperty("statistics").GetProperty("snapshots").GetInt32());
    }

    [Theory]
    [InlineData("/api/snapshots/zzzz/entries", HttpStatusCode.BadRequest)]
    [InlineData("/api/snapshots/latest/entries?path=nope", HttpStatusCode.BadRequest)]
    [InlineData("/api/snapshots/latest/entries?path=../..", HttpStatusCode.BadRequest)]
    [InlineData("/api/jobs/none", HttpStatusCode.NotFound)]
    [InlineData("/api/nothing", HttpStatusCode.NotFound)]
    public async Task Bad_requests_are_explained(string path, HttpStatusCode expected)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(expected, response.StatusCode);
        Assert.NotEmpty((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"snapshot\":\"latest\",\"destination\":\"relative\\\\path\"}")]
    [InlineData("{\"snapshot\":5}")]
    public async Task Malformed_restores_are_refused(string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("/api/restores", content);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_selected_folder_restores_through_the_api()
    {
        var job = await RunAsync("/api/restores", new { snapshot = "latest", destination = folder.Destination, paths = new[] { "source/deep" }, overwrite = false });
        Assert.Equal("done", job.GetProperty("state").GetString());
        Assert.Equal(1, job.GetProperty("result").GetProperty("files").GetInt32());
        Assert.Equal(Sample.Prose(1, 20_000), await File.ReadAllBytesAsync(folder.At("restored", "source", "deep", "ü.txt")));
        Assert.False(File.Exists(folder.At("restored", "source", "a.txt")));
    }

    [Fact]
    public async Task Verification_reports_damage()
    {
        Assert.Empty((await RunAsync("/api/verifications", new { quick = false })).GetProperty("result").GetProperty("problems").EnumerateArray());
        File.Delete(Directory.EnumerateFiles(folder.At("repository", "packs"), "*", SearchOption.AllDirectories).First());
        Assert.NotEmpty((await RunAsync("/api/verifications", new { quick = true })).GetProperty("result").GetProperty("problems").EnumerateArray());
    }

    [Fact]
    public async Task A_busy_repository_is_reported_as_a_conflict()
    {
        using var writing = repository.OpenForWriting();
        using var response = await client.GetAsync("/api/snapshots");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    private async Task<JsonElement> GetAsync(string path) => await client.GetFromJsonAsync<JsonElement>(path);

    private async Task<JsonElement> RunAsync(string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = await response.Content.ReadFromJsonAsync<JsonElement>();
        while (job.GetProperty("state").GetString() == "running")
        {
            await Task.Delay(20);
            job = await GetAsync($"/api/jobs/{job.GetProperty("id").GetString()}");
        }

        return job;
    }
}
