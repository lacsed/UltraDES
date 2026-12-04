"""Symbolic synthesis benchmark v2 (one process per case, hard timeout) -> results.jsonl. Meant for Colab, never the box.
Usage: python3 bench_driver_v2.py scaling <dll_v2> <dll_v1> <outdir> [timeout_s=120]
       python3 bench_driver_v2.py orders  <dll_v2> <outdir> [order_timeout_s=60]
dll_v1 = SymbolicBenchmark built from the first symbolic version (2df304c) for the before/after comparison.
scaling: mono, csynth, sym v2 (DCSH), sym v2 (DCSH, chaining), sym v2 (natural), sym v1, csym v2, csym v1; verify (sym and
         csym v2 vs mono) when mono takes < 15 s. A configuration stops at its first failure (timeout/OOM/error).
orders:  per family, n = largest size (probing upwards) whose default v2 run has a median <= 1 s, then every variable order x every
         edge order of the v2 symbolic synthesis (no global deadline)."""
import json, os, subprocess, sys, time

mode = sys.argv[1]
env = dict(os.environ, DOTNET_GCHeapHardLimit=hex(10 * 1024**3), DOTNET_TieredPGO="1")
families = {
    "transfer": [2, 4, 8, 12, 16, 24, 32, 48, 64, 96, 128, 192, 256, 384, 512],
    "phil-fixed": [4, 8, 12, 16, 20, 24, 32, 48, 64, 96, 128],
    "cluster": [2, 4, 6, 8, 10, 12, 14, 16, 20, 24, 32],
    "phil-deadlock": [4, 6, 8, 10, 12, 14, 16, 20, 24, 32, 48],
    "random": [4, 8, 12, 16, 24, 32, 48, 64, 128, 256],
}
var_orders = ["Natural", "ReverseNatural", "WeightedCuthillMcKee", "ReverseWeightedCuthillMcKee", "Sloan", "ReverseSloan", "Dcsh"]
edge_orders = ["Model", "ReverseModel", "Sorted", "ReverseSorted", "Random"]
only = os.environ.get("FAMILIES")
fams = [f for f in families if not only or f in only.split(",")]

def run(out, dll, version, fam, n, method, vo="Dcsh", eo="ReverseModel", variant="v2", tmo=120, budget="10", tag="scaling"):
    t0 = time.time()
    rec = {"family": fam, "n": n, "method": method, "vorder": vo, "eorder": eo}
    try:
        p = subprocess.run(["dotnet", dll, fam, str(n), method, vo, eo, budget, variant], capture_output=True, text=True,
                           timeout=tmo, env=env)
        if p.returncode == 0 and p.stdout.strip():
            rec = json.loads(p.stdout.strip().splitlines()[-1]); rec["status"] = "ok"
        else:
            err = (p.stderr or p.stdout).strip().splitlines()
            rec["status"] = "oom" if any("OutOfMemory" in l or "Out of memory" in l for l in err) else "error"
            rec["error"] = " | ".join(err[:2] + ["..."] + err[-2:] if len(err) > 4 else err)[:600]
    except subprocess.TimeoutExpired:
        rec["status"] = "timeout"
    rec["wall_s"] = round(time.time() - t0, 2); rec["tag"] = tag; rec["version"] = version; rec["variant"] = variant
    rec["config"] = f"{method}-{version}" + ("" if variant in ("v2", "v1") else "-" + variant.replace("v2", "")) + \
                    ("" if vo == "Dcsh" or method not in ("sym", "csym") else "-" + vo.lower())
    out.write(json.dumps(rec) + "\n"); out.flush(); print(json.dumps(rec), flush=True)
    return rec

if mode == "scaling":
    dll2, dll1, outdir = sys.argv[2], sys.argv[3], sys.argv[4]
    timeout = float(sys.argv[5]) if len(sys.argv) > 5 else 120.0
    os.makedirs(outdir, exist_ok=True); out = open(os.path.join(outdir, "results.jsonl"), "a")
    configs = [("mono", dll2, "v2", "Dcsh", "v2"), ("csynth", dll2, "v2", "Dcsh", "v2"),
               ("sym", dll2, "v2", "Dcsh", "v2"), ("sym", dll2, "v2", "Dcsh", "v2chain"), ("sym", dll2, "v2", "Natural", "v2"),
               ("sym", dll1, "v1", "Dcsh", "v1"), ("csym", dll2, "v2", "Dcsh", "v2"), ("csym", dll1, "v1", "Dcsh", "v1")]
    for fam in fams:
        dead = set()
        for n in families[fam]:
            res = {}
            for c in configs:
                if c in dead: continue
                method, dll, version, vo, variant = c
                res[c] = run(out, dll, version, fam, n, method, vo=vo, variant=variant, tmo=timeout)
                if res[c]["status"] != "ok": dead.add(c)
            mono = res.get(configs[0])
            if mono and mono["status"] == "ok" and mono["median_ms"] < 15000 and "verify" not in dead:
                v = run(out, dll2, "v2", fam, n, "verify", tmo=timeout * 2)
                if v["status"] != "ok": dead.add("verify")
            if len(dead - {"verify"}) == len(configs): break
elif mode == "orders":
    dll2, outdir = sys.argv[2], sys.argv[3]
    order_timeout = float(sys.argv[4]) if len(sys.argv) > 4 else 60.0
    os.makedirs(outdir, exist_ok=True); out = open(os.path.join(outdir, "results.jsonl"), "a")
    for fam in fams:
        chosen = None
        for n in families[fam]:
            r = run(out, dll2, "v2", fam, n, "sym", budget="0.5", tmo=30, tag="probe")
            if r["status"] != "ok" or r["median_ms"] > 1000: break
            chosen = n
        chosen = chosen or families[fam][0]
        print("order size", fam, chosen, flush=True)
        for vo in var_orders:
            for eo in edge_orders:
                run(out, dll2, "v2", fam, chosen, "sym", vo, eo, budget="3", tmo=order_timeout, tag="orders")
else:
    raise SystemExit("mode must be scaling or orders")
print("DONE", flush=True)
open(os.path.join(outdir, "DONE"), "w").write(time.strftime("%Y-%m-%d %H:%M:%S"))
