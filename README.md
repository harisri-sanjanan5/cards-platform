# cards-platform

Card issuing, authorisation and disputes for **Aurenor Bank, N.A.** (a fictional bank).

| Capability | What it does |
|---|---|
| **Issuing** | Issues debit and credit cards on synthetic BINs, with Luhn-valid PANs held only in a vault and a token everywhere else |
| **Lifecycle** | Activate, freeze and unfreeze in the app, block as lost or stolen, replace |
| **Authorisation** | Real-time approve or decline with ISO 8583 response codes: status, expiry, merchant category, limits, open-to-buy |
| **Disputes** | Chargebacks with network reason codes, the 120-day filing window, Reg E provisional credit deadlines and the card network's status feed |

> All data is synthetic. BINs `999901` and `999902` are outside any real card network's ranges.

## Architecture

```mermaid
flowchart LR
    net[Card network<br/>authorisations, chargeback feed] --> api[Aurenor.Cards.Api<br/>minimal API]
    app[Mobile app / contact centre] --> api
    api --> dom[Aurenor.Cards.Domain<br/>issuing, authorisation, disputes]
    dom -->|IPanVault| vault[(PAN vault)]
    dom -->|ICardStore, IAuthorisationStore, IDisputeStore| store[(in-memory stores)]
    dom -->|IAccountBalances| ledger[core-ledger balances<br/>stubbed]
```

The domain project has no package references. Storage is in memory for the demo (see [ADR 0002](docs/adr/0002-in-memory-stores.md)).

## Run it

```bash
dotnet test Aurenor.Cards.sln
dotnet run --project src/Aurenor.Cards.Api           # http://localhost:8084/swagger
```

### Try the API

```bash
# Issue and activate a debit card on account 4001003101 (available balance 2,840.15)
CARD=$(curl -s -XPOST localhost:8084/api/v1/cards -H 'Content-Type: application/json' \
  -d '{"accountNumber":"4001003101","cardholderName":"Maya Lindqvist","product":"DebitClassic"}')
ID=$(echo "$CARD" | jq -r .id); TOKEN=$(echo "$CARD" | jq -r .token)
curl -s -XPOST localhost:8084/api/v1/cards/$ID/activation

# Authorise a purchase
curl -s -XPOST localhost:8084/api/v1/authorisations -H 'Content-Type: application/json' -d "{
  \"cardToken\":\"$TOKEN\",\"amount\":42.50,\"currency\":\"USD\",\"merchantCategoryCode\":\"5411\",
  \"merchantName\":\"Halverson Grocers #12\",\"merchantCountry\":\"US\",\"channel\":\"Pos\"}"
```

| Endpoint | Purpose |
|---|---|
| `POST /api/v1/cards`, `GET /{id}` | Issue, view (masked PAN shown once, at issue) |
| `POST /{id}/activation`, `/freeze`, `/unfreeze`, `/block`, `/replacement` | Lifecycle |
| `GET /{id}/available`, `GET /{id}/authorisations` | Open-to-buy and authorisation history |
| `POST /api/v1/authorisations`, `GET /{id}` | Authorise (by token or PAN) |
| `POST /api/v1/disputes`, `GET /{id}`, `POST /{id}/provisional-credit`, `POST /{id}/decision` | Disputes |
| `POST /api/v1/network/dispute-notifications` | Card network chargeback status feed |

### Response codes

| Code | Meaning | When |
|---|---|---|
| `00` | Approved | |
| `05` | Do not honour | Card frozen or not yet activated |
| `14` | Invalid card | Unknown token or PAN |
| `51` | Insufficient funds | Over open-to-buy |
| `54` | Expired card | After the expiry month |
| `57` | Not permitted | Blocked merchant category or currency |
| `61` | Exceeds limit | Per-transaction or daily ATM limit |
| `62` | Restricted card | Blocked (lost, stolen, fraud) or closed |

## Synthetic reference data

| Item | Value |
|---|---|
| Debit accounts (stubbed balances) | `4001003101` 2,840.15 · `4001003102` 615.40 · `4001003103` 12,900.00 |
| BINs | `999901` debit, `999902` credit |
| Default blocked merchant category | `7995` (betting) |
| Samples | [`samples/`](samples) |

## Repository conventions

- [AGENTS.md](AGENTS.md): rules for AI coding agents, including PAN handling.
- [CONTRIBUTING.md](CONTRIBUTING.md): branch, PR and review workflow.
- [docs/adr](docs/adr): architecture decisions.
