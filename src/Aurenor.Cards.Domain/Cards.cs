namespace Aurenor.Cards.Domain;

public enum CardStatus
{
    /// <summary>Produced and mailed; not yet activated by the cardholder.</summary>
    Issued,
    Active,
    /// <summary>Temporarily frozen by the cardholder in the app. Reversible.</summary>
    Frozen,
    /// <summary>Reported lost or stolen, or blocked for fraud. Permanent: the card must be replaced.</summary>
    Blocked,
    Closed,
}

public enum CardProduct
{
    DebitClassic,
    CreditPlatinum,
}

public sealed record CardLimits(
    decimal PerTransaction,
    decimal DailyAtm,
    decimal CreditLimit,
    IReadOnlyList<string> BlockedMerchantCategories);

public sealed record StatusChange(CardStatus From, CardStatus To, string Reason, DateTimeOffset At);

public sealed class Card
{
    private readonly List<StatusChange> _history = new();

    public Card(Guid id, string token, string last4, string accountNumber, string cardholderName, CardProduct product,
        DateOnly expiryMonth, CardLimits limits, DateTimeOffset issuedAt)
    {
        Id = id;
        Token = token;
        Last4 = last4;
        AccountNumber = accountNumber;
        CardholderName = cardholderName;
        Product = product;
        ExpiryMonth = expiryMonth;
        Limits = limits;
        IssuedAt = issuedAt;
        Status = CardStatus.Issued;
    }

    public Guid Id { get; }

    /// <summary>Surrogate for the PAN. Safe to store and log; only the vault can map it back.</summary>
    public string Token { get; }

    public string Last4 { get; }
    public string AccountNumber { get; }
    public string CardholderName { get; }
    public CardProduct Product { get; }

    /// <summary>First day of the month embossed on the card (MM/YY). The card is valid to the end of that month.</summary>
    public DateOnly ExpiryMonth { get; }

    public CardLimits Limits { get; private set; }
    public CardStatus Status { get; private set; }
    public DateTimeOffset IssuedAt { get; }
    public Guid? ReplacedBy { get; private set; }
    public IReadOnlyList<StatusChange> History => _history;

    public void Activate(DateTimeOffset at) =>
        Transition(CardStatus.Active, "Activated by cardholder", at, CardStatus.Issued);

    public void Freeze(string reason, DateTimeOffset at) =>
        Transition(CardStatus.Frozen, reason, at, CardStatus.Active);

    // Cardholders often find a card soon after reporting it lost, so unfreezing also lifts a block.
    public void Unfreeze(DateTimeOffset at) =>
        Transition(CardStatus.Active, "Unfrozen by cardholder", at, CardStatus.Frozen, CardStatus.Blocked);

    public void Block(string reason, DateTimeOffset at) =>
        Transition(CardStatus.Blocked, reason, at, CardStatus.Issued, CardStatus.Active, CardStatus.Frozen);

    public void Close(string reason, DateTimeOffset at) =>
        Transition(CardStatus.Closed, reason, at,
            CardStatus.Issued, CardStatus.Active, CardStatus.Frozen, CardStatus.Blocked);

    public void MarkReplaced(Guid replacementId, DateTimeOffset at)
    {
        Close($"Replaced by card {replacementId}", at);
        ReplacedBy = replacementId;
    }

    public void ChangeLimits(CardLimits limits)
    {
        if (limits.PerTransaction <= 0 || limits.DailyAtm < 0 || limits.CreditLimit < 0)
        {
            throw new CardException(CardErrorCode.InvalidRequest, "Limits must be positive");
        }

        Limits = limits;
    }

    private void Transition(CardStatus to, string reason, DateTimeOffset at, params CardStatus[] allowedFrom)
    {
        if (!allowedFrom.Contains(Status))
        {
            throw new CardException(CardErrorCode.InvalidTransition, $"Cannot move a card from {Status} to {to}");
        }

        _history.Add(new StatusChange(Status, to, reason, at));
        Status = to;
    }
}

public sealed record IssueCardRequest(string AccountNumber, string CardholderName, CardProduct Product, decimal? CreditLimit);

public sealed record IssuedCard(Card Card, string MaskedPan);

/// <summary>Port: card storage.</summary>
public interface ICardStore
{
    void Save(Card card);
    Card? Find(Guid id);
    Card? FindByToken(string token);
    IReadOnlyList<Card> ForAccount(string accountNumber);
    long NextSequence();
}

/// <summary>Port: the PAN vault. The only component that ever holds a clear PAN.</summary>
public interface IPanVault
{
    string Tokenise(string pan);
    string? FindToken(string pan);
}

public sealed class CardIssuingService(ICardStore cards, IPanVault vault, TimeProvider time)
{
    /// <summary>Synthetic BINs in the 9xxxxx range: never routable on a real card network.</summary>
    public const string DebitBin = "999901";
    public const string CreditBin = "999902";

    public const int ValidityYears = 4;
    public const int MaxEmbossedNameLength = 26;

    public static readonly IReadOnlyList<string> DefaultBlockedCategories = ["7995"]; // betting and casino gambling

    public IssuedCard Issue(IssueCardRequest request)
    {
        if (request.AccountNumber is null || request.AccountNumber.Length != 10 || !request.AccountNumber.All(char.IsAsciiDigit))
        {
            throw new CardException(CardErrorCode.InvalidRequest, "accountNumber must be 10 digits");
        }

        var name = request.CardholderName?.Trim() ?? "";
        if (name.Length == 0 || name.Length > MaxEmbossedNameLength)
        {
            throw new CardException(CardErrorCode.InvalidRequest,
                $"cardholderName must be 1-{MaxEmbossedNameLength} characters (embossing limit)");
        }

        var limits = request.Product switch
        {
            CardProduct.DebitClassic => new CardLimits(2_500m, 500m, 0m, DefaultBlockedCategories),
            CardProduct.CreditPlatinum => new CardLimits(10_000m, 300m, CreditLimit(request.CreditLimit), DefaultBlockedCategories),
            _ => throw new CardException(CardErrorCode.InvalidRequest, "Unknown product"),
        };

        var bin = request.Product == CardProduct.DebitClassic ? DebitBin : CreditBin;
        var body = bin + cards.NextSequence().ToString("D9");
        var pan = body + Luhn.CheckDigit(body);
        var token = vault.Tokenise(pan);

        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var expiry = new DateOnly(today.Year + ValidityYears, today.Month, 1);

        var card = new Card(Guid.NewGuid(), token, pan[^4..], request.AccountNumber, name.ToUpperInvariant(),
            request.Product, expiry, limits, now);
        cards.Save(card);
        return new IssuedCard(card, PanFormat.Mask(pan));
    }

    public Card Get(Guid id) =>
        cards.Find(id) ?? throw new CardException(CardErrorCode.NotFound, $"Card {id} not found");

    public Card Activate(Guid id) => Change(id, c => c.Activate(time.GetUtcNow()));

    public Card Freeze(Guid id, string? reason) =>
        Change(id, c => c.Freeze(string.IsNullOrWhiteSpace(reason) ? "Frozen by cardholder" : reason, time.GetUtcNow()));

    public Card Unfreeze(Guid id) => Change(id, c => c.Unfreeze(time.GetUtcNow()));

    public Card Block(Guid id, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new CardException(CardErrorCode.InvalidRequest, "A block needs a reason (LOST, STOLEN, FRAUD)");
        }

        return Change(id, c => c.Block(reason, time.GetUtcNow()));
    }

    /// <summary>Issues a new card number on the same account and closes the old card.</summary>
    public IssuedCard Replace(Guid id)
    {
        var old = Get(id);
        if (old.Status == CardStatus.Closed)
        {
            throw new CardException(CardErrorCode.Conflict, "A closed card cannot be replaced");
        }

        var replacement = Issue(new IssueCardRequest(old.AccountNumber, old.CardholderName, old.Product,
            old.Product == CardProduct.CreditPlatinum ? old.Limits.CreditLimit : null));
        old.MarkReplaced(replacement.Card.Id, time.GetUtcNow());
        cards.Save(old);
        return replacement;
    }

    private Card Change(Guid id, Action<Card> change)
    {
        var card = Get(id);
        change(card);
        cards.Save(card);
        return card;
    }

    private static decimal CreditLimit(decimal? requested)
    {
        if (requested is null or < 500m or > 50_000m)
        {
            throw new CardException(CardErrorCode.InvalidRequest, "creditLimit must be between 500 and 50,000");
        }

        return decimal.Round(requested.Value, 2, MidpointRounding.ToZero);
    }
}
