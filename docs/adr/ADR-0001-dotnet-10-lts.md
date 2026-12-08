# ADR-0001: Use .NET 10 (LTS) for all backend services

* **Status:** Accepted (2026-10-20).
* **Date:** 2026-10-19

## Context
RelayGrid should run on a supported .NET long-term-support release. Support dates, checked on 2026-10-19 against the .NET support policy and `releases-index.json`:

| Version | Type | End of support |
|---|---|---|
| .NET 8 | LTS | 2026-11-10 |
| .NET 9 | STS | 2026-11-10 |
| .NET 10 | LTS | 2028-11-14; latest patch at the time 10.0.13, SDK 10.0.402 |

## Options considered
1. **.NET 10 LTS**: supported until late 2028; C# 14; `Guid.CreateVersion7()`; mature OpenTelemetry and EF Core 10 support.
2. .NET 8 LTS: more tutorials, but out of support within weeks.
3. .NET 11 preview: not supported for production use.

## Decision
.NET 10, pinned through `global.json` to the 10.0.4xx SDK feature band with `rollForward: latestPatch`.

## Consequences
* Packages target `net10.0`. The Npgsql EF Core provider 10.0.x requires EF Core 10.0.4 or later.
* CI installs the SDK with `actions/setup-dotnet` using `global-json-file`, so local and CI builds use the same SDK band.

## Verification
CI builds the solution in Release with warnings as errors on a clean Ubuntu runner using the pinned SDK.
