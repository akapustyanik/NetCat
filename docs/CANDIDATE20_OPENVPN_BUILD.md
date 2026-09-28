# OpenVPN 2.6.23 trusted Windows build attempt — BLOCKED

No new OpenVPN binary was produced or installed. Candidate20's local review retains the exact Candidate19 2.6.22 module and embedded hashes. **This is a publication security blocker, not a current-security-baseline claim.**

Verified input:

- Official source: https://build.openvpn.net/downloads/releases/openvpn-2.6.23.tar.gz
- SHA256: `4041C709162BEC1325ABF5AA8CF27A255CC477C634B15EE310411C701FC40A96`.
- Detached signature verified using the published OpenVPN primary fingerprint `F554A3687412CFFEBDEFE0A312F5F7B42F2B01E7`; current signing subkey `33DA8C9EAE0EAE8C73172C10822F6DF096D04874`.
- Upstream tag `v2.6.23`, commit `49620843c487a7fee58e3030b7c88681c115e24e`. 467 files shared with the signed archive match after line-ending normalization. Signed archive file hashes remain unchanged.
- Separate Git-tag signature uses key `B62E6A2B4E56570B7BDC6BE01D829EFECA562812`, which was not available in the isolated keyring. No successful tag-signature verification is claimed. Source provenance relies on the successfully verified release tarball; the tag comparison is an additional correspondence check.
- vcpkg checkout pinned to `10541e317a660f4165ba4ac2851ab54a8d4577b1`.

Tools/dependencies used by the attempted official `win-amd64-release` preset:

- Visual Studio 2022 BuildTools / MSVC toolset `14.44.35207`, MSBuild `17.14.51`.
- Windows SDK `10.0.26100.0`.
- CMake `3.31.6-msvc6` (vcpkg fetched its own recorded dependency-build tools).
- OpenSSL `3.6.4`, lz4 `1.10.0`, lzo `2.10`; exact vcpkg dependency inventory and logs accompany verification.

Commands (from workspace; no active VPN operations):

```powershell
$env:VCPKG_ROOT = (Resolve-Path artifacts/Candidate20-openvpn-source/vcpkg).Path
$taskCmake = 'C:/Program Files/Microsoft Visual Studio/2022/BuildTools/Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/cmake.exe'
& $taskCmake --preset win-amd64-release -S artifacts/Candidate20-openvpn-source/openvpn-2.6.23 '-DMC_COMPILER=C:/Program Files (x86)/Windows Kits/10/bin/10.0.26100.0/x64/mc.exe'
& $taskCmake --build artifacts/Candidate20-openvpn-source/openvpn-2.6.23/out/build/win-amd64-release --config Release --parallel 6
& $taskCmake --build artifacts/Candidate20-openvpn-source/openvpn-2.6.23/out/build/win-amd64-release --config Release --target openvpn --parallel 6
```

The first configure needed an explicit SDK message-compiler path; configuring with it succeeded. Full build failed because the signed release tarball omits `src/openvpnserv/eventmsg.mc` (present in the Git tag). Building only the client then failed with **MSB8040: Spectre-mitigated libraries are required**. The installed toolset has no Spectre libraries. This session is not elevated. The upstream hardening flags were not weakened and no administrator/UAC installation or machine restart was attempted.

To finish: provision the required Spectre MSVC libraries in the controlled builder, establish trusted provenance for any tag-only Windows inputs needed, complete client/dependency build and repeat it to verify binary reproducibility. Then record EXE/DLL hashes, update embedded module trust, notices and package metadata, and execute the full disposable Windows Wintun/auth/DNS/reconnect/stop matrix. None of these remaining steps is represented as passed.

The review contains the signed source archive, detached signature, public key, source/file provenance JSON and configure/build logs. It does not package the dependency build outputs as application components. OpenVPN 2.7 is not substituted because driver migration is outside this candidate's scope.
