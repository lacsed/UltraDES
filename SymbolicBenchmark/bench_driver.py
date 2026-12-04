"""Symbolic synthesis benchmark driver (one process per case, hard timeout) -> results.jsonl. Meant for Colab, never the box.
Usage: python3 bench_driver.py <dll> <outdir> [timeout_s] [order_timeout_s]
Part 1 (scaling): mono, csynth, sym (DCSH, reverse-model), sym (natural, reverse-model), csym (DCSH, reverse-model) and verify.
Part 2 (orders): every variable order x every edge order of the symbolic synthesis at one size per family."""
import json, os, subprocess, sys, time

dll, outdir = sys.argv[1], sys.argv[2]
timeout = float(sys.argv[3]) if len(sys.argv) > 3 else 120.0
order_timeout = float(sys.argv[4]) if len(sys.argv) > 4 else 60.0
os.makedirs(outdir, exist_ok=True)
out = open(os.path.join(outdir, "results.jsonl"), "a")
env = dict(os.environ, DOTNET_GCHeapHardLimit=hex(10 * 1024**3), DOTNET_TieredPGO="1")

families = {
    "transfer": [2, 4, 8, 12, 14, 16, 24, 32, 64, 128, 256, 512],
    "phil-fixed": [4, 8, 12, 14, 16, 20, 24, 32, 48, 64, 96],
    "cluster": [2, 4, 6, 8, 10, 11, 12, 14, 16, 20, 24, 32],
    "phil-deadlock": [4, 6, 8, 10, 12, 14, 16, 20, 24, 32],
    "random": [4, 8, 12, 14, 16, 20, 24, 32, 48, 64, 128],
}
order_sizes = {"transfer": 64, "phil-fixed": 24, "cluster": 12, "phil-deadlock": 14, "random": 24}
var_orders = ["Natural", "ReverseNatural", "WeightedCuthillMcKee", "ReverseWeightedCuthillMcKee", "Sloan", "ReverseSloan", "Dcsh"]
quick = os.environ.get("QUICK") == "1"  # time-boxed run (~25 min): smaller sizes, short budgets, global deadline
if quick:
    families = {"transfer": [2, 4, 8, 16, 32, 64, 128], "phil-fixed": [4, 8, 12, 16, 24, 32],
                "cluster": [2, 4, 6, 8, 10, 12], "phil-deadlock": [4, 6, 8, 10, 12, 14], "random": [4, 8, 12, 16, 24, 32]}
    order_sizes = {"transfer": 32, "phil-fixed": 16, "cluster": 8, "phil-deadlock": 10, "random": 16}
start = time.time()
scaling_deadline = float(os.environ.get("FAMILY_SCALING_DEADLINE_S", "1e9"))
total_deadline = float(os.environ.get("TOTAL_DEADLINE_S", "1e9"))
run_budget = os.environ.get("RUN_BUDGET", "20")
edge_orders = ["Model", "ReverseModel", "Sorted", "ReverseSorted", "Random"]

def run(fam, n, method, vo="Dcsh", eo="ReverseModel", tmo=None, budget=None, tag="scaling"):
    budget = budget or run_budget
    t0 = time.time()
    rec = {"family": fam, "n": n, "method": method, "vorder": vo, "eorder": eo}
    try:
        p = subprocess.run(["dotnet", dll, fam, str(n), method, vo, eo, budget], capture_output=True, text=True,
                           timeout=tmo or timeout, env=env)
        if p.returncode == 0 and p.stdout.strip():
            rec = json.loads(p.stdout.strip().splitlines()[-1]); rec["status"] = "ok"
        else:
            err = (p.stderr or p.stdout).strip().splitlines()
            rec["status"] = "oom" if any("OutOfMemory" in l or "Out of memory" in l for l in err) else "error"
            rec["error"] = " | ".join(err[:2] + ["..."] + err[-2:] if len(err) > 4 else err)[:600]
    except subprocess.TimeoutExpired:
        rec["status"] = "timeout"
    rec["wall_s"] = round(time.time() - t0, 2); rec["tag"] = tag
    if method in ("sym", "csym") and rec.get("status") == "ok":
        rec["label"] = f"{method}:{vo}:{eo}"
    out.write(json.dumps(rec) + "\n"); out.flush(); print(json.dumps(rec), flush=True)
    return rec

only = os.environ.get("FAMILIES")
configs = [("mono", "Dcsh", "ReverseModel"), ("csynth", "Dcsh", "ReverseModel"), ("sym", "Dcsh", "ReverseModel"),
           ("sym", "Natural", "ReverseModel"), ("csym", "Dcsh", "ReverseModel")]
for fam, ns in families.items():
    if only and fam not in only.split(","):
        continue
    dead = set(); fam_start = time.time()
    for n in ns:
        if time.time() - fam_start > scaling_deadline:
            print("scaling deadline reached", fam, n, flush=True); break
        res = {}
        for method, vo, eo in configs:
            key = (method, vo, eo)
            if key in dead:
                continue
            res[key] = run(fam, n, method, vo, eo)
            if res[key]["status"] != "ok":
                dead.add(key)
        mono = res.get(("mono", "Dcsh", "ReverseModel"))
        if mono and mono["status"] == "ok" and mono["median_ms"] < 15000 and "verify" not in dead:
            v = run(fam, n, "verify", tmo=timeout * 2)
            if v["status"] != "ok":
                dead.add("verify")
        if len(dead - {"verify"}) == len(configs):
            break
for fam in families:
    if only and fam not in only.split(","):
        continue
    n = order_sizes[fam]
    for vo in var_orders:
        for eo in edge_orders:
            if time.time() - start > total_deadline:
                break
            run(fam, n, "sym", vo, eo, tmo=order_timeout, budget="1" if quick else "5", tag="orders")
print("DONE", flush=True)
open(os.path.join(outdir, "DONE"), "w").write(time.strftime("%Y-%m-%d %H:%M:%S"))
