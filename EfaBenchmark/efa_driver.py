#!/usr/bin/env python3
"""Runs the EFA scaling sweeps (flattening vs symbolic), one case per process with a timeout.

Usage: efa_driver.py <EfaBenchmark.dll> <out.jsonl> [timeout_seconds]
A mode stops growing in a sweep after its first timeout or crash.
"""
import json, subprocess, sys

dll, out = sys.argv[1], sys.argv[2]
timeout = int(sys.argv[3]) if len(sys.argv) > 3 else 300
sweeps = [("line", [(n, 2) for n in range(2, 16)]), ("spec", [(n, 2) for n in range(2, 16)]),
          ("line", [(3, k) for k in (1, 10, 100, 1000, 3000, 10000, 100000)]),
          ("spec", [(3, k) for k in (1, 10, 100, 1000, 3000, 10000, 100000)])]
with open(out, "a") as f:
    for family, cases in sweeps:
        for mode in ("flat", "sym"):
            for n, k in cases:
                try:
                    p = subprocess.run(["dotnet", dll, family, str(n), str(k), mode], capture_output=True, text=True, timeout=timeout)
                    line = p.stdout.strip().splitlines()[-1] if p.returncode == 0 and p.stdout.strip() else None
                    rec = json.loads(line) if line else {"family": family, "n": n, "k": k, "mode": mode, "error": "rc=%d %s" % (p.returncode, p.stderr.strip()[-300:])}
                except subprocess.TimeoutExpired:
                    rec = {"family": family, "n": n, "k": k, "mode": mode, "error": "timeout %ds" % timeout}
                f.write(json.dumps(rec) + "\n"); f.flush()
                print(json.dumps(rec), flush=True)
                if "error" in rec:
                    break
print("DONE", flush=True)
