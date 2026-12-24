using Aurenor.Cards.Api.Adapters;
using Aurenor.Cards.Domain;

namespace Aurenor.Cards.Tests;

public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Domain services wired to in-memory adapters and a controllable clock.</summary>
public sealed class CardsFixture
{
    /// <summary>A Monday, so business-day arithmetic is easy to read in tests.</summary>
    public static readonly DateTimeOffset Start = new(2026, 3, 2, 14, 30, 0, TimeSpan.Zero);

    public const string DebitAccount = "4001003101"; // available 2,840.15 in StubAccountBalances

    public CardsFixture()
    {
        Clock = new FixedTimeProvider(Start);
        Cards = new InMemoryCardStore();
        Vault = new InMemoryPanVault();
        AuthorisationLog = new InMemoryAuthorisationStore();
        Issuing = new CardIssuingService(Cards, Vault, Clock);
        Authorisations = new AuthorisationService(Cards, Vault, AuthorisationLog, new StubAccountBalances(), Clock);
        Disputes = new DisputeService(new InMemoryDisputeStore(), AuthorisationLog, Clock);
    }

    public FixedTimeProvider Clock { get; }
    public InMemoryCardStore Cards { get; }
    public InMemoryPanVault Vault { get; }
    public InMemoryAuthorisationStore AuthorisationLog { get; }
    public CardIssuingService Issuing { get; }
    public AuthorisationService Authorisations { get; }
    public DisputeService Disputes { get; }

    public Card ActiveDebitCard()
    {
        var card = Issuing.Issue(new IssueCardRequest(DebitAccount, "Maya Lindqvist", CardProduct.DebitClassic, null)).Card;
        return Issuing.Activate(card.Id);
    }

    public Card ActiveCreditCard(decimal limit)
    {
        var card = Issuing.Issue(new IssueCardRequest("4001003199", "Tomas Okafor", CardProduct.CreditPlatinum, limit)).Card;
        return Issuing.Activate(card.Id);
    }

    public static AuthorisationRequest Purchase(Card card, decimal amount, string mcc = "5411",
        Channel channel = Channel.Pos, string currency = "USD") =>
        new(card.Token, null, amount, currency, mcc, "Halverson Grocers #12", "US", channel);
}
