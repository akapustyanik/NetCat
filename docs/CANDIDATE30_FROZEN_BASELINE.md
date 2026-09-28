# Candidate30 / OpenVPN 2.6 frozen baseline

This is a local source checkpoint, not a publication. Original branch: `codex/candidate29`; original HEAD: `72c5ee356983e439c9f58fab787d41a3c4b0e012`. The final Candidate30 state was uncommitted on that branch. No remote operation is required to preserve it.

Verified existing artifacts (not rebuilt):

| Artifact | SHA256 |
|---|---|
| Candidate30 NetCat.exe | `756C4B4ED212D4D513E60B8F15B5A68B65711D03FC166A8A9FD7B300C1EB6206` |
| Candidate30 portable ZIP | `C557CDBFCA5B0662A8A3107DD729E7E14A8EA8D7A10B5623CAA841C65903A0AC` |

The supplied final TRX was parsed: 1102 distinct test names, all Passed, zero skipped/failed. Existing VM acceptance and UI smoke evidence are retained locally under `artifacts/Candidate30-acceptance-evidence`. This preservation pass does not claim to independently repeat that acceptance. The supplied artifact is the rollback binary; freezing the current final source is not a claim of a newly reproduced byte-identical build.

Candidate30 adds exact user-selected physical-adapter validation (`CaptureExact`) without changing runtime fallback selection. Six Candidate30 adapter tests cover missing/exact adapters, persisted/UI rollback and preserving an active VPN. This resolves the Candidate29 packaged smoke failure; Candidate29's first failed smoke and its 1096-test result remain separate historical evidence. OpenVPN remains 2.6.22 with Wintun; no OpenVPN driver migration is part of this checkpoint.

The checkpoint preserves production source, all test sources, project/build files and scrubbed documentation/scripts, including the inherited Candidate21–29 work that had not yet been committed. Existing removals of obsolete `TEST_BUILD_*.md` files are preserved as part of the supplied tree. Candidate30 artifacts, raw network evidence, temporary runner outputs, build caches and VM state are excluded from Git.

The offline privacy scan of the selected 339 existing files found zero known private values or generic secret patterns. Three untracked local diagnostic scripts contain real environment values and are deliberately excluded: `Diagnose-DataPathProbe.ps1`, `Set-SiteA.ps1`, `Test-OpenVpnStandaloneProbe.ps1` under `scripts/verification`. They remain local, unchanged. Also excluded: the root working ZIP/prompt and Python caches. Credentials and private VPN profiles remain outside the repository snapshot.

Rollback references:

```powershell
git switch freeze/candidate30-openvpn26
# Or, for a detached checkout:
git checkout candidate30-openvpn26-frozen
```

Save or commit later work before switching; do not use a forced reset. The annotated tag and freeze branch must point to the same checkpoint. The separately verified off-repository bundle permits restoring these references even if the working repository is lost. Exact commit and bundle hashes are recorded in the Candidate31 handoff after their creation.
