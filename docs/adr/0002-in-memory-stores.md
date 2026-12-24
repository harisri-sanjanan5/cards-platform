# ADR 0002: In-memory stores for the demo

- Status: Accepted (to be superseded)
- Date: 2026-08-11

## Context

The service is used for product demos and agent-assisted development. A database would add setup without changing
any rule.

## Decision

All stores are in-memory adapters behind domain ports, registered as singletons.

## Consequences

- Restarting the service forgets every card, authorisation and dispute.
- Persistence (and holds that survive restarts) is part of the clearing and settlement work.
