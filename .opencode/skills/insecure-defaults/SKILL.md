---
name: insecure-defaults
description: "Audits a file, directory, or whole repo for insecure default configuration: fallback secrets, default credentials, fail-open switches, weak crypto, permissive access, debug leakage. Six category sweeps collect candidates in parallel, then refuting verifiers trace each one to the security decision it reaches before it is reported. Adapted from the trailofbits/skills insecure-defaults plugin (Claude Code command + Workflow) to OpenCode subagents."
---

# Insecure defaults audit

Six categories, each defined by a corpus pair in `references/` (relative to this skill's directory, `{baseDir}`):

| Category | Corpus |
|---|---|
| Fallback secrets | `references/fallback-secrets.md` + `.json` |
| Default credentials | `references/default-credentials.md` + `.json` |
| Fail-open switches | `references/fail-open-security.md` + `.json` |
| Weak crypto | `references/weak-crypto.md` + `.json` |
| Permissive access | `references/permissive-access.md` + `.json` |
| Debug leakage | `references/debug-features.md` + `.json` |

The `.json` holds POSIX-ERE seed patterns (a floor, not the search; `[[:space:]]`/`[0-9]`, never `\s`, `\d`, `\b`). The `.md` holds **Report when** / **Skip when** plus worked vulnerable/secure pairs. A sweep reads both files for its own category and no others; if either is missing or unparseable, the sweep stops and says so instead of guessing.

Two shapes of candidate, judged differently:

- **Configurable**: a lookup with a fallback (`env.get('K', 'x')`). Only a bug if the app runs with it; a raising lookup / startup validator is fail-secure and refutes the candidate.
- **Unconditional**: no configuration anywhere, insecure as written (hardcoded credential, weak primitive, public ACL). About half of all findings; a missing env var is NOT grounds to refute.

## How it runs in OpenCode

The original plugin ships a Workflow script (`audit-pipeline`). Here the orchestrator runs the same four phases by dispatching subagents. Subagents cannot write files (edit denied), so every phase returns its structured result to the orchestrator, which saves it under `.review/`.

1. **Recon** — one subagent. Classify the scope (file or directory; the named scope is the target however test-like it looks — never exclude it), profile languages, frameworks, config locations, **config accessors** (project wrappers that can return a default — `GetEnvironmentVariable(k, d)`, `ConfigurationManager.AppSettings[...]`, options binders), deployment manifests, and exclude paths (tests, fixtures, docs, vendored, generated). A missing scope stops the run.
2. **Discover** — one sweep subagent per category, in parallel. Each sweep derives stack-specific patterns on top of the seeds (.NET idioms: `Environment.GetEnvironmentVariable`, `appsettings*.json` defaults, registry defaults, XAML/app.config, `ProcessStartInfo` arguments), then collects candidates with `file`, `line`, `snippet`, `symbol`, `why_suspicious` — collecting, not adjudicating. Report `files_scanned`; 0 means the search failed, not a clean result. Seed patterns and derived patterns are reported separately; an empty derived list is a coverage gap.
   Dedup key: `category:file:line` — two patterns in one category on one line collapse; the same line in two categories stays twice.
3. **Verify** — refuting verifiers (`skeptic`), batched by category, ≤16 findings per batch, grouped by file so each file is read once. Default answer is `refuted: true`; stop at the first killing step and record which one:
   1. Is the file reachable in production?
   2. Is the insecure value the one that runs? Configurable ⇒ fail-secure refutes; unconditional ⇒ this step cannot refute.
   3. Is the value actually insecure? (Skip when rule + SECURE examples.)
   4. Does it reach a security decision? Cite the sink at `file:line`.
   5. Does deployment always supply the variable? Configurable only; moves severity (`never` = CRITICAL case), never refutes alone; `unknown` means looked-and-could-not-tell, not skipped.
   Incomplete trace ⇒ `refuted: true` with rationale "trace incomplete". Every candidate gets a verdict; an omitted one is a coverage gap. Severity on every confirmation, including low.
4. **Report** — the orchestrator assembles: Summary (counts by severity; configurable vs unconditional split), Findings (one section each: Finding / Location / Pattern / Verification with sink / Production Impact / Exploitation; group shared root causes), Remediation (grouped by fix), Coverage and limits (name `unsearched_categories`, `unadjudicated`, dead batches, `seed_only_sweeps` — a partial run must not read as complete), Refuted candidates table.

Statuses: `findings`, `no-findings-confirmed`, `no-candidates` (sweeps ran and matched nothing — a real result, not proof of absence), `corpus-unreadable`, `search-failed`, `verify-failed`, `report-failed`, `scope-missing`, `missing-plugin-root`. Anything else: the run didn't complete — say so plainly.

## When not to use

- Semgrep or a linter fits better: fixed pattern, no reachability question.
- Extensive secret detection: use a dedicated scanner for committed credentials.