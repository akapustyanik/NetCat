"""Read every source line; emit a redacted, reproducible signature inventory.

No source log, credentials, server addresses or full configuration is copied.
The inventory describes evidence, not a claim that every symptom is a defect.
"""
import argparse
import collections
import hashlib
import json
import pathlib
import re


def redact(value):
    value = re.sub(r"\x1b\[[0-9;]*m", "", value)
    value = re.sub(r"[a-zA-Z]:\\[^;\r\n]*", "<path>", value)
    value = re.sub(r"https?://[^\s,;]+", "<url>", value)
    value = re.sub(r"[\w.+-]+@[\w.-]+", "<email>", value)
    value = re.sub(r"\b(CN|C|ST|L|O|OU|emailAddress)=[^,\r\n]+", r"\1=<subject>", value)
    value = re.sub(r"\b[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\b", "<id>", value)
    value = re.sub(r"\b(?:\d{1,3}\.){3}\d{1,3}(?::\d+)?\b", "<ip>", value)
    value = re.sub(r"\b(?:[a-zA-Z0-9_-]+\.)+(?:com|co|ru|net|org|io|onion|network|dev|app|xyz|su|me|fi|de)\b", "<host>", value)
    value = re.sub(r"(?i)(password|secret|token|uuid|private_key|authorization)=\S+", r"\1=<redacted>", value)
    if "Peer Connection Initiated" in value or "SENT CONTROL" in value:
        value = re.sub(r"\[[^\]]+\]", "[peer]", value)
    return value


def signature(value):
    value = redact(value)
    value = re.sub(r"^\d\d:\d\d:\d\d\.\d+\s+", "", value)
    value = re.sub(r"\+\d{4} \d{4}-\d\d-\d\d \d\d:\d\d:\d\d (ERROR|WARN|INFO|DEBUG) ", r"\1 ", value)
    value = re.sub(r"\[\d+ [^\]]+\]", "[connection]", value)
    value = re.sub(r"\b[0-9a-f]{8,}\b", "<id>", value, flags=re.I)
    value = re.sub(r"\b\d+(?:\.\d+)?(?:ms|s|MiB|MB)?\b", "#", value)
    return re.sub(r"\s+", " ", value).strip()


def issue(line):
    low = line.lower()
    if "lacked sufficient buffer space" in low or "wsaenobufs" in low:
        return "NET-02", "unknown"
    if "tcp/udp" in low and "100" in low and "порт" in low:
        return "NET-03", "root cause"
    if "lookup " in low and any(x in low for x in ("deadline", "closed", "timeout")):
        return "NET-05", "unknown"
    if "outbound/vless[vpn-user]" in low and "i/o timeout" in low:
        return "NET-01", "external"
    if "actively refused" in low and "127.0.0.1" in low:
        return "NET-04", "secondary"
    if "outbound/socks[vpn]: eof" in low:
        return "NET-06", "secondary"
    if "bad header bits" in low or "bad question size" in low or "bad_question_size" in low:
        return "DNS-01", "unknown"
    if "option 'route' cannot be used" in low:
        return "OVPN-01", "expected-policy"
    if "windivert64.sys" in low and "denied" in low or "update_rollback module=zapret" in low:
        return "UPD-01", "unknown"
    if "publisher-manifest-unavailable" in low or "publishermanifestrequired" in low or "auto-update-unsupported" in low:
        return "UPD-02", "expected-policy"
    if "zapret_probe" in low or "zapret_validation" in low or "no-strategy-passed" in low or "рабочая стратегия" in low:
        return "ZAP-01", "root cause" if "proxytunnelerror" in low or "service-group-unavailable" in low or "no-strategy-passed" in low or "рабочая стратегия" in low else "expected-policy"
    if "tun_observe" in low or "tun_diagnostic" in low:
        return "MON-01", "root cause"
    if "таймаут вышестоящего сервера" in low:
        return "NET-01-AGG", "secondary"
    if any(x in low for x in ("eof", "failedunexpectedly", "result=failed", "phase=degraded", "result=skipped", "pending [", "retry in=")):
        return "LIFECYCLE-OTHER", "secondary"
    if "состав доверенного runtime изменён" in low:
        return "UPD-OTHER", "expected-policy"
    if "openvpn" in low:
        return "OVPN-OTHER", "expected-policy"
    if "update" in low:
        return "UPD-OTHER", "expected-policy"
    if "reconcile" in low or "degraded" in low:
        return "LIFECYCLE-OTHER", "expected-policy"
    return "OTHER", "expected-policy"


def assessment(ident, classification):
    return {
        "NET-01": "Remote TCP dial did not complete. Direct availability remains external/undetermined; bounded rejection and recovery implemented, no DPI claim.",
        "NET-01-AGG": "Already aggregated upstream timeouts; not additional distinct requests.",
        "NET-02": "Winsock resource pressure is proven; historical source and per-process ownership are not. Partial-socket cleanup and immediate typed exhaustion added.",
        "NET-03": "Allocator/stop coupling reproduced before and removed after; exhaustion no longer treated as collision; paired leases retained.",
        "NET-04": "Local dependency refused. Atomic return-port publication prevents reproduced stale targets; historical exact owner not recorded.",
        "NET-05": "Bootstrap DNS failed or its transport was closed. No packet evidence to assign one historical cause; cancellation remains bounded.",
        "NET-06": "Downstream transport closed; temporal correlation with upstream/resource failures, not an independent root proof.",
        "MON-01": "Structural observations do not prove payload/TLS health; UI separation and transition/heartbeat logging tested.",
        "DNS-01": "Malformed input safely rejected. Empty-question signature reproduced separately; historical sender/overflow origin unresolved.",
        "OVPN-01": "Native route-nopull policy; split routes remain independently validated. Exact route pull-filter prevents misleading native parser warning.",
        "UPD-01": "Driver access denied; original lock/ACL owner unknown. Current/backup file and driver ownership preflight now precedes mutation.",
        "UPD-02": "Publisher approval absent: intentional fail-closed. Signature policy retained.",
        "ZAP-01": "Unknown proxy transport cannot prove a failed DPI strategy; inconclusive result/preflight added." if classification == "root cause" else "Measured probe result or expected strategy telemetry; not proof of general connectivity.",
    }.get(ident, "Secondary lifecycle/transport consequence; original evidence retained." if classification == "secondary" else "Normal state/handshake/policy/operation telemetry; no independent software defect inferred.")


def analyze(path):
    data = path.read_bytes()
    lines = data.decode("utf-8-sig", errors="strict").splitlines()
    rows = {}; informational = {}
    issues = collections.Counter()
    hours = collections.Counter()
    time = "unknown"
    matched = 0
    pattern = re.compile(r"ERROR|WARN|failed|failure|degraded|unavailable|blocked|denied|refused|timeout|EOF|rollback|bad |exception|cannot|не удалось|ошиб|weak|exhaust|UPDATE|OpenVPN|TUN_|ZAPRET|RECONCILE", re.I)
    for n, line in enumerate(lines, 1):
        stamp = re.match(r"(\d\d:\d\d:\d\d\.\d+)", line)
        if stamp:
            time = stamp[1]
        selected = bool(pattern.search(line))
        if selected: matched += 1
        bucket = rows if selected else informational
        key = signature(line)
        ident, classification = issue(line)
        issues[ident] += 1
        hours[time[:5]] += 1
        if key not in bucket:
            bucket[key] = dict(issue=ident, classification=classification, assessment=assessment(ident, classification), count=0,
                             first_line=n, last_line=n, first_time=time, last_time=time,
                             example=redact(line), signature=key)
        row = bucket[key]
        row["count"] += 1
        row["last_line"] = n
        row["last_time"] = time
    return dict(schema=1, bytes=len(data), total_lines=len(lines), read_lines=len(lines),
                sha256=hashlib.sha256(data).hexdigest(),
                first_time=lines[0][:12], last_time=lines[-1][:12],
                matched_lines=matched, unmatched_lines=len(lines)-matched,
                signature_count=len(rows)+len(informational), selected_signature_count=len(rows),
                signatures=list(rows.values())+list(informational.values()),
                issue_line_counts=dict(issues), minute_line_counts=dict(hours))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("log", type=pathlib.Path)
    parser.add_argument("--output", required=True, type=pathlib.Path)
    parser.add_argument("--register", type=pathlib.Path)
    args = parser.parse_args()
    result = analyze(args.log)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    if args.register:
        report = ["# NetCat: register for the complete 2026-11-03 diagnostic log", "",
                  "Final evidence inventory. Classification describes causal evidence, not a guarantee that the original external cause is fixed. S001–S278 retain the initial selected-event order; remaining informational/aggregate templates follow. All source lines are represented.", "",
                  f"Source SHA256: `{result['sha256']}`. All {result['read_lines']} lines were read with strict UTF-8 decoding.",
                  f"Interval: {result['first_time']}–{result['last_time']} Moscow time. {result['signature_count']} normalized event signatures; {result['matched_lines']} selected lines and {result['unmatched_lines']} other informational lines.", "",
                  "Counts represent log lines, including secondary and aggregate reports, not distinct failed requests. Addresses, credentials, paths and certificate subjects are redacted.", "",
                  "| Signature | Issue | Classification | Count | First / last time | Source lines | Evidence template | Assessment |",
                  "|---|---|---|---:|---|---|---|---|"]
        for i, row in enumerate(result["signatures"], 1):
            safe = row["signature"].replace("|", " / ").replace("`", "'")
            report.append(f"| S{i:03} | {row['issue']} | {row['classification']} | {row['count']} | {row['first_time']} / {row['last_time']} | {row['first_line']}–{row['last_line']} | `{safe}` | {row['assessment']} |")
        args.register.write_text("\n".join(report) + "\n", encoding="utf-8")
    print(json.dumps({k: v for k, v in result.items() if k not in ("signatures", "minute_line_counts")}, ensure_ascii=True))


if __name__ == "__main__":
    main()
