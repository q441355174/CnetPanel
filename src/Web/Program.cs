using System.Security.Claims;
using CnetPanel.Shared.Transport;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Antiforgery;
using Web;
using Web.Components;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService(options => options.ServiceName = "NetPanelWeb");
var securityOptions = WebSecurityOptions.FromConfiguration(builder.Configuration);
var authenticationOptions = PanelAuthenticationOptions.FromConfiguration(builder.Configuration);
Directory.CreateDirectory(securityOptions.DataProtectionKeyPath);
builder.WebHost.UseUrls(securityOptions.ListenUrls);
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(securityOptions.DataProtectionKeyPath))
    .SetApplicationName("NetPanel.Web");
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/login";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = securityOptions.CookieSecurePolicy;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.SlidingExpiration = true;
    });
builder.Services.AddAuthorization(options => options.FallbackPolicy = options.DefaultPolicy);
builder.Services.AddHttpContextAccessor();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddSingleton(securityOptions);
builder.Services.AddSingleton(authenticationOptions);
var daemonEndpoint = LocalIpcEndpoint.ForCurrentPlatform();
builder.Services.AddSingleton(new DaemonClientOptions(daemonEndpoint));
builder.Services.AddSingleton(_ => GrpcChannelFactory.Create(daemonEndpoint));
builder.Services.AddSingleton(serviceProvider => new Netpanel.Supervisor.SupervisorClient(serviceProvider.GetRequiredService<Grpc.Net.Client.GrpcChannel>()));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next(context).ConfigureAwait(false);
});
app.MapGet("/login", (HttpContext context, IAntiforgery antiforgery) =>
{
    var tokens = antiforgery.GetAndStoreTokens(context);
    return Results.Content($"""
    <!DOCTYPE html><html><body><form method="post" action="/login">
    <input type="hidden" name="__RequestVerificationToken" value="{tokens.RequestToken}" />
    <label>Username <input name="username" autocomplete="username" /></label>
    <label>Password <input name="password" type="password" autocomplete="current-password" /></label>
    <button type="submit">Sign in</button></form></body></html>
    """, "text/html");
}).AllowAnonymous();
app.MapPost("/login", async (HttpContext context, IAntiforgery antiforgery, PanelAuthenticationOptions options, Netpanel.Supervisor.SupervisorClient supervisorClient) =>
{
    try
    {
        await antiforgery.ValidateRequestAsync(context).ConfigureAwait(false);
    }
    catch (AntiforgeryValidationException)
    {
        return Results.BadRequest();
    }

    var form = await context.Request.ReadFormAsync(context.RequestAborted).ConfigureAwait(false);
    var username = form["username"].ToString();
    var password = form["password"].ToString();
    var sourceIp = context.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
    try
    {
        var check = await supervisorClient.CheckLoginAsync(new Netpanel.LoginCheckRequest { Username = username, SourceIp = sourceIp });
        if (!check.Allowed)
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var success = string.Equals(username, options.Username, StringComparison.Ordinal) && options.VerifyPassword(password);
        await supervisorClient.RecordLoginAsync(new Netpanel.LoginAttemptRequest { Username = username, SourceIp = sourceIp, Success = success });
        if (!success)
        {
            return Results.Unauthorized();
        }
    }
    catch (Grpc.Core.RpcException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    var identity = new ClaimsIdentity(
        [new Claim(ClaimTypes.Name, options.Username), new Claim(ClaimTypes.Role, "Administrator")],
        CookieAuthenticationDefaults.AuthenticationScheme);
    await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity)).ConfigureAwait(false);
    return Results.Redirect("/");
}).AllowAnonymous();
app.MapPost("/logout", async (HttpContext context, IAntiforgery antiforgery) =>
{
    try
    {
        await antiforgery.ValidateRequestAsync(context).ConfigureAwait(false);
    }
    catch (AntiforgeryValidationException)
    {
        return Results.BadRequest();
    }

    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
    return Results.Redirect("/login");
});
app.MapStaticAssets().AllowAnonymous();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
