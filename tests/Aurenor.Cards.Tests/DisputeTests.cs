using Aurenor.Cards.Domain;

namespace Aurenor.Cards.Tests;

public class DisputeTests
{
    private readonly CardsFixture _f = new();

    private Authorisation ApprovedPurchase(decimal amount = 129.99m) =>
        _f.Authorisations.Authorise(CardsFixture.Purchase(_f.ActiveDebitCard(), amount, mcc: "5732"));

    [Fact]
    public void OpensDisputeWithProvisionalCreditDueInTenBusinessDays()
    {
        var purchase = ApprovedPurchase();

        var dispute = _f.Disputes.Open(new OpenDisputeRequest(purchase.Id, 129.99m, DisputeReason.MerchandiseNotReceived, "Never delivered"));

        Assert.Equal(DisputeStatus.Open, dispute.Status);
        Assert.Equal("13.1", dispute.NetworkReasonCode);
        Assert.Equal(new DateOnly(2026, 3, 2), dispute.OpenedOn);
        Assert.Equal(new DateOnly(2026, 3, 16), dispute.ProvisionalCreditDue);
    }

    [Fact]
    public void BusinessDaysSkipWeekends()
    {
        Assert.Equal(new DateOnly(2026, 3, 9), BusinessDays.Add(new DateOnly(2026, 3, 6), 1)); // Friday -> Monday
        Assert.Equal(new DateOnly(2026, 3, 9), BusinessDays.Add(new DateOnly(2026, 3, 7), 1)); // Saturday -> Monday
    }

    [Fact]
    public void DeclinedTransactionCannotBeDisputed()
    {
        var declined = _f.Authorisations.Authorise(CardsFixture.Purchase(_f.ActiveDebitCard(), 9_000m));

        Assert.Equal(CardErrorCode.InvalidRequest, Assert.Throws<CardException>(() =>
            _f.Disputes.Open(new OpenDisputeRequest(declined.Id, 10m, DisputeReason.FraudCardNotPresent, null))).Code);
    }

    [Fact]
    public void FilingWindowIs120Days()
    {
        var purchase = ApprovedPurchase();

        _f.Clock.Now = CardsFixture.Start.AddDays(120);
        Assert.NotNull(_f.Disputes.Open(new OpenDisputeRequest(purchase.Id, 10m, DisputeReason.NotAsDescribed, null)));

        _f.Clock.Now = CardsFixture.Start.AddDays(121);
        Assert.Equal(CardErrorCode.InvalidRequest, Assert.Throws<CardException>(() =>
            _f.Disputes.Open(new OpenDisputeRequest(purchase.Id, 10m, DisputeReason.NotAsDescribed, null))).Code);
    }

    [Fact]
    public void ProvisionalCreditThenDecision()
    {
        var dispute = _f.Disputes.Open(new OpenDisputeRequest(ApprovedPurchase().Id, 129.99m, DisputeReason.FraudCardNotPresent, null));

        _f.Disputes.IssueProvisionalCredit(dispute.Id);
        var resolved = _f.Disputes.Resolve(dispute.Id, DisputeOutcome.Won, "Merchant could not show 3DS authentication");

        Assert.Equal(DisputeStatus.Won, resolved.Status);
        Assert.Equal(new[] { "OPENED", "PROVISIONAL_CREDIT", "WON" }, resolved.Events.Select(e => e.Event).ToArray());
        Assert.Equal(CardErrorCode.InvalidTransition, Assert.Throws<CardException>(() =>
            _f.Disputes.Resolve(dispute.Id, DisputeOutcome.Lost, null)).Code);
    }

    [Fact]
    public void NetworkUpdatesMoveTheDispute()
    {
        var accepted = _f.Disputes.Open(new OpenDisputeRequest(ApprovedPurchase().Id, 50m, DisputeReason.DuplicateProcessing, null));
        var represented = _f.Disputes.Open(new OpenDisputeRequest(ApprovedPurchase().Id, 50m, DisputeReason.NotAsDescribed, null));

        _f.Disputes.ApplyNetworkUpdate(new NetworkUpdate(accepted.Id, "NC-88120", "accepted"));
        _f.Disputes.ApplyNetworkUpdate(new NetworkUpdate(represented.Id, "NC-88121", "REPRESENTED"));

        Assert.Equal(DisputeStatus.Won, _f.Disputes.Get(accepted.Id).Status);
        Assert.Equal("NC-88120", _f.Disputes.Get(accepted.Id).NetworkCaseId);
        Assert.Equal(DisputeStatus.Open, _f.Disputes.Get(represented.Id).Status);
        Assert.Equal(CardErrorCode.InvalidRequest, Assert.Throws<CardException>(() =>
            _f.Disputes.ApplyNetworkUpdate(new NetworkUpdate(represented.Id, "NC-88121", "MAYBE"))).Code);
    }
}
