# Security policy

`cards-platform` is a demonstration service for a fictional bank and holds only synthetic card data.

## Reporting a vulnerability

Use **Security → Report a vulnerability** on this repository. Do not open a public issue.

## Controls in this repository

| Control | Where |
|---|---|
| CodeQL (C#) on every PR and weekly | `.github/workflows/codeql.yml` |
| Dependabot version and security updates; vulnerable package report in CI | `.github/dependabot.yml`, `ci.yml` |
| Secret scanning and push protection | Repository settings |
| Protected `main`: PR, passing checks, CODEOWNER review | Repository rulesets |
| PANs only in the vault; tokens fail Luhn so they cannot pass as PANs | `Adapters/InMemory.cs` |
| PAN masking for display (first six, last four) | `Domain/Common.cs` |
| Cryptographically secure tokens and approval codes | `RandomNumberGenerator` |
| Non-root container | `Dockerfile` |

## Known limitations (tracked as issues)

- Runs on .NET 8, which reached end of support on 10 November 2026; the .NET 10 migration is a planned issue.
- The demo vault keeps PANs in process memory; production uses an HSM-backed tokenisation service.
- The API has no authentication; it runs behind the bank's gateway and network interface.
