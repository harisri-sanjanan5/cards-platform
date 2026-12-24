# AGENTS.md

Rules for AI coding agents working in `cards-platform`, Aurenor Bank's card issuing, authorisation and disputes
service. It decides in milliseconds whether a cardholder's purchase goes through, and it is in **PCI DSS scope**: a
full card number (PAN) must never leave the vault.

## What an agent may do

- Pick up issues labelled `agent-ready`. One issue per branch (`agent/<issue>-<slug>`), one branch per PR.
- Change code, tests and docs needed for the issue. Record design decisions as ADRs under `docs/adr/`.
- Add adapters behind the domain ports (`ICardStore`, `IPanVault`, `IAuthorisationStore`, `IDisputeStore`,
  `IAccountBalances`).

## What an agent must not do

- Merge, approve or dismiss reviews; push to `main`; force-push.
- Write a full PAN to logs, exceptions, API responses, test output or files. Use `PanFormat.Mask` or the token.
- Read or return a PAN anywhere outside `IPanVault` implementations.
- Approve an authorisation that a rule should decline to make a test pass, or reorder the decline checks without an
  ADR (the order decides which ISO 8583 response code the merchant sees).
- Move a card out of `Blocked` or `Closed`. Lost, stolen and fraud blocks end in a replacement card.
- Use `double` or `float` for money, or round without an explicit `MidpointRounding`.
- Use real BINs, card numbers or cardholder names. Synthetic BINs are `999901` (debit) and `999902` (credit).
- Modify `.github/workflows`, `CODEOWNERS` or this file unless the issue explicitly asks for it.

## Build and verify

```bash
dotnet test Aurenor.Cards.sln                       # domain + API tests
dotnet run --project src/Aurenor.Cards.Api          # :8084, Swagger UI at /swagger
docker build -t cards-platform .
```

## Code map

| Path | Responsibility | Framework? |
|---|---|---|
| `src/Aurenor.Cards.Domain/Cards.cs` | Card lifecycle and issuing (BIN, Luhn, expiry, limits) | No |
| `src/Aurenor.Cards.Domain/Authorisations.cs` | Authorisation engine and ISO 8583 response codes | No |
| `src/Aurenor.Cards.Domain/Disputes.cs` | Chargebacks: reason codes, filing window, Reg E provisional credit | No |
| `src/Aurenor.Cards.Api/Adapters` | In-memory stores, PAN vault, network feed parser | ASP.NET Core |
| `src/Aurenor.Cards.Api/Endpoints.cs` | Minimal API endpoints and problem responses | ASP.NET Core |
| `tests/Aurenor.Cards.Tests` | xUnit domain tests (fixed clock) and API tests (`WebApplicationFactory`) | |

## Domain conventions

- Decline checks run in this order: card status, currency, expiry, merchant category, per-transaction limit,
  daily ATM limit, funds. The first failing check sets the response code.
- A card is valid **through the last day** of its embossed expiry month.
- Approved authorisations are holds against open-to-buy until clearing (not yet implemented).
- Time comes from the injected `TimeProvider`; tests use `FixedTimeProvider`.
