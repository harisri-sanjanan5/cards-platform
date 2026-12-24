# ADR 0003: Order of authorisation checks

- Status: Accepted
- Date: 2026-08-25

## Context

Several checks can fail for the same request. The merchant and the cardholder see only one response code, and
fraud teams rely on it: a stolen card must answer `62`, not `51`, even if it is also out of funds.

## Decision

Checks run in a fixed order and the first failure decides the code:

1. Card status (`62` blocked or closed, `05` frozen or not activated)
2. Currency (`57`)
3. Expiry (`54`)
4. Merchant category (`57`)
5. Per-transaction limit (`61`)
6. Daily ATM limit (`61`, ATM only)
7. Open-to-buy (`51`)

## Consequences

Changing the order changes what merchants and fraud systems see, so it needs a new ADR and a cards-risk review.
