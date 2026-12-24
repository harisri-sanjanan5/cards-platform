using System.Globalization;

namespace Aurenor.Cards.Domain;

public enum DisputeReason
{
    /// <summary>Network reason 10.4: fraud, card not present.</summary>
    FraudCardNotPresent,
    /// <summary>Network reason 13.1: merchandise or services not received.</summary>
    MerchandiseNotReceived,
    /// <summary>Network reason 12.6: duplicate processing.</summary>
    DuplicateProcessing,
    /// <summary>Network reason 13.3: not as described or defective.</summary>
    NotAsDescribed,
}

public enum DisputeStatus
{
    Open,
    ProvisionalCredit,
    Won,
    Lost,
}

public enum DisputeOutcome
{
    Won,
    Lost,
}

public sealed record DisputeEvent(string Event, string Detail, DateTimeOffset At);

/// <summary>A status update for a chargeback, sent by the card network.</summary>
public sealed record NetworkUpdate(Guid DisputeId, string NetworkCaseId, string Status);

public sealed record OpenDisputeRequest(Guid AuthorisationId, decimal Amount, DisputeReason Reason, string? Narrative);

public sealed class Dispute
{
    private readonly List<DisputeEvent> _events = new();

    public Dispute(Guid id, Guid authorisationId, Guid cardId, decimal amount, DisputeReason reason, string narrative,
        DateOnly openedOn, DateOnly provisionalCreditDue, DateTimeOffset at)
    {
        Id = id;
        AuthorisationId = authorisationId;
        CardId = cardId;
        Amount = amount;
        Reason = reason;
        Narrative = narrative;
        OpenedOn = openedOn;
        ProvisionalCreditDue = provisionalCreditDue;
        Status = DisputeStatus.Open;
        _events.Add(new DisputeEvent("OPENED",
            $"{NetworkReasonCodeFor(reason)} for {amount.ToString("0.00", CultureInfo.InvariantCulture)}", at));
    }

    public Guid Id { get; }
    public Guid AuthorisationId { get; }
    public Guid CardId { get; }
    public decimal Amount { get; }
    public DisputeReason Reason { get; }
    public string NetworkReasonCode => NetworkReasonCodeFor(Reason);
    public string Narrative { get; }
    public DateOnly OpenedOn { get; }

    /// <summary>Regulation E: provisional credit within 10 business days if the investigation is not finished.</summary>
    public DateOnly ProvisionalCreditDue { get; }

    public DisputeStatus Status { get; private set; }
    public string? NetworkCaseId { get; private set; }
    public IReadOnlyList<DisputeEvent> Events => _events;

    public void IssueProvisionalCredit(DateTimeOffset at)
    {
        if (Status != DisputeStatus.Open)
        {
            throw new CardException(CardErrorCode.InvalidTransition, $"Provisional credit needs an open dispute, not {Status}");
        }

        Status = DisputeStatus.ProvisionalCredit;
        _events.Add(new DisputeEvent("PROVISIONAL_CREDIT", Amount.ToString("0.00", CultureInfo.InvariantCulture), at));
    }

    public void Resolve(DisputeOutcome outcome, string note, DateTimeOffset at)
    {
        if (Status is DisputeStatus.Won or DisputeStatus.Lost)
        {
            throw new CardException(CardErrorCode.InvalidTransition, $"Dispute is already {Status}");
        }

        Status = outcome == DisputeOutcome.Won ? DisputeStatus.Won : DisputeStatus.Lost;
        _events.Add(new DisputeEvent(Status == DisputeStatus.Won ? "WON" : "LOST", note, at));
    }

    public void RecordNetworkCase(string caseId, string detail, DateTimeOffset at)
    {
        NetworkCaseId = caseId;
        _events.Add(new DisputeEvent("NETWORK", detail, at));
    }

    public static string NetworkReasonCodeFor(DisputeReason reason) => reason switch
    {
        DisputeReason.FraudCardNotPresent => "10.4",
        DisputeReason.MerchandiseNotReceived => "13.1",
        DisputeReason.DuplicateProcessing => "12.6",
        DisputeReason.NotAsDescribed => "13.3",
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}

/// <summary>Port: dispute storage.</summary>
public interface IDisputeStore
{
    void Save(Dispute dispute);
    Dispute? Find(Guid id);
    IReadOnlyList<Dispute> ForAuthorisation(Guid authorisationId);
}

public sealed class DisputeService(IDisputeStore disputes, IAuthorisationStore authorisations, TimeProvider time)
{
    /// <summary>Days after the transaction within which the cardholder may dispute it (network rule).</summary>
    public const int FilingWindowDays = 120;

    public const int ProvisionalCreditBusinessDays = 10;

    public Dispute Open(OpenDisputeRequest request)
    {
        var authorisation = authorisations.Find(request.AuthorisationId)
            ?? throw new CardException(CardErrorCode.NotFound, $"Authorisation {request.AuthorisationId} not found");
        if (!authorisation.Approved || authorisation.CardId is null)
        {
            throw new CardException(CardErrorCode.InvalidRequest, "Only approved transactions can be disputed");
        }

        if (request.Amount <= 0 || decimal.Round(request.Amount, 2) != request.Amount)
        {
            throw new CardException(CardErrorCode.InvalidRequest, "amount must be positive with at most two decimals");
        }

        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var transactionDate = DateOnly.FromDateTime(authorisation.At.UtcDateTime);
        if (today.DayNumber - transactionDate.DayNumber > FilingWindowDays)
        {
            throw new CardException(CardErrorCode.InvalidRequest,
                $"The {FilingWindowDays}-day dispute window for this transaction has passed");
        }

        var dispute = new Dispute(Guid.NewGuid(), authorisation.Id, authorisation.CardId.Value, request.Amount,
            request.Reason, request.Narrative ?? "", today, BusinessDays.Add(today, ProvisionalCreditBusinessDays), now);
        disputes.Save(dispute);
        return dispute;
    }

    public Dispute Get(Guid id) =>
        disputes.Find(id) ?? throw new CardException(CardErrorCode.NotFound, $"Dispute {id} not found");

    public Dispute IssueProvisionalCredit(Guid id) => Change(id, d => d.IssueProvisionalCredit(time.GetUtcNow()));

    public Dispute Resolve(Guid id, DisputeOutcome outcome, string? note) =>
        Change(id, d => d.Resolve(outcome, string.IsNullOrWhiteSpace(note) ? "Decision recorded" : note, time.GetUtcNow()));

    public Dispute ApplyNetworkUpdate(NetworkUpdate update)
    {
        var now = time.GetUtcNow();
        return Change(update.DisputeId, d =>
        {
            switch (update.Status.ToUpperInvariant())
            {
                case "ACCEPTED":
                    d.RecordNetworkCase(update.NetworkCaseId, "Merchant accepted the chargeback", now);
                    d.Resolve(DisputeOutcome.Won, "Chargeback accepted by merchant", now);
                    break;
                case "REPRESENTED":
                    d.RecordNetworkCase(update.NetworkCaseId, "Merchant representment received", now);
                    break;
                case "DECLINED":
                    d.RecordNetworkCase(update.NetworkCaseId, "Network declined the chargeback", now);
                    d.Resolve(DisputeOutcome.Lost, "Chargeback declined by network", now);
                    break;
                default:
                    throw new CardException(CardErrorCode.InvalidRequest, $"Unknown network status '{update.Status}'");
            }
        });
    }

    private Dispute Change(Guid id, Action<Dispute> change)
    {
        var dispute = Get(id);
        change(dispute);
        disputes.Save(dispute);
        return dispute;
    }
}
