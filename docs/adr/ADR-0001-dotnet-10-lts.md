# ADR-0001: Use .NET 10 (LTS) for all backend services

* **Status:** Accepted, 2026-10-20: implemented and verified (see IMPLEMENTATION_STATUS.md). Accepted under the owner's delegation ("do whatever you want… I need the complete project"); the owner may revisit it.
* **Date:** 2026-10-19

## Context
The brief requires the current supported .NET LTS. Verified on 2026-10-19 (dotnet.microsoft.com support policy and releases-index.json):

| Version | Type | End of support |
|---|---|---|
| .NET 8 | LTS | 2026-11-10 (about 3 weeks away) |
| .NET 9 | STS | 2026-11-10 |
| .NET 10 | LTS | 2028-11-14; latest patch 10.0.13, SDK 10.0.402 (2026-10-13) |

SDK 10.0.402 is already installed on the development machine.

## Options considered
1. **.NET 10 LTS**: supported until late 2028; C# 14; `Guid.CreateVersion7()`; mature OpenTelemetry and EF Core 10 support.
2. .NET 8 LTS: more tutorials, but out of support in weeks.
3. .NET 11 preview: not supported for production use.

## Decision
.NET 10, pinned through `global.json` to the 10.0.4xx SDK feature band with `rollForward: latestPatch`.

## Consequences
* Packages must target `net10.0`. Npgsql EF Core provider 10.0.x requires EF Core ≥ 10.0.4.
* CI uses `actions/setup-dotnet` with `global-json-file`.

## Verification
`dotnet --version` in CI matches `global.json`; build succeeds on a clean runner.
