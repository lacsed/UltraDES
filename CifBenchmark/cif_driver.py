#!/usr/bin/env python3
"""Driver for CifBenchmark on Colab.
Usage: cif_driver.py <mode> <CifBenchmark.dll> <models_dir> <out_dir> [timeout_s]
  mode = main    : default options (Dcsh, Model, Chaining, Efficient) + verify on the small models
         options : Dcsh+Model with every reachability algorithm x exclusion mode
         orders  : every variable order x edge order (Chaining, Efficient)
options/orders only run models whose main run was ok within CIF_SWEEP_MAX_MAIN_S (600 s / 120 s).
Appends one JSON line per run to <out_dir>/results.jsonl (status ok / timeout / error), resumable (skips done keys)."""
import json, os, subprocess, sys, time

MODELS = [
    ("swarm_aggregation", "swarm/swarm_aggregation.cif"), ("swarm_clustering", "swarm/swarm_clustering.cif"),
    ("swarm_segregation", "swarm/swarm_segregation.cif"), ("swarm_formation", "swarm/swarm_formation.cif"),
    ("multi_agent_formation", "multi_agent_formation/multi_agent_formation.cif"), ("agv", "agv/agv.cif"),
    ("ball_sorting", "ball_sorting/ball_sorting_adapted.cif"), ("themepark", "themepark/themepark.cif"),
    ("cluster_tool", "cluster_tool/cluster_tool.cif"), ("production_cell", "production_cell/production_cell.cif"),
    ("cmt_v2_n3_k1", "cat_mouse_tower/cat_mouse_tower_v2_n3_k1.cif"), ("adas", "adas/adas.cif"),
    ("cmt_v1_n3_k2", "cat_mouse_tower/cat_mouse_tower_v1_n3_k2.cif"), ("lithography_init", "lithography_init/lithography_init.cif"),
    ("bridge", "bridge/requirements.cif"), ("festo", "festo/all_stations.cif"), ("waterway_lock", "waterway_lock/waterway_lock.cif"),
]
SMALL = {"swarm_aggregation", "swarm_clustering", "swarm_segregation", "swarm_formation", "multi_agent_formation", "agv",
         "ball_sorting", "themepark"}
VORDERS = ["Dcsh", "Natural", "ReverseNatural", "WeightedCuthillMcKee", "ReverseWeightedCuthillMcKee", "Sloan", "ReverseSloan"]
EORDERS = ["Model", "ReverseModel", "Sorted", "ReverseSorted", "Random"]

def main():
    mode, dll, mdir, out = sys.argv[1:5]
    tmo = float(sys.argv[5]) if len(sys.argv) > 5 else 1800
    os.makedirs(out, exist_ok=True)
    res = os.path.join(out, "results.jsonl")
    done = set()
    if os.path.exists(res):
        for l in open(res):
            try:
                r = json.loads(l); done.add(r["key"])
            except Exception: pass
    # options/orders: only models whose default (main) run finished ok within a wall budget,
    # read from the sibling main/results.jsonl (keeps the sweep bounded on Colab).
    eligible = None
    if mode in ("options", "orders"):
        cap = float(os.environ.get("CIF_SWEEP_MAX_MAIN_S", "600" if mode == "options" else "120"))
        mres = os.path.join(os.path.dirname(os.path.abspath(out)), "main", "results.jsonl")
        if os.path.exists(mres):
            eligible = set()
            for l in open(mres):
                try: r = json.loads(l)
                except Exception: continue
                if r.get("args", [""])[0] != "verify" and r.get("status") == "ok" and r.get("wall_s", 1e9) <= cap:
                    eligible.add(r["model"])
            print("eligible", mode, sorted(eligible), flush=True)
    jobs = []
    models = list(reversed(MODELS)) if os.environ.get("CIF_REVERSE") else MODELS  # lets two drivers share a sweep from both ends
    for name, f in models:
        if eligible is not None and name not in eligible: continue
        if mode == "main":
            jobs.append((name, f, ["Dcsh", "Model", "Chaining", "Efficient", "20"]))
            if name in SMALL and not os.environ.get("CIF_SKIP_VERIFY"): jobs.append((name, f, ["verify"]))
        elif mode == "options":
            for ra in ["Chaining", "Saturation", "Legacy"]:
                for ex in ["Efficient", "Naive"]:
                    jobs.append((name, f, ["Dcsh", "Model", ra, ex, "10"]))
        elif mode == "orders":
            for vo in VORDERS:
                for eo in EORDERS:
                    jobs.append((name, f, [vo, eo, "Chaining", "Efficient", "10"]))
    for name, f, a in jobs:
        key = name + "|" + "|".join(a[:4])
        if key in done: continue
        t0 = time.time()
        limit = min(tmo, 300) if a[0] == "verify" else tmo  # explicit expansion: cap at 5 min
        cmd = ["timeout", "-s", "KILL", str(int(limit)), "dotnet", dll, os.path.join(mdir, f), name] + a
        p = subprocess.run(cmd, capture_output=True, text=True)
        wall = time.time() - t0
        line = next((l for l in p.stdout.splitlines() if l.startswith("{")), None)
        if line:
            r = json.loads(line); r["status"] = "ok"
        else:
            r = {"model": name, "args": a, "status": "timeout" if p.returncode in (-9, 137) or wall >= limit - 1 else "error",
                 "stderr": p.stderr[-2000:]}
        r["key"] = key; r["wall_s"] = wall; r["mode"] = mode
        with open(res, "a") as fh: fh.write(json.dumps(r) + "\n")
        print(key, r["status"], round(wall, 1), flush=True)

if __name__ == "__main__":
    main()
