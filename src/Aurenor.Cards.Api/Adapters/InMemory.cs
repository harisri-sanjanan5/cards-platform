using System.Collections.Concurrent;
using System.Security.Cryptography;
using Aurenor.Cards.Domain;

namespace Aurenor.Cards.Api.Adapters;

public sealed class InMemoryCardStore : ICardStore
{
    private readonly ConcurrentDictionary<Guid, Card> _cards = new();
    private long _sequence = 100_000;

    public void Save(Card card) => _cards[card.Id] = card;

    public Card? Find(Guid id) => _cards.GetValueOrDefault(id);

    public Card? FindByToken(string token) => _cards.Values.FirstOrDefault(c => c.Token == token);

    public IReadOnlyList<Card> ForAccount(string accountNumber) =>
        _cards.Values.Where(c => c.AccountNumber == accountNumber).OrderBy(c => c.IssuedAt).ToList();

    public long NextSequence() => Interlocked.Increment(ref _sequence);
}

/// <summary>
/// Demo vault. Production uses the bank's HSM-backed tokenisation service; this keeps PANs in process memory.
/// Tokens are 16 digits starting with 9 and deliberately fail the Luhn check, so a token can never pass as a PAN.
/// </summary>
public sealed class InMemoryPanVault : IPanVault
{
    private readonly ConcurrentDictionary<string, string> _tokenByPan = new();
    private readonly ConcurrentDictionary<string, string> _panByToken = new();

    public string Tokenise(string pan)
    {
        if (!Luhn.IsValid(pan))
        {
            throw new CardException(CardErrorCode.InvalidRequest, "Not a valid card number");
        }

        return _tokenByPan.GetOrAdd(pan, p =>
        {
            while (true)
            {
                var body = "9" + RandomNumberGenerator.GetInt32(0, 100_000_000).ToString("D8")
                               + RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
                var token = body + (Luhn.CheckDigit(body) + 1) % 10;
                if (_panByToken.TryAdd(token, p))
                {
                    return token;
                }
            }
        });
    }

    public string? FindToken(string pan) => _tokenByPan.GetValueOrDefault(pan);
}

public sealed class InMemoryAuthorisationStore : IAuthorisationStore
{
    private readonly ConcurrentDictionary<Guid, Authorisation> _authorisations = new();

    public void Save(Authorisation authorisation) => _authorisations[authorisation.Id] = authorisation;

    public Authorisation? Find(Guid id) => _authorisations.GetValueOrDefault(id);

    public IReadOnlyList<Authorisation> ForCard(Guid cardId) =>
        _authorisations.Values.Where(a => a.CardId == cardId).OrderBy(a => a.At).ToList();
}

public sealed class InMemoryDisputeStore : IDisputeStore
{
    private readonly ConcurrentDictionary<Guid, Dispute> _disputes = new();

    public void Save(Dispute dispute) => _disputes[dispute.Id] = dispute;

    public Dispute? Find(Guid id) => _disputes.GetValueOrDefault(id);

    public IReadOnlyList<Dispute> ForAuthorisation(Guid authorisationId) =>
        _disputes.Values.Where(d => d.AuthorisationId == authorisationId).ToList();
}

/// <summary>Synthetic deposit balances standing in for core-ledger.</summary>
public sealed class StubAccountBalances : IAccountBalances
{
    private readonly ConcurrentDictionary<string, decimal> _balances = new(new Dictionary<string, decimal>
    {
        ["4001003101"] = 2_840.15m,
        ["4001003102"] = 615.40m,
        ["4001003103"] = 12_900.00m,
    });

    public decimal? AvailableBalance(string accountNumber) =>
        _balances.TryGetValue(accountNumber, out var balance) ? balance : null;
}
