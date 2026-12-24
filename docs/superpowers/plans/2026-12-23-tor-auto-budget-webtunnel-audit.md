# Tor Auto Budget and WebTunnel Audit Implementation Plan

**Goal:** Make the Auto cascade give every remaining available transport a bounded bootstrap reservation, select bundled WebTunnel bridges when external discovery is empty, prove both behaviors with deterministic regressions and mutations, and validate the resulting application on VM11 without changing host networking.

**Architecture:** Keep production behavior inside `TorService.RunAsync`, but expose narrow internal time and bridge-discovery seams so tests can drive real service code deterministically. Treat a ready observation as terminal before budget accounting, track whether each stage received a reservation, and choose WebTunnel from the union of external and bundled bridges at every transition point.

**Tech Stack:** C# 12, .NET 8, xUnit, Windows PowerShell Direct, existing Tor/RealAppAcceptance harnesses.

**Spec:** User audit dated 2026-12-23 in this conversation.

## Global Constraints

- Every remaining available transport receives a real bounded bootstrap reservation.
- Total Auto cascade time remains bounded by `BootstrapAttemptLimit` plus the existing bounded retry allowance.
- A ready observation wins over simultaneous overall-budget exhaustion.
- External and bundled WebTunnel bridges are both considered; external emptiness does not skip valid bundled bridges.
- Deterministic tests do not depend on external bridge servers.
- Existing assertions are strengthened rather than weakened.
- VM11 uses the real NetCat executable and no host network changes or protected VPN bypasses.

## Review Focus

- Budget reservation accounting across Direct, Obfs4, Snowflake, WebTunnel and Meek.
- Ready-versus-exhausted ordering and process/socket cleanup.
- Empty external, bundled-only, external-only and both-available WebTunnel paths.
- Cache warm start and bounded retry behavior.
- Real VM11 HTTPS and VPN-over-Tor evidence rather than mocked substitutes.

## Task 1: Deterministic Budget Contract

- [ ] Add an internal monotonic time source to `TorService`, defaulting to the system clock.
- [ ] Write failing deterministic tests for exhaustion on Snowflake, exhaustion before WebTunnel starts, and a Meek reservation that survives the first GETINFO.
- [ ] Run each new test and record the expected failure against current production code.
- [ ] Implement per-stage reservation accounting so overall exhaustion only ends a stage after its reserved bootstrap window has been used or readiness is observed.
- [ ] Add a ready-at-budget-boundary test and ensure Ready takes precedence over failure classification.
- [ ] Re-run focused tests green.

## Task 2: WebTunnel Availability Contract

- [ ] Add an internal bridge-group discovery seam with programmable external results.
- [ ] Write failing tests for bundled-only, no WebTunnel at all, external-only and both-available inputs.
- [ ] Exercise cold Auto, cached transport and retry paths; assert selected stages and process/generation bounds.
- [ ] Implement union selection in every transition path, preferring validated external bridges and retaining bundled fallback when external discovery is empty.
- [ ] Remove a branch only after its new tests prove it unreachable; otherwise retain it with a regression test.
- [ ] Re-run focused tests green.

## Task 3: Mutation Verification

- [ ] Temporarily restore the old exhausted-budget behavior and run the budget regressions; capture failures.
- [ ] Temporarily restore external-only WebTunnel selection and run bundled-only coverage; capture failure.
- [ ] Restore both fixes and re-run focused tests green.
- [ ] Save mutation commands, outputs and source diffs under `artifacts/tor-auto-audit-20261223`.

## Task 4: VM11 Real Trials

- [ ] Build and deploy a signed/verified candidate plus the real acceptance helper to immutable VM11 paths.
- [ ] Run cold Auto, cached Auto, retry/reconnect, HTTPS-over-Tor and VPN-over-Tor scenarios supported by the existing harness.
- [ ] Inspect guest processes, sockets, settings restoration and private raw logs after each scenario.
- [ ] Do not alter host network configuration; record any unsupported scenario as an explicit limitation rather than replacing it with a mock.

## Task 5: Final Verification

- [ ] Run full Debug test suite and preserve its exact summary.
- [ ] Run full Release test suite and preserve its exact summary.
- [ ] Produce `git diff` for production, deterministic tests and VM11 harness changes.
- [ ] Report confirmed fixes, raw evidence paths, limitations and unverified scenarios separately.