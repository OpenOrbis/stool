using System.Security.Claims;
using AspNet.Security.OAuth.GitHub;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using stubtool.web.Components;
using stubtool.web.Editing;
using stubtool.web.GitHub;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// GitHub sign-in. Set GitHub:ClientId / GitHub:ClientSecret via user-secrets or environment variables.
// The OAuth app's callback URL must be <site>/signin-github.
// Read up front so a missing value stops the app at startup instead of at the first sign-in.
var gitHubClientId = builder.Configuration["GitHub:ClientId"] is { Length: > 0 } clientId
    ? clientId
    : throw new InvalidOperationException("GitHub:ClientId is not configured.");
var gitHubClientSecret = builder.Configuration["GitHub:ClientSecret"] is { Length: > 0 } clientSecret
    ? clientSecret
    : throw new InvalidOperationException("GitHub:ClientSecret is not configured.");

builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = GitHubAuthenticationDefaults.AuthenticationScheme;
    })
    .AddCookie()
    .AddGitHub(options =>
    {
        options.ClientId = gitHubClientId;
        options.ClientSecret = gitHubClientSecret;

        // "repo" is needed to read the private repository, fork it and open pull requests
        options.Scope.Add("repo");
        options.Events.OnCreatingTicket = context =>
        {
            context.Identity!.AddClaim(new Claim(GitHubClaims.AccessToken, context.AccessToken!));
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

// The sign-in cookie (which carries the GitHub token) is encrypted with these keys. Without a persistent
// location, as in a container, every restart generates new keys and signs everyone out.
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
{
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
        .SetApplicationName("stubtool.web");
}

// Behind a reverse proxy (nginx etc.) that terminates TLS, use the scheme and host the browser saw, otherwise the
// GitHub callback url points at the container (http://localhost:8080). The proxy is only reachable from the
// private network the container is on, so headers are accepted from any address.
var reverseProxyEnabled = builder.Configuration.GetValue<bool>("ReverseProxy:Enabled");
if (reverseProxyEnabled)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

builder.Services.Configure<RepositoryOptions>(builder.Configuration.GetSection("Repository"));
builder.Services.AddHttpClient(GitHubRepositoryClient.c_HttpClientName, client =>
{
    client.BaseAddress = new Uri("https://api.github.com/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("stubtool.web");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    client.Timeout = TimeSpan.FromMinutes(5);
});
builder.Services.AddSingleton<GitHubRepositoryClient>();
builder.Services.AddSingleton<EditorSessionStore>();

var app = builder.Build();

var pathBase = app.Configuration["PathBase"];
if (!string.IsNullOrWhiteSpace(pathBase))
{
    pathBase = "/" + pathBase.Trim('/');
    app.UsePathBase(pathBase);
}

if (reverseProxyEnabled)
    app.UseForwardedHeaders();

// Route after the PathBase is stripped, otherwise endpoints are matched against the full path (ex: /stubtool/logout)
app.UseRouting();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapGet("/login", (HttpContext context, string? returnUrl) =>
{
    // Only allow local paths so the login can't be used as an open redirect.
    var isLocal = returnUrl is not null && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") && !returnUrl.StartsWith("/\\");

    // The redirect after sign-in is used as-is, so it needs the PathBase when the site is served under a sub-path
    return Results.Challenge(new AuthenticationProperties { RedirectUri = $"{context.Request.PathBase}{(isLocal ? returnUrl : "/")}" },
        [GitHubAuthenticationDefaults.AuthenticationScheme]);
});
app.MapPost("/logout", async (HttpContext context) =>
{
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect($"{context.Request.PathBase}/");
});

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
