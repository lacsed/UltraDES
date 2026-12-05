"""Runs the compositional-vs-on-the-fly benchmark (one process per case, hard timeout) and writes results.jsonl.
Meant for a Colab VM (never the local box). Usage: python3 bench_driver.py <dll> <outdir> [timeout_s]"""
import json, os, subprocess, sys, time

dll, outdir = sys.argv[1], sys.argv[2]
timeout = float(sys.argv[3]) if len(sys.argv) > 3 else 180.0
os.makedirs(outdir, exist_ok=True)
out = open(os.path.join(outdir, "results.jsonl"), "a")
env = dict(os.environ, DOTNET_GCHeapHardLimit=hex(10 * 1024**3), DOTNET_TieredPGO="1")

families = {
    "transfer": [2, 3, 4, 6, 8, 10, 12, 14, 16, 18, 20, 22, 24, 28, 32, 40, 48, 64],
    "cluster": [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 14, 16, 20, 24, 32],
    "cluster-deadlock": [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 14, 16, 20, 24, 32],
    "phil-deadlock": [3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 16, 18, 20, 24, 28, 32],
    "phil-fixed": [3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 16, 18, 20, 24, 28, 32],
    "random": [4, 6, 8, 10, 12, 14, 16, 18, 20, 24, 28, 32, 40, 48, 64],
}
only = os.environ.get("FAMILIES")
for fam, ns in families.items():
    if only and fam not in only.split(","):
        continue
    dead = set()
    for n in ns:
        for method in ("otf", "comp", "size"):
            if method in dead:
                continue
            t0 = time.time()
            rec = {"family": fam, "n": n, "method": method}
            try:
                p = subprocess.run(["dotnet", dll, fam, str(n), method, "30"], capture_output=True, text=True,
                                   timeout=timeout, env=env)
                if p.returncode == 0 and p.stdout.strip():
                    rec = json.loads(p.stdout.strip().splitlines()[-1])
                    rec["status"] = "ok"
                    if rec.get("capped"):
                        dead.add(method)  # the product counter hit its cap; larger n would only cap again
                else:
                    err = (p.stderr or p.stdout).strip().splitlines()
                    rec["status"] = "oom" if any("OutOfMemory" in l or "Out of memory" in l for l in err) else "error"
                    rec["error"] = " | ".join(err[-3:])[:400]
                    dead.add(method)
            except subprocess.TimeoutExpired:
                rec["status"] = "timeout"
                dead.add(method)
            rec["wall_s"] = round(time.time() - t0, 2)
            out.write(json.dumps(rec) + "\n"); out.flush()
            print(json.dumps(rec), flush=True)
        if {"otf", "comp"} <= dead:
            break
print("DONE", flush=True)
open(os.path.join(outdir, "DONE"), "w").write(time.strftime("%Y-%m-%d %H:%M:%S"))
