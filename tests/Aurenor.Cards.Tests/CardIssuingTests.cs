using Aurenor.Cards.Domain;

namespace Aurenor.Cards.Tests;

public class LuhnTests
{
    [Theory]
    [InlineData("79927398713", true)]
    [InlineData("79927398710", false)]
    [InlineData("9999010001000013", false)]
    [InlineData("", false)]
    [InlineData("12a4", false)]
    public void ValidatesCheckDigit(string number, bool expected) => Assert.Equal(expected, Luhn.IsValid(number));

    [Fact]
    public void ComputesCheckDigit() => Assert.Equal(3, Luhn.CheckDigit("7992739871"));

    [Fact]
    public void MasksAllButFirstSixAndLastFour() =>
        Assert.Equal("999901******1234", PanFormat.Mask("9999010000001234"));
}

public class CardIssuingTests
{
    private readonly CardsFixture _f = new();

    [Fact]
    public void IssuesDebitCardOnSyntheticBinWithValidPanAndOpaqueToken()
    {
        var issued = _f.Issuing.Issue(new IssueCardRequest(CardsFixture.DebitAccount, "Maya Lindqvist", CardProduct.DebitClassic, null));

        Assert.StartsWith(CardIssuingService.DebitBin, issued.MaskedPan);
        Assert.EndsWith(issued.Card.Last4, issued.MaskedPan);
        Assert.Equal(16, issued.Card.Token.Length);
        Assert.StartsWith("9", issued.Card.Token);
        Assert.False(Luhn.IsValid(issued.Card.Token));
        Assert.Equal(CardStatus.Issued, issued.Card.Status);
        Assert.Equal("MAYA LINDQVIST", issued.Card.CardholderName);
    }

    [Fact]
    public void ExpiresFourYearsLaterInTheSameMonth()
    {
        var card = _f.Issuing.Issue(new IssueCardRequest(CardsFixture.DebitAccount, "Maya Lindqvist", CardProduct.DebitClassic, null)).Card;

        Assert.Equal(new DateOnly(2030, 3, 1), card.ExpiryMonth);
    }

    [Fact]
    public void EachCardGetsADistinctToken()
    {
        var a = _f.Issuing.Issue(new IssueCardRequest(CardsFixture.DebitAccount, "A Holder", CardProduct.DebitClassic, null)).Card;
        var b = _f.Issuing.Issue(new IssueCardRequest(CardsFixture.DebitAccount, "A Holder", CardProduct.DebitClassic, null)).Card;

        Assert.NotEqual(a.Token, b.Token);
    }

    [Theory]
    [InlineData("400100310", "Maya Lindqvist")]
    [InlineData("4001003101", "")]
    [InlineData("4001003101", "Bartholomew Featherstonehaugh Jr")]
    public void RejectsInvalidRequests(string account, string name)
    {
        var e = Assert.Throws<CardException>(() =>
            _f.Issuing.Issue(new IssueCardRequest(account, name, CardProduct.DebitClassic, null)));
        Assert.Equal(CardErrorCode.InvalidRequest, e.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(100)]
    [InlineData(75000)]
    public void CreditCardNeedsALimitInRange(int? limit)
    {
        var e = Assert.Throws<CardException>(() =>
            _f.Issuing.Issue(new IssueCardRequest("4001003199", "Tomas Okafor", CardProduct.CreditPlatinum, limit)));
        Assert.Equal(CardErrorCode.InvalidRequest, e.Code);
    }
}

public class CardLifecycleTests
{
    private readonly CardsFixture _f = new();

    [Fact]
    public void ActivatesFreezesAndUnfreezes()
    {
        var card = _f.ActiveDebitCard();

        _f.Issuing.Freeze(card.Id, "Misplaced wallet");
        Assert.Equal(CardStatus.Frozen, _f.Issuing.Get(card.Id).Status);

        _f.Issuing.Unfreeze(card.Id);
        Assert.Equal(CardStatus.Active, _f.Issuing.Get(card.Id).Status);
        Assert.Equal(3, card.History.Count);
    }

    [Fact]
    public void BlockedCardCannotBeActivatedOrFrozen()
    {
        var card = _f.ActiveDebitCard();
        _f.Issuing.Block(card.Id, "STOLEN");

        Assert.Equal(CardErrorCode.InvalidTransition,
            Assert.Throws<CardException>(() => _f.Issuing.Activate(card.Id)).Code);
        Assert.Equal(CardErrorCode.InvalidTransition,
            Assert.Throws<CardException>(() => _f.Issuing.Freeze(card.Id, null)).Code);
    }

    [Fact]
    public void BlockNeedsAReason() =>
        Assert.Equal(CardErrorCode.InvalidRequest,
            Assert.Throws<CardException>(() => _f.Issuing.Block(_f.ActiveDebitCard().Id, " ")).Code);

    [Fact]
    public void ReplacementClosesTheOldCardAndIssuesANewNumber()
    {
        var old = _f.ActiveDebitCard();
        _f.Issuing.Block(old.Id, "LOST");

        var replacement = _f.Issuing.Replace(old.Id);

        Assert.Equal(CardStatus.Closed, _f.Issuing.Get(old.Id).Status);
        Assert.Equal(replacement.Card.Id, _f.Issuing.Get(old.Id).ReplacedBy);
        Assert.NotEqual(old.Token, replacement.Card.Token);
        Assert.Equal(CardStatus.Issued, replacement.Card.Status);
        Assert.Equal(CardErrorCode.Conflict, Assert.Throws<CardException>(() => _f.Issuing.Replace(old.Id)).Code);
    }

    [Fact]
    public void UnknownCardIsNotFound() =>
        Assert.Equal(CardErrorCode.NotFound, Assert.Throws<CardException>(() => _f.Issuing.Get(Guid.NewGuid())).Code);
}
