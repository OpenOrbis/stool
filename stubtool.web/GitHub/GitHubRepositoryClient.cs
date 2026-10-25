using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace stubtool.web.GitHub;

/// <summary>
/// The repository and file being edited, from the "Repository" configuration section
/// </summary>
public sealed class RepositoryOptions
{
    public string Owner { get; set; } = "OpenOrbis";
    public string Name { get; set; } = "stool";
    public string Branch { get; set; } = "master";
    public string Path { get; set; } = "jsons/orbis455.json";

    /// <summary>Firmware the file describes, pre-filled in the pull request form</summary>
    public string Firmware { get; set; } = "4.55";

    public string FullName => $"{Owner}/{Name}";
}

public static class GitHubClaims
{
    /// <summary>The user's OAuth token, kept in the (encrypted) auth cookie so the editor can call GitHub as them</summary>
    public const string AccessToken = "urn:github:access_token";
}

public sealed record PullRequestRequest(string Title, string Firmware, string Description, string Body);

public sealed class GitHubException(string p_Message) : Exception(p_Message);

/// <summary>
/// Talks to the GitHub REST API on behalf of the signed in user
/// </summary>
public sealed partial class GitHubRepositoryClient(IHttpClientFactory p_HttpClientFactory, IOptions<RepositoryOptions> p_Options)
{
    public const string c_HttpClientName = "GitHub";

    private readonly RepositoryOptions m_Repository = p_Options.Value;

    public RepositoryOptions Repository => m_Repository;

    /// <summary>
    /// Downloads the json file at the current head of the configured branch
    /// </summary>
    /// <returns>The commit the file was read from and the raw file content</returns>
    public async Task<(string CommitSha, byte[] Content)> DownloadFileAsync(string p_Token, CancellationToken p_CancellationToken = default)
    {
        var s_Ref = await SendAsync(p_Token, HttpMethod.Get, $"repos/{m_Repository.FullName}/git/ref/heads/{m_Repository.Branch}", null, p_CancellationToken);
        var s_CommitSha = s_Ref["object"]!["sha"]!.GetValue<string>();

        // The raw media type is required for files over 1MB
        using var s_Request = CreateRequest(p_Token, HttpMethod.Get, $"repos/{m_Repository.FullName}/contents/{m_Repository.Path}?ref={s_CommitSha}", null);
        s_Request.Headers.Accept.Clear();
        s_Request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github.raw+json"));

        using var s_Response = await Client.SendAsync(s_Request, p_CancellationToken);
        await EnsureSuccessAsync(s_Response, p_CancellationToken);

        return (s_CommitSha, await s_Response.Content.ReadAsByteArrayAsync(p_CancellationToken));
    }

    /// <summary>
    /// Commits the new file content on top of the base commit in a new branch and opens a pull request for it.
    /// Users with push access get a branch in the repository itself, everyone else goes through their fork.
    /// </summary>
    /// <returns>The pull request's url</returns>
    public async Task<string> CreatePullRequestAsync(string p_Token, string p_BaseCommitSha, byte[] p_Content, PullRequestRequest p_Request,
        IProgress<string> p_Progress, CancellationToken p_CancellationToken = default)
    {
        var s_Upstream = m_Repository.FullName;

        p_Progress.Report("Checking repository access");
        var s_RepositoryInfo = await SendAsync(p_Token, HttpMethod.Get, $"repos/{s_Upstream}", null, p_CancellationToken);
        var s_CanPush = s_RepositoryInfo["permissions"]?["push"]?.GetValue<bool>() == true;

        string s_HeadRepository;
        string s_HeadOwner;
        if (s_CanPush)
        {
            s_HeadRepository = s_Upstream;
            s_HeadOwner = m_Repository.Owner;
        }
        else
        {
            p_Progress.Report("Forking the repository");
            var s_Fork = await SendAsync(p_Token, HttpMethod.Post, $"repos/{s_Upstream}/forks", new JsonObject { ["default_branch_only"] = true }, p_CancellationToken);
            s_HeadRepository = s_Fork["full_name"]!.GetValue<string>();
            s_HeadOwner = s_Fork["owner"]!["login"]!.GetValue<string>();

            await WaitForForkAsync(p_Token, s_HeadRepository, p_CancellationToken);

            // Bring the fork up to date so it has the base commit, a fork that has diverged is fine to leave as is
            p_Progress.Report("Syncing your fork");
            try
            {
                await SendAsync(p_Token, HttpMethod.Post, $"repos/{s_HeadRepository}/merge-upstream", new JsonObject { ["branch"] = m_Repository.Branch }, p_CancellationToken);
            }
            catch (GitHubException)
            {
            }
        }

        p_Progress.Report("Uploading the updated file");
        var s_BaseCommit = await SendAsync(p_Token, HttpMethod.Get, $"repos/{s_Upstream}/git/commits/{p_BaseCommitSha}", null, p_CancellationToken);
        var s_BaseTreeSha = s_BaseCommit["tree"]!["sha"]!.GetValue<string>();

        var s_Blob = await SendAsync(p_Token, HttpMethod.Post, $"repos/{s_HeadRepository}/git/blobs", new JsonObject
        {
            ["content"] = Convert.ToBase64String(p_Content),
            ["encoding"] = "base64",
        }, p_CancellationToken);

        p_Progress.Report("Creating the commit");
        var s_Tree = await SendAsync(p_Token, HttpMethod.Post, $"repos/{s_HeadRepository}/git/trees", new JsonObject
        {
            ["base_tree"] = s_BaseTreeSha,
            ["tree"] = new JsonArray(new JsonObject
            {
                ["path"] = m_Repository.Path,
                ["mode"] = "100644",
                ["type"] = "blob",
                ["sha"] = s_Blob["sha"]!.GetValue<string>(),
            }),
        }, p_CancellationToken);

        var s_Commit = await SendAsync(p_Token, HttpMethod.Post, $"repos/{s_HeadRepository}/git/commits", new JsonObject
        {
            ["message"] = string.IsNullOrWhiteSpace(p_Request.Description) ? p_Request.Title : $"{p_Request.Title}\n\n{p_Request.Description}",
            ["tree"] = s_Tree["sha"]!.GetValue<string>(),
            ["parents"] = new JsonArray(p_BaseCommitSha),
        }, p_CancellationToken);

        var s_BranchName = $"stubtool-web/{BranchSafeRegex().Replace(p_Request.Firmware, "-")}-{DateTime.UtcNow:yyyyMMdd-HHmmss}";
        await SendAsync(p_Token, HttpMethod.Post, $"repos/{s_HeadRepository}/git/refs", new JsonObject
        {
            ["ref"] = $"refs/heads/{s_BranchName}",
            ["sha"] = s_Commit["sha"]!.GetValue<string>(),
        }, p_CancellationToken);

        p_Progress.Report("Opening the pull request");
        var s_PullRequest = await SendAsync(p_Token, HttpMethod.Post, $"repos/{s_Upstream}/pulls", new JsonObject
        {
            ["title"] = p_Request.Title,
            ["body"] = p_Request.Body,
            ["head"] = s_CanPush ? s_BranchName : $"{s_HeadOwner}:{s_BranchName}",
            ["base"] = m_Repository.Branch,
            ["maintainer_can_modify"] = !s_CanPush,
        }, p_CancellationToken);

        return s_PullRequest["html_url"]!.GetValue<string>();
    }

    /// <summary>
    /// Forks are created asynchronously, wait until the new one answers
    /// </summary>
    private async Task WaitForForkAsync(string p_Token, string p_Repository, CancellationToken p_CancellationToken)
    {
        for (var i = 0; i < 30; i++)
        {
            using var s_Request = CreateRequest(p_Token, HttpMethod.Get, $"repos/{p_Repository}/branches/{m_Repository.Branch}", null);
            using var s_Response = await Client.SendAsync(s_Request, p_CancellationToken);
            if (s_Response.IsSuccessStatusCode)
                return;

            await Task.Delay(TimeSpan.FromSeconds(2), p_CancellationToken);
        }

        throw new GitHubException($"Timed out waiting for the fork {p_Repository} to be created.");
    }

    private HttpClient Client => p_HttpClientFactory.CreateClient(c_HttpClientName);

    private async Task<JsonNode> SendAsync(string p_Token, HttpMethod p_Method, string p_Url, JsonObject? p_Body, CancellationToken p_CancellationToken)
    {
        using var s_Request = CreateRequest(p_Token, p_Method, p_Url, p_Body);
        using var s_Response = await Client.SendAsync(s_Request, p_CancellationToken);
        await EnsureSuccessAsync(s_Response, p_CancellationToken);

        return JsonNode.Parse(await s_Response.Content.ReadAsStreamAsync(p_CancellationToken))!;
    }

    private static HttpRequestMessage CreateRequest(string p_Token, HttpMethod p_Method, string p_Url, JsonObject? p_Body)
    {
        var s_Request = new HttpRequestMessage(p_Method, p_Url);
        s_Request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", p_Token);
        if (p_Body is not null)
            s_Request.Content = new StringContent(p_Body.ToJsonString(), Encoding.UTF8, "application/json");
        return s_Request;
    }

    private async Task EnsureSuccessAsync(HttpResponseMessage p_Response, CancellationToken p_CancellationToken)
    {
        if (p_Response.IsSuccessStatusCode)
            return;

        // GitHub answers 404 for private repositories the token can't see
        if (p_Response.StatusCode == HttpStatusCode.NotFound)
            throw new GitHubException($"{p_Response.RequestMessage?.RequestUri?.PathAndQuery} was not found. Make sure your GitHub account has access to {m_Repository.FullName}.");

        var s_Body = await p_Response.Content.ReadAsStringAsync(p_CancellationToken);
        string? s_Message = null;
        try
        {
            var s_Error = JsonNode.Parse(s_Body);
            s_Message = s_Error?["message"]?.GetValue<string>();
            if (s_Error?["errors"] is JsonArray s_Errors && s_Errors.Count > 0)
                s_Message += $" ({string.Join("; ", s_Errors.Select(e => e is JsonObject s_Object ? s_Object["message"]?.ToString() ?? s_Object.ToJsonString() : e?.ToString()))})";
        }
        catch (System.Text.Json.JsonException)
        {
        }

        throw new GitHubException($"GitHub returned {(int)p_Response.StatusCode} {p_Response.ReasonPhrase}: {s_Message ?? s_Body}");
    }

    [GeneratedRegex("[^A-Za-z0-9._-]")]
    private static partial Regex BranchSafeRegex();
}
