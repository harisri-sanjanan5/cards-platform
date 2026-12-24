using System.Security.Cryptography;

namespace Aurenor.Cards.Domain;

public enum Channel
{
    Pos,
    Ecommerce,
    Atm,
}

/// <summary>
/// An authorisation request as received from the card network (simplified from ISO 8583 0100). The network sends a
/// token for tokenised wallets and the PAN for physical card and keyed transactions.
/// </summary>
public sealed record AuthorisationRequest(
    string? CardToken,
    string? Pan,
    decimal Amount,
    string Currency,
    string MerchantCategoryCode,
    string MerchantName,
    string MerchantCountry,
    Channel Channel);

public sealed record Authorisation(
    Guid Id,
    Guid? CardId,
    decimal Amount,
    string Currency,
    string MerchantCategoryCode,
    string MerchantName,
    Channel Channel,
    string ResponseCode,
    string Reason,
    string? ApprovalCode,
    DateTimeOffset At)
{
    public bool Approved => ResponseCode == ResponseCodes.Approved;
}

/// <summary>Port: authorisation log. Approved authorisations are open holds until cleared.</summary>
public interface IAuthorisationStore
{
    void Save(Authorisation authorisation);
    Authorisation? Find(Guid id);
    IReadOnlyList<Authorisation> ForCard(Guid cardId);
}

/// <summary>Port: available balance of the deposit account behind a debit card (core-ledger).</summary>
public interface IAccountBalances
{
    decimal? AvailableBalance(string accountNumber);
}

public sealed class AuthorisationService(
    ICardStore cards,
    IPanVault vault,
    IAuthorisationStore authorisations,
    IAccountBalances balances,
    TimeProvider time)
{
    public Authorisation Authorise(AuthorisationRequest request)
    {
        if (request.Amount <= 0 || decimal.Round(request.Amount, 2) != request.Amount)
        {
            throw new CardException(CardErrorCode.InvalidRequest, "amount must be positive with at most two decimals");
        }

        if (request.MerchantCategoryCode is null || request.MerchantCategoryCode.Length != 4)
        {
            throw new CardException(CardErrorCode.InvalidRequest, "merchantCategoryCode must be 4 digits");
        }

        var now = time.GetUtcNow();
        var card = Resolve(request);
        if (card is null)
        {
            return Record(request, null, ResponseCodes.InvalidCard, "Unknown card", now, null);
        }

        var decline = Decline(card, request, now);
        return decline is { } d
            ? Record(request, card, d.Code, d.Reason, now, null)
            : Record(request, card, ResponseCodes.Approved, "Approved", now, NewApprovalCode());
    }

    public Authorisation Get(Guid id) =>
        authorisations.Find(id) ?? throw new CardException(CardErrorCode.NotFound, $"Authorisation {id} not found");

    public IReadOnlyList<Authorisation> ForCard(Guid cardId) => authorisations.ForCard(cardId);

    /// <summary>Open-to-buy: credit limit (credit) or deposit balance (debit), less approved holds.</summary>
    public decimal AvailableToSpend(Card card)
    {
        var held = authorisations.ForCard(card.Id).Where(a => a.Approved).Sum(a => a.Amount);
        var funds = card.Product == CardProduct.CreditPlatinum
            ? card.Limits.CreditLimit
            : balances.AvailableBalance(card.AccountNumber) ?? 0m;
        return funds - held;
    }

    private (string Code, string Reason)? Decline(Card card, AuthorisationRequest request, DateTimeOffset now)
    {
        switch (card.Status)
        {
            case CardStatus.Blocked:
                return (ResponseCodes.RestrictedCard, "Card blocked");
            case CardStatus.Closed:
                return (ResponseCodes.RestrictedCard, "Card closed");
            case CardStatus.Frozen:
                return (ResponseCodes.DoNotHonour, "Card frozen by cardholder");
            case CardStatus.Issued:
                return (ResponseCodes.DoNotHonour, "Card not activated");
        }

        if (request.Currency != "USD")
        {
            return (ResponseCodes.NotPermitted, "Only USD transactions are supported");
        }

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (today >= card.ExpiryMonth)
        {
            return (ResponseCodes.ExpiredCard, "Card expired");
        }

        if (card.Limits.BlockedMerchantCategories.Contains(request.MerchantCategoryCode))
        {
            return (ResponseCodes.NotPermitted, $"Merchant category {request.MerchantCategoryCode} is blocked");
        }

        if (request.Amount > card.Limits.PerTransaction)
        {
            return (ResponseCodes.ExceedsWithdrawalLimit, "Over the per-transaction limit");
        }

        if (request.Channel == Channel.Atm)
        {
            var withdrawnToday = authorisations.ForCard(card.Id)
                .Where(a => a.Approved && a.Channel == Channel.Atm && DateOnly.FromDateTime(a.At.UtcDateTime) == today)
                .Sum(a => a.Amount);
            if (withdrawnToday > card.Limits.DailyAtm)
            {
                return (ResponseCodes.ExceedsWithdrawalLimit, "Daily ATM limit reached");
            }
        }

        if (request.Amount > AvailableToSpend(card))
        {
            return (ResponseCodes.InsufficientFunds, "Insufficient funds");
        }

        return null;
    }

    private Card? Resolve(AuthorisationRequest request)
    {
        if (!string.IsNullOrEmpty(request.CardToken))
        {
            return cards.FindByToken(request.CardToken);
        }

        if (!string.IsNullOrEmpty(request.Pan))
        {
            var token = vault.FindToken(request.Pan);
            return token is null ? null : cards.FindByToken(token);
        }

        return null;
    }

    private Authorisation Record(AuthorisationRequest request, Card? card, string code, string reason,
        DateTimeOffset now, string? approvalCode)
    {
        var authorisation = new Authorisation(Guid.NewGuid(), card?.Id, request.Amount, request.Currency,
            request.MerchantCategoryCode, request.MerchantName, request.Channel, code, reason, approvalCode, now);
        authorisations.Save(authorisation);
        return authorisation;
    }

    private static string NewApprovalCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
}
