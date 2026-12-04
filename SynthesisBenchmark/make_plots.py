"""results.jsonl -> results.csv, summary.csv and PNG plots (log scale)."""
import json, os, sys
import pandas as pd
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

d = sys.argv[1]
df = pd.DataFrame([json.loads(l) for l in open(os.path.join(d, "results.jsonl")) if l.strip()])
df.to_csv(os.path.join(d, "results.csv"), index=False)

rows = []
for (fam, n), g in df.groupby(["family", "n"]):
    r = {"family": fam, "n": n}
    for m in ("mono", "csynth", "verify"):
        x = g[g.method == m]
        if x.empty: continue
        x = x.iloc[0]
        if x.status != "ok":
            r[f"{m}_status"] = x.status; continue
        if m == "verify":
            r["equal"] = bool(x["equal"]); r["conjunction_states"] = int(x.conjunction_states)
            continue
        r[f"{m}_ms"] = x.median_ms; r[f"{m}_peak_mb"] = round(x.peak_mb, 1); r[f"{m}_empty"] = bool(x["empty"])
        r[f"{m}_sup_states"] = int(x.supervisor_states)
        if m == "csynth":
            for k in ("initial_modules", "final_modules", "merges", "conflict_checks", "largest_supervisor_states", "largest_conflict_check_states"):
                r[k] = int(x[k])
    if "mono_ms" in r and "csynth_ms" in r:
        r["speedup_mono_over_csynth"] = round(r["mono_ms"] / r["csynth_ms"], 3)
    rows.append(r)
summary = pd.DataFrame(rows).sort_values(["family", "n"])
summary.to_csv(os.path.join(d, "summary.csv"), index=False)

def grid(title, fname, series, ylabel):
    fams = sorted(df.family.unique())
    cols = (len(fams) + 1) // 2
    fig, axes = plt.subplots(2, cols, figsize=(5 * cols, 8), squeeze=False)
    for ax, fam in zip(axes.flat, fams):
        s = summary[summary.family == fam]
        for col, lab, mk in series:
            if col in s:
                t = s.dropna(subset=[col]); ax.plot(t.n, t[col], marker=mk, label=lab)
        for col, c in (("mono_status", "C0"), ("csynth_status", "C1")):
            if col in s:
                for _, r in s[s[col].notna()].iterrows(): ax.axvline(r.n, ls=":", color=c)
        ax.set_yscale("log"); ax.set_title(fam); ax.set_xlabel("n"); ax.set_ylabel(ylabel); ax.grid(True, which="both", alpha=.3); ax.legend(fontsize=8)
    for ax in list(axes.flat)[len(fams):]: ax.axis("off")
    fig.suptitle(title); fig.tight_layout(); fig.savefig(os.path.join(d, fname), dpi=130)

grid("Median synthesis time vs size (log); dotted = timeout/OOM (blue mono, orange compositional)", "time_vs_size.png",
     [("mono_ms", "MonolithicSupervisor", "o"), ("csynth_ms", "CompositionalModularSupervisor", "s")], "median time (ms)")
grid("Supervisor size: monolithic vs modular (total and largest module)", "supervisor_size_vs_size.png",
     [("mono_sup_states", "monolithic supervisor states", "o"), ("csynth_sup_states", "modular: total states", "s"),
      ("largest_supervisor_states", "modular: largest module", "^"), ("largest_conflict_check_states", "largest conflict-check automaton", "x")], "states")
grid("Peak memory per process (includes ~35 MB .NET runtime)", "memory_vs_size.png",
     [("mono_peak_mb", "monolithic", "o"), ("csynth_peak_mb", "compositional", "s")], "peak RSS (MB)")
print(summary.to_string())
