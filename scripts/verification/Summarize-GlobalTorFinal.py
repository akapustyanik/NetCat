"""Summarize local VM evidence, preserving negative external results."""
import json
import pathlib
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parents[2]
EVIDENCE = ROOT / "artifacts/NETCAT_20261105"
RUNS = ROOT / "artifacts/NETCAT_20261103"


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def test_run(name, require_success=True):
    xml = ET.parse(RUNS / (name + ".trx"))
    counters = xml.find(".//{*}ResultSummary/{*}Counters")
    assert counters is not None, name
    values = {key: int(value) for key, value in counters.attrib.items()}
    meta = load(RUNS / (name + ".json"))
    assert values["executed"] > 0 and values["notExecuted"] == 0, (name, values)
    if require_success:
        assert meta["ExitCode"] == 0, name
        assert values["executed"] == values["passed"], (name, values)
        assert values["failed"] == 0, (name, values)
    return {"Name": name, "Counters": values, "Seconds": meta["Seconds"], "Filter": meta["Filter"]}


debug = test_run("global-debug-final2")
release = test_run("global-release-final2")
live = test_run("global-live-final2", require_success=False)
repeat = test_run("global-stress-repeat")
assert debug["Counters"]["executed"] == release["Counters"]["executed"] >= 1900
assert live["Counters"]["executed"] == 3
assert live["Counters"]["passed"] == 2 and live["Counters"]["failed"] == 1
assert repeat["Counters"]["executed"] == 1
live_xml = ET.parse(RUNS / "global-live-final2.trx")
live_results = list(live_xml.findall(".//{*}UnitTestResult"))
assert all(next(r for r in live_results if name in r.attrib["testName"]).attrib["outcome"] == "Passed"
           for name in ("BothPrivateVpnServersCarryPayload", "TorOnlyAndVpnOverTorShareOneTun"))
stress = load(EVIDENCE / "final-100-switches.json")
switches = stress["Switches"]
assert len(switches) == 100
assert all(s["PayloadConfirmed"] and s["TorProcessPreserved"] and s["HttpsStatus"] == 204 for s in switches)
assert stress["PhysicalInterfaceConfirmed"]
both = load(EVIDENCE / "final-both-vpn-payload.json")
assert len(both["Results"]) == 2
assert all(r["Success"] and r["UploadSuccess"] for r in both["Results"])
matrix = load(EVIDENCE / "global-tor-native-matrix.json")
assert all(r["Status"] == 204 for r in matrix if "Status" in r)
direct_vpn = [r["DirectVpnPayload"] for r in matrix if "DirectVpnPayload" in r]
assert len(direct_vpn) == 1
signing = load(EVIDENCE / "standalone-final-signing.json")
package = load(EVIDENCE / "standalone-package-verified.json")
assert signing["Version"] == package["Version"] == "1.0.6-tor.6"
assert signing["Authenticode"] == "Valid"
assert package["Ed25519SignatureValid"] and package["ExactFileSet"] and package["ArchiveHashMatches"]
smoke = load(RUNS / "global-package-smoke.json")
assert smoke["ExitCode"] == smoke["StderrBytes"] == smoke["RemainingRuntimeCount"] == 0
assert smoke["PackageHashesMatched"] and smoke["ExeSha256"] == signing["ExeSha256"]
state = load(EVIDENCE / "final-vm-state.json")
assert state["InstalledHostExeUnchanged"] and state["RemainingRuntimeCount"] == 0
assert state["DirectHttpExit"] == 0 and state["DirectHttpStatus"] == "204"
pngs = sorted(p.name for p in (EVIDENCE / "global-tor-ui").glob("*.png"))
assert len(pngs) == 40


def bounds(key):
    values = [s[key] for s in switches]
    return {"First": values[0], "Last": values[-1], "Minimum": min(values), "Maximum": max(values)}


summary = {
    "Schema": 1,
    "Version": "1.0.6-tor.6",
    "Status": "Local candidate for manual review; known network limitations remain",
    "Debug": debug,
    "Release": release,
    "ExternalLiveFirstFinalRevisionRun": live,
    "ExternalStressRepeat": repeat,
    "RegressionScope": "Category!=ExternalTorAcceptance; includes LocalSignedTorAcceptance. First final live run: 2/3; strict stress repeated separately without code or timeout changes.",
    "Switches": {"Passed": 100, "Total": 100, "FreshTcp": True, "TorProcessPreserved": True,
                 "PhysicalInterfaceConfirmed": True, "TorWorkingBytes": bounds("TorWorkingBytes"),
                 "HarnessPrivateBytes": bounds("HarnessPrivateBytes"), "UdpListeners": bounds("UdpListeners")},
    "BothVpnServers": both["Results"],
    "ModeMatrix": matrix,
    "DirectVpnPayloadConfirmed": direct_vpn[0],
    "ColdAutoTor": {"Passed": False, "DeadlineMinutes": 8, "State": load(EVIDENCE / "cold-auto-final-state.json")},
    "Package": {**signing, "Verification": package, "Smoke": smoke},
    "FinalVmState": state,
    "Screenshots": pngs,
    "Limits": ["Fresh reachable custom bridges were used for successful live tests; cold Auto did not connect.",
               "Direct VPN payload is reported separately, never inferred from configuration validity.",
               "Public IPv6, production corporate OpenVPN and host WinDivert upgrade were not live-tested.",
               "First final-revision stress had 99/100 and an unclassified transient timeout; a passing repeat does not erase that failure or prove external cause.",
               "Bounded stress does not prove all-day resource stability or repair every historic freeze.",
               "Clean VM certificate root remains untrusted; exact signed EXE was checked against host Authenticode Valid. No trust checks disabled."],
    "ReleasePublished": False,
    "HostInstallationReplaced": False,
}
(EVIDENCE / "final-test-summary.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
print(json.dumps({"DebugPassed": debug["Counters"]["passed"], "ReleasePassed": release["Counters"]["passed"],
                  "FirstLivePassed": live["Counters"]["passed"], "FirstLiveFailed": live["Counters"]["failed"],
                  "StrictStressRepeatPassed": repeat["Counters"]["passed"], "SwitchesPassed": 100,
                  "DirectVpnPayloadConfirmed": direct_vpn[0], "AutoTorColdPassed": False,
                  "PackageVersion": signing["Version"], "Screenshots": len(pngs)}))
