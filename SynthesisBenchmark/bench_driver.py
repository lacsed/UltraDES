"""Runs the compositional-vs-monolithic synthesis benchmark (one process per case, hard timeout) -> results.jsonl.
Meant for a Colab VM (never the local box). Usage: python3 bench_driver.py <dll> <outdir> [timeout_s]"""
import json, os, subprocess, sys, time

dll, outdir = sys.argv[1], sys.argv[2]
timeout = float(sys.argv[3]) if len(sys.argv) > 3 else 180.0
os.makedirs(outdir, exist_ok=True)
out = open(os.path.join(outdir, "results.jsonl"), "a")
env = dict(os.environ, DOTNET_GCHeapHardLimit=hex(10 * 1024**3), DOTNET_TieredPGO="1")

families = {
    "transfer": [2, 3, 4, 6, 8, 10, 12, 14, 16, 20, 24, 32, 48, 64, 96, 128],
    "cluster": [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 14, 16, 20],
    "phil-deadlock": [3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 14, 16, 20],
    "phil-fixed": [3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 14, 16, 20, 24, 32, 48, 64],
    "random": [4, 6, 8, 10, 12, 14, 16, 20, 24, 32, 48, 64, 96, 128],
}

def run(fam, n, method, budget="30"):
    t0 = time.time()
    rec = {"family": fam, "n": n, "method": method}
    try:
        p = subprocess.run(["dotnet", dll, fam, str(n), method, budget], capture_output=True, text=True, timeout=timeout, env=env)
        if p.returncode == 0 and p.stdout.strip():
            rec = json.loads(p.stdout.strip().splitlines()[-1]); rec["status"] = "ok"
        else:
            err = (p.stderr or p.stdout).strip().splitlines()
            rec["status"] = "oom" if any("OutOfMemory" in l or "Out of memory" in l for l in err) else "error"
            rec["error"] = " | ".join(err[:2] + ["..."] + err[-2:] if len(err) > 4 else err)[:600]  # exception type + innermost frames
    except subprocess.TimeoutExpired:
        rec["status"] = "timeout"
    rec["wall_s"] = round(time.time() - t0, 2)
    out.write(json.dumps(rec) + "\n"); out.flush(); print(json.dumps(rec), flush=True)
    return rec

only = os.environ.get("FAMILIES")
for fam, ns in families.items():
    if only and fam not in only.split(","):
        continue
    dead = set()
    for n in ns:
        res = {}
        for method in ("mono", "csynth"):
            if method in dead:
                continue
            res[method] = run(fam, n, method)
            if res[method]["status"] != "ok":
                dead.add(method)
        # equivalence check while the monolithic synthesis is still cheap enough to run twice more
        if "mono" in res and res["mono"]["status"] == "ok" and res["mono"]["median_ms"] < 40000 and "verify" not in dead:
            v = run(fam, n, "verify")
            if v["status"] != "ok":
                dead.add("verify")
        if {"mono", "csynth"} <= dead:
            break
print("DONE", flush=True)
open(os.path.join(outdir, "DONE"), "w").write(time.strftime("%Y-%m-%d %H:%M:%S"))
