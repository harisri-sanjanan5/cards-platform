# Contributing

Humans and AI agents follow the same workflow; agents also follow [AGENTS.md](AGENTS.md).

1. Start from an issue with acceptance criteria.
2. Branch from `main`: `fix/<n>-slug`, `feat/<n>-slug`, or `agent/<n>-slug`.
3. `dotnet test Aurenor.Cards.sln` must pass.
4. Fill in the cardholder-data checklist in the PR template.
5. CI, CodeQL and a CODEOWNER approval are required to merge. Squash-merge with a Conventional Commit title.

Requirements: .NET 8 SDK, Docker (optional).
