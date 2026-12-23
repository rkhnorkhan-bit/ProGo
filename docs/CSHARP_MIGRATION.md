# PowerShell to C# migration (draft)

The desktop already uses C# and .NET Framework 4.8. The goal is to remove PowerShell as a required implementation dependency, not to change how the application connects or manages user data. The working version remains available and untouched. No release or automatic upgrade is implied by this draft.

## Phase 1: build orchestration

`tools/ProGo.Build` is a .NET 8 SDK console application. It compiles the existing C# sources with the same Windows .NET Framework compiler and references, generates the same branded icon and version metadata, and copies an explicit public package manifest into an isolated `build/csharp-release` folder. It deliberately does not install or run the application, reach a server, or consume real configuration. The previous `scripts/Build-ProGo.ps1` remains as the comparison oracle during migration. The desktop runtime target is unchanged.

From the repository root, with the .NET 8 SDK (Windows required for `build`):

```text
dotnet run --project tools/ProGo.Build -- self-test
dotnet run --project tools/ProGo.Build -- verify-source
dotnet run --project tools/ProGo.Build -- build
dotnet run --project tools/ProGo.Build -- compare
```

`compare` requires the existing legacy `release` folder and checks identical resource bytes and inventory; executable presence/format checks do not prove behavioral equivalence. The C# output is kept separate and cannot overwrite a previously built candidate. Move the old C# test output before a repeat. Windows CI performs both builds before any migration acceptance or retirement of the legacy builder.

## Scope and gates

- Build and local launch helpers: migrate to C# or direct executable entry points. Keep compatibility for old shortcuts during transition.
- Local installation, repair and removal: preserve user files and explicit options; verify with disposable fixture directories, never a real installation. Keep old data readable.
- Update and backup restoration: retain validation, integrity and rollback properties, and review and test separately before switching production entry points; do not modify their contracts as part of the build migration.
- Interactive terminal choice is separate from dependence on PowerShell scripting; an optional terminal must not become an implementation requirement.
- Existing network-related helper responsibilities need separate parity/security review before any migration; do not widen routes, privileges, network exposure or automatic behavior. No live server, firewall or scheduled-task changes in tests.
- Test and development scripts: move suitable orchestration to compiled tests while keeping independent regressions and explicit reporting of unexecuted tests. Existing Python/Bash server components are not PowerShell and are outside this migration.

Current state: build orchestration implemented, legacy runtime scripts intentionally preserved. Need Windows compilation, staged package parity, behavior and rollback acceptance. Never call this draft a complete migration; inventory all remaining runtime dependencies before removing old helpers. No real user settings, keys, logs or credentials in Git.
