using Aurenor.Cards.Domain;

namespace Aurenor.Cards.Tests;

public class AuthorisationTests
{
    private readonly CardsFixture _f = new();

    [Fact]
    public void ApprovesWithinFundsAndHoldsTheAmount()
    {
        var card = _f.ActiveDebitCard();

        var result = _f.Authorisations.Authorise(CardsFixture.Purchase(card, 42.50m));

        Assert.Equal(ResponseCodes.Approved, result.ResponseCode);
        Assert.True(result.Approved);
        Assert.Equal(6, result.ApprovalCode!.Length);
        Assert.Equal(2_797.65m, _f.Authorisations.AvailableToSpend(card));
    }

    [Fact]
    public void DeclinesInsufficientFundsAfterEarlierHolds()
    {
        var card = _f.ActiveDebitCard();
        _f.Authorisations.Authorise(CardsFixture.Purchase(card, 2_000.00m));

        var result = _f.Authorisations.Authorise(CardsFixture.Purchase(card, 900.00m));

        Assert.Equal(ResponseCodes.InsufficientFunds, result.ResponseCode);
        Assert.Null(result.ApprovalCode);
    }

    [Fact]
    public void DeclinesOverPerTransactionLimit() =>
        Assert.Equal(ResponseCodes.ExceedsWithdrawalLimit,
            _f.Authorisations.Authorise(CardsFixture.Purchase(_f.ActiveDebitCard(), 2_500.01m)).ResponseCode);

    [Fact]
    public void CreditCardUsesTheCreditLimit()
    {
        var card = _f.ActiveCreditCard(5_000m);

        Assert.True(_f.Authorisations.Authorise(CardsFixture.Purchase(card, 4_000m)).Approved);
        Assert.Equal(ResponseCodes.InsufficientFunds,
            _f.Authorisations.Authorise(CardsFixture.Purchase(card, 1_000.01m)).ResponseCode);
        Assert.Equal(1_000m, _f.Authorisations.AvailableToSpend(card));
    }

    [Fact]
    public void DeclinesBlockedMerchantCategory() =>
        Assert.Equal(ResponseCodes.NotPermitted,
            _f.Authorisations.Authorise(CardsFixture.Purchase(_f.ActiveDebitCard(), 20m, mcc: "7995")).ResponseCode);

    [Fact]
    public void DeclinesForeignCurrency() =>
        Assert.Equal(ResponseCodes.NotPermitted,
            _f.Authorisations.Authorise(CardsFixture.Purchase(_f.ActiveDebitCard(), 20m, currency: "EUR")).ResponseCode);

    [Fact]
    public void DeclinesByCardStatus()
    {
        var issuedOnly = _f.Issuing.Issue(new IssueCardRequest(CardsFixture.DebitAccount, "Maya Lindqvist", CardProduct.DebitClassic, null)).Card;
        var frozen = _f.ActiveDebitCard();
        _f.Issuing.Freeze(frozen.Id, null);
        var blocked = _f.ActiveDebitCard();
        _f.Issuing.Block(blocked.Id, "STOLEN");

        Assert.Equal(ResponseCodes.DoNotHonour, _f.Authorisations.Authorise(CardsFixture.Purchase(issuedOnly, 10m)).ResponseCode);
        Assert.Equal(ResponseCodes.DoNotHonour, _f.Authorisations.Authorise(CardsFixture.Purchase(frozen, 10m)).ResponseCode);
        Assert.Equal(ResponseCodes.RestrictedCard, _f.Authorisations.Authorise(CardsFixture.Purchase(blocked, 10m)).ResponseCode);
    }

    [Fact]
    public void DeclinesExpiredCard()
    {
        var card = _f.ActiveDebitCard(); // expires 03/30
        _f.Clock.Now = new DateTimeOffset(2030, 4, 2, 9, 0, 0, TimeSpan.Zero);

        Assert.Equal(ResponseCodes.ExpiredCard, _f.Authorisations.Authorise(CardsFixture.Purchase(card, 10m)).ResponseCode);
    }

    [Fact]
    public void UnknownTokenIsInvalidCardAndStillLogged()
    {
        var request = new AuthorisationRequest("9000000000000001", null, 10m, "USD", "5411", "Corner Shop", "US", Channel.Pos);

        var result = _f.Authorisations.Authorise(request);

        Assert.Equal(ResponseCodes.InvalidCard, result.ResponseCode);
        Assert.Null(result.CardId);
        Assert.Same(result, _f.Authorisations.Get(result.Id));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(10.001)]
    public void RejectsMalformedAmounts(double amount) =>
        Assert.Equal(CardErrorCode.InvalidRequest, Assert.Throws<CardException>(() =>
            _f.Authorisations.Authorise(CardsFixture.Purchase(_f.ActiveDebitCard(), (decimal)amount))).Code);

    [Fact]
    public void AtmWithdrawalWithinLimitsIsApproved() =>
        Assert.True(_f.Authorisations.Authorise(
            CardsFixture.Purchase(_f.ActiveDebitCard(), 200m, mcc: "6011", channel: Channel.Atm)).Approved);
}
