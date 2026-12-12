using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Mostlylucid.BotDetection.Models;

namespace Mostlylucid.BotDetection.Api.Tests.Endpoints;

public sealed class LlmNodeManagementAuthorizationTests
{
    [Fact]
    public async Task Only_the_management_key_can_list_tunnel_nodes()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.Configure<BotDetectionOptions>(options =>
        {
            options.ApiKeys["reader"] = new ApiKeyConfig { Key = "reader-fixture", Name = "Reader" };
            options.ApiKeys["operator"] = new ApiKeyConfig
            {
                Key = "operator-fixture",
                Name = "Operator",
                AllowLlmNodeManagement = true,
                AllowedPaths = ["/api/v1/llm-nodes/**"]
            };
        });
        builder.Services.AddStyloBotApi(options => options.EnableOpenApi = false);
        await using var app = builder.Build();
        app.MapStyloBotApi();
        await app.StartAsync();
        using var client = app.GetTestClient();

        Assert.Equal(HttpStatusCode.Forbidden, await ListAsync(client, "reader-fixture"));
        Assert.Equal(HttpStatusCode.OK, await ListAsync(client, "operator-fixture"));
    }

    private static async Task<HttpStatusCode> ListAsync(HttpClient client, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/llm-nodes/");
        request.Headers.Add("X-SB-Api-Key", key);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }
}
