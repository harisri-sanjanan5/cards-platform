using System.Globalization;
using Aurenor.Cards.Api.Adapters;
using Aurenor.Cards.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Aurenor.Cards.Api;

public sealed record CardView(
    Guid Id,
    string Token,
    string? MaskedPan,
    string Last4,
    string AccountNumber,
    string CardholderName,
    CardProduct Product,
    string Expiry,
    CardStatus Status,
    CardLimits Limits,
    Guid? ReplacedBy,
    IReadOnlyList<StatusChange> History)
{
    public static CardView From(Card c, string? maskedPan = null) =>
        new(c.Id, c.Token, maskedPan, c.Last4, c.AccountNumber, c.CardholderName, c.Product,
            c.ExpiryMonth.ToString("MM'/'yy", CultureInfo.InvariantCulture), c.Status, c.Limits, c.ReplacedBy, c.History);
}

public sealed record ReasonRequest(string? Reason);

public sealed record DecisionRequest(DisputeOutcome Outcome, string? Note);

public sealed record AvailableView(Guid CardId, decimal AvailableToSpend);

public static class Endpoints
{
    public static void MapCardsApi(this IEndpointRouteBuilder app)
    {
        var cards = app.MapGroup("/api/v1/cards").WithTags("Cards");

        cards.MapPost("", (IssueCardRequest request, CardIssuingService service) =>
        {
            var issued = service.Issue(request);
            return Results.Created($"/api/v1/cards/{issued.Card.Id}", CardView.From(issued.Card, issued.MaskedPan));
        });
        cards.MapGet("/{id:guid}", (Guid id, CardIssuingService service) => CardView.From(service.Get(id)));
        cards.MapPost("/{id:guid}/activation", (Guid id, CardIssuingService service) => CardView.From(service.Activate(id)));
        cards.MapPost("/{id:guid}/freeze", (Guid id, ReasonRequest? body, CardIssuingService service) =>
            CardView.From(service.Freeze(id, body?.Reason)));
        cards.MapPost("/{id:guid}/unfreeze", (Guid id, CardIssuingService service) => CardView.From(service.Unfreeze(id)));
        cards.MapPost("/{id:guid}/block", (Guid id, ReasonRequest body, CardIssuingService service) =>
            CardView.From(service.Block(id, body.Reason ?? "")));
        cards.MapPost("/{id:guid}/replacement", (Guid id, CardIssuingService service) =>
        {
            var issued = service.Replace(id);
            return Results.Created($"/api/v1/cards/{issued.Card.Id}", CardView.From(issued.Card, issued.MaskedPan));
        });
        cards.MapGet("/{id:guid}/available", (Guid id, CardIssuingService issuing, AuthorisationService auth) =>
            new AvailableView(id, auth.AvailableToSpend(issuing.Get(id))));
        cards.MapGet("/{id:guid}/authorisations", (Guid id, CardIssuingService issuing, AuthorisationService auth) =>
            auth.ForCard(issuing.Get(id).Id));

        var authorisations = app.MapGroup("/api/v1/authorisations").WithTags("Authorisations");
        authorisations.MapPost("", (AuthorisationRequest request, AuthorisationService service, ILogger<AuthorisationService> log) =>
        {
            log.LogInformation("Authorisation request received: {Request}", request);
            var result = service.Authorise(request);
            log.LogInformation("Authorisation {Id} answered {ResponseCode} ({Reason})", result.Id, result.ResponseCode, result.Reason);
            return result;
        });
        authorisations.MapGet("/{id:guid}", (Guid id, AuthorisationService service) => service.Get(id));

        var disputes = app.MapGroup("/api/v1/disputes").WithTags("Disputes");
        disputes.MapPost("", (OpenDisputeRequest request, DisputeService service) =>
        {
            var dispute = service.Open(request);
            return Results.Created($"/api/v1/disputes/{dispute.Id}", dispute);
        });
        disputes.MapGet("/{id:guid}", (Guid id, DisputeService service) => service.Get(id));
        disputes.MapPost("/{id:guid}/provisional-credit", (Guid id, DisputeService service) => service.IssueProvisionalCredit(id));
        disputes.MapPost("/{id:guid}/decision", (Guid id, DecisionRequest body, DisputeService service) =>
            service.Resolve(id, body.Outcome, body.Note));

        app.MapPost("/api/v1/network/dispute-notifications", async (HttpRequest http, DisputeService service) =>
        {
            using var reader = new StreamReader(http.Body);
            var body = await reader.ReadToEndAsync();
            var updates = NetworkNotificationParser.Parse(body);
            return updates.Select(u => service.ApplyNetworkUpdate(u)).ToList();
        }).WithTags("Card network");
    }
}

/// <summary>Maps domain errors to RFC 9457 problem responses with a machine-readable <c>code</c>.</summary>
public sealed class CardExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not CardException e)
        {
            return false;
        }

        var status = e.Code switch
        {
            CardErrorCode.NotFound => StatusCodes.Status404NotFound,
            CardErrorCode.InvalidRequest => StatusCodes.Status400BadRequest,
            CardErrorCode.InvalidTransition => StatusCodes.Status409Conflict,
            CardErrorCode.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status500InternalServerError,
        };
        var problem = new ProblemDetails { Status = status, Title = e.Code.ToString(), Detail = e.Message };
        problem.Extensions["code"] = e.Code.ToString();
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null,
            "application/problem+json", cancellationToken);
        return true;
    }
}
