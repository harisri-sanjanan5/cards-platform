# ADR 0001: Tokens everywhere, PANs only in the vault

- Status: Accepted
- Date: 2026-08-11

## Context

Everything that stores, processes or transmits a PAN is in PCI DSS scope. Keeping the PAN out of most of the
service keeps most of the service out of scope.

## Decision

- `IPanVault` is the only component that holds a PAN. Cards, authorisations and disputes reference the card by ID
  and token.
- Tokens are 16 digits starting with `9` and deliberately fail the Luhn check, so a token can never be mistaken for
  (or accepted as) a card number.
- The masked PAN (first six, last four) is returned once, at issue. Afterwards only `last4` is shown.
- Authorisation requests may carry a PAN (physical and keyed transactions); it is exchanged for a token at the edge.

## Consequences

- Logs and the authorisation history are safe to share with support, provided nothing logs the raw request.
- Production replaces the in-memory vault with the bank's HSM-backed tokenisation service behind the same port.
