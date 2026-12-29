#!/usr/bin/env python3
"""Run one demo check with a timeout and a ceiling for its own process group."""
import argparse
import json
import os
from pathlib import Path
import signal
import subprocess
import time


def measure(group):
    rows = subprocess.check_output(["ps", "-axo", "pid,pgid,rss"], text=True)
    members = []
    resident = 0
    for row in rows.splitlines()[1:]:
        fields = row.split()
        if len(fields) == 3 and int(fields[1]) == group:
            members.append(fields[0])
            resident += int(fields[2]) * 1024
    if not members:
        return 0, resident
    threads = subprocess.run(["ps", "-M", "-p", ",".join(members)],
                             text=True, capture_output=True, check=False)
    return max(0, len(threads.stdout.splitlines()) - 1), resident


def stop_group(process):
    """Stop every descendant, even when the group leader exits first."""
    for sig, grace in ((signal.SIGTERM, 2), (signal.SIGKILL, 2)):
        try:
            os.killpg(process.pid, sig)
        except ProcessLookupError:
            pass
        deadline = time.monotonic() + grace
        while time.monotonic() < deadline:
            process.poll()  # Reap the leader without assuming children exited.
            if measure(process.pid) == (0, 0):
                return
            time.sleep(0.05)
    raise RuntimeError("Test process group survived SIGKILL")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--timeout", type=float, required=True)
    parser.add_argument("--max-threads", type=int, required=True)
    parser.add_argument("--max-rss-mib", type=int, default=4096)
    parser.add_argument("--log", type=Path, required=True)
    parser.add_argument("command", nargs=argparse.REMAINDER)
    args = parser.parse_args()
    command = args.command[1:] if args.command[:1] == ["--"] else args.command
    if not command or not (0 < args.timeout <= 1800 and 1 <= args.max_threads <= 256
                           and 1 <= args.max_rss_mib <= 8192):
        parser.error("Use a command and bounded positive limits.")
    args.log.parent.mkdir(parents=True, exist_ok=True)
    start = time.monotonic()
    peak_threads = peak_rss = 0
    reason = None
    with args.log.open("w") as log:
        process = subprocess.Popen(command, stdout=log, stderr=subprocess.STDOUT, start_new_session=True)
        try:
            while process.poll() is None:
                count, rss = measure(process.pid)
                peak_threads, peak_rss = max(peak_threads, count), max(peak_rss, rss)
                if time.monotonic() - start > args.timeout:
                    reason = "timeout"
                elif count > args.max_threads:
                    reason = "thread-ceiling"
                elif rss > args.max_rss_mib * 1024 * 1024:
                    reason = "memory-ceiling"
                if reason:
                    stop_group(process)
                    break
                time.sleep(0.25)
            code = process.wait(timeout=5)
        except BaseException:
            stop_group(process)
            raise
        # Descendants must not outlive a completed check.
        remaining, _ = measure(process.pid)
        if remaining:
            stop_group(process)
            reason = reason or "leftover-processes"
    evidence = {"command": command, "exitCode": code, "stopReason": reason,
                "elapsedSeconds": round(time.monotonic() - start, 3),
                "peakThreads": peak_threads, "threadCeiling": args.max_threads,
                "peakResidentBytes": peak_rss, "timeoutSeconds": args.timeout}
    args.log.with_suffix(".resources.json").write_text(json.dumps(evidence, indent=2) + "\n")
    print(json.dumps(evidence))
    return 124 if reason else code


if __name__ == "__main__":
    raise SystemExit(main())
