using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Mostlylucid.BotDetection.UI.Configuration;
using Mostlylucid.BotDetection.UI.Extensions;
using Mostlylucid.BotDetection.UI.Hubs;
using Mostlylucid.BotDetection.UI.Models.Auth;

namespace Mostlylucid.BotDetection.Test.UI;

public sealed class DashboardIdentityHardeningTests : IAsyncDisposable
{
    private const string SetupKey = "local-test-fixture-bootstrap-key-832f";
    private const string Password = "Only-a-fixture-password-8!";
    private readonly string _directory = Directory.CreateTempSubdirectory("stylobot-identity-test-").FullName;
    private WebApplication? _app;

    [Fact]
    public async Task Identity_does_not_offer_registration_or_unconfigured_setup()
    {
        using var client = await StartAsync(setupKey: null);
        using var setup = await client.GetAsync("/dashboard/setup");
        Assert.Equal(HttpStatusCode.NotFound, setup.StatusCode);
        using var registration = await client.PostAsJsonAsync("/dashboard/auth/register",
            new { email = "user@example.test", password = Password });
        Assert.Equal(HttpStatusCode.NotFound, registration.StatusCode);
    }

    [Fact]
    public async Task Bootstrapped_operator_and_existing_user_have_distinct_permissions()
    {
        using var client = await StartAsync(SetupKey);
        using var wrongSetup = await PostSetupAsync(client, "unrecognized-test-fixture-credential");
        Assert.Equal(HttpStatusCode.Forbidden, wrongSetup.StatusCode);
        using var setup = await PostSetupAsync(client, SetupKey);
        Assert.Equal(HttpStatusCode.Redirect, setup.StatusCode);
        Assert.Equal("/dashboard/auth-ui", setup.Headers.Location?.ToString());

        using var scope = _app!.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<StyloBotUser>>();
        const string retainedUser = "existing@example.test";
        var existing = new StyloBotUser { Email = retainedUser, UserName = retainedUser, EmailConfirmed = true };
        Assert.True((await userManager.CreateAsync(existing, Password)).Succeeded);

        var operatorToken = await GetBearerTokenAsync(client, "owner@example.test");
        var userToken = await GetBearerTokenAsync(client, retainedUser);
        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync(client, "/dashboard/operator-check", operatorToken));
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync(client, "/dashboard/operator-check", userToken));
        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync(client, "/hub-authorization", operatorToken));
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync(client, "/hub-authorization", userToken));
    }

    private async Task<HttpClient> StartAsync(string? setupKey)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddStyloBot(
            configureDashboard: options =>
            {
                options.BasePath = "/dashboard";
                options.RequireAuthentication = true;
                options.IdentitySetupKey = setupKey;
            },
            configureDetection: options =>
            {
                options.DatabasePath = Path.Combine(_directory, "detection.db");
                options.BlockDetectedBots = false;
            });

        _app = builder.Build();
        _app.UseRouting();
        _app.UseStyloBot();
        _app.MapGet("/dashboard/operator-check", () => Results.Ok());
        _app.MapGet("/hub-authorization", async (HttpContext context, StyloBotDashboardOptions options) =>
            await StyloBotDashboardHub.IsAuthorizedAsync(context, options, _app.Environment)
                ? Results.Ok() : Results.StatusCode(StatusCodes.Status403Forbidden));
        await _app.StartAsync();
        return _app.GetTestClient();
    }

    private static async Task<HttpResponseMessage> PostSetupAsync(HttpClient client, string setupKey)
    {
        using var form = await client.GetAsync("/dashboard/setup");
        Assert.Equal(HttpStatusCode.OK, form.StatusCode);
        var html = await form.Content.ReadAsStringAsync();
        var csrf = Regex.Match(html, "name=\"__csrf\" value=\"([0-9A-F]+)\"").Groups[1].Value;
        Assert.NotEmpty(csrf);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/dashboard/setup")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__csrf"] = csrf,
                ["setupKey"] = setupKey,
                ["email"] = "owner@example.test",
                ["password"] = Password,
                ["confirmPassword"] = Password
            })
        };
        request.Headers.Add("Cookie", form.Headers.GetValues("Set-Cookie").First().Split(';')[0]);
        request.Headers.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        return await client.SendAsync(request);
    }

    private static async Task<string> GetBearerTokenAsync(HttpClient client, string email)
    {
        using var login = await client.PostAsJsonAsync("/dashboard/auth/login", new { email, password = Password });
        login.EnsureSuccessStatusCode();
        var token = await login.Content.ReadFromJsonAsync<JsonElement>();
        return token.GetProperty("accessToken").GetString()!;
    }

    private static async Task<HttpStatusCode> GetStatusAsync(HttpClient client, string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }
}
