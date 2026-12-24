using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Aurenor.Cards.Tests;

public class ApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _http = factory.CreateClient();

    private async Task<JsonElement> Json(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {expected}, got {response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement;
    }

    private async Task<JsonElement> ActiveDebitCard()
    {
        var created = await Json(await _http.PostAsJsonAsync("/api/v1/cards", new
        {
            accountNumber = "4001003103",
            cardholderName = "Priya Halverson",
            product = "DebitClassic",
        }), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        return await Json(await _http.PostAsync($"/api/v1/cards/{id}/activation", null), HttpStatusCode.OK);
    }

    [Fact]
    public async Task IssuesActivatesAndAuthorises()
    {
        var card = await ActiveDebitCard();
        Assert.Equal("Active", card.GetProperty("status").GetString());

        var auth = await Json(await _http.PostAsJsonAsync("/api/v1/authorisations", new
        {
            cardToken = card.GetProperty("token").GetString(),
            amount = 64.20m,
            currency = "USD",
            merchantCategoryCode = "5812",
            merchantName = "Tamsin Ridge Bistro",
            merchantCountry = "US",
            channel = "Pos",
        }), HttpStatusCode.OK);

        Assert.Equal("00", auth.GetProperty("responseCode").GetString());
        Assert.True(auth.GetProperty("approved").GetBoolean());

        var available = await Json(await _http.GetAsync($"/api/v1/cards/{card.GetProperty("id").GetGuid()}/available"), HttpStatusCode.OK);
        Assert.Equal(12_835.80m, available.GetProperty("availableToSpend").GetDecimal());
    }

    [Fact]
    public async Task IssueResponseShowsOnlyAMaskedPan()
    {
        var created = await Json(await _http.PostAsJsonAsync("/api/v1/cards", new
        {
            accountNumber = "4001003103",
            cardholderName = "Priya Halverson",
            product = "DebitClassic",
        }), HttpStatusCode.Created);

        Assert.Matches("^999901\\*{6}\\d{4}$", created.GetProperty("maskedPan").GetString());
    }

    [Fact]
    public async Task FrozenCardIsDeclined()
    {
        var card = await ActiveDebitCard();
        var id = card.GetProperty("id").GetGuid();
        await Json(await _http.PostAsJsonAsync($"/api/v1/cards/{id}/freeze", new { reason = "Left in a taxi" }), HttpStatusCode.OK);

        var auth = await Json(await _http.PostAsJsonAsync("/api/v1/authorisations", new
        {
            cardToken = card.GetProperty("token").GetString(),
            amount = 10m,
            currency = "USD",
            merchantCategoryCode = "5411",
            merchantName = "Corner Shop",
            merchantCountry = "US",
            channel = "Pos",
        }), HttpStatusCode.OK);

        Assert.Equal("05", auth.GetProperty("responseCode").GetString());
    }

    [Fact]
    public async Task DomainErrorsAreProblemDetails()
    {
        var response = await _http.GetAsync($"/api/v1/cards/{Guid.NewGuid()}");
        var problem = await Json(response, HttpStatusCode.NotFound);

        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("NotFound", problem.GetProperty("code").GetString());

        var invalid = await _http.PostAsJsonAsync("/api/v1/cards", new { accountNumber = "123", cardholderName = "X", product = "DebitClassic" });
        Assert.Equal("InvalidRequest", (await Json(invalid, HttpStatusCode.BadRequest)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task DisputeLifecycleWithNetworkNotification()
    {
        var card = await ActiveDebitCard();
        var auth = await Json(await _http.PostAsJsonAsync("/api/v1/authorisations", new
        {
            cardToken = card.GetProperty("token").GetString(),
            amount = 310.00m,
            currency = "USD",
            merchantCategoryCode = "5732",
            merchantName = "Marrowfield Electronics",
            merchantCountry = "US",
            channel = "Ecommerce",
        }), HttpStatusCode.OK);

        var dispute = await Json(await _http.PostAsJsonAsync("/api/v1/disputes", new
        {
            authorisationId = auth.GetProperty("id").GetGuid(),
            amount = 310.00m,
            reason = "MerchandiseNotReceived",
            narrative = "Order never arrived",
        }), HttpStatusCode.Created);
        var disputeId = dispute.GetProperty("id").GetGuid();
        Assert.Equal("13.1", dispute.GetProperty("networkReasonCode").GetString());

        var feed = $"[{{\"dispute_id\":\"{disputeId}\",\"network_case_id\":\"NC-90211\",\"status\":\"ACCEPTED\"}}]";
        var updated = await Json(await _http.PostAsync("/api/v1/network/dispute-notifications",
            new StringContent(feed, Encoding.UTF8, "application/json")), HttpStatusCode.OK);

        Assert.Equal("Won", updated[0].GetProperty("status").GetString());
        Assert.Equal("NC-90211", updated[0].GetProperty("networkCaseId").GetString());
    }

    [Fact]
    public async Task MalformedNetworkFeedIsBadRequest()
    {
        var response = await _http.PostAsync("/api/v1/network/dispute-notifications",
            new StringContent("[{\"dispute_id\":", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task HealthEndpointIsUp() =>
        Assert.Equal("Healthy", await _http.GetStringAsync("/health"));
}
