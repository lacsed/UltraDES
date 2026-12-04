"""results.jsonl -> results.csv, summary.csv and PNG plots (time vs n, log scale; largest intermediate vs product states)."""
import json, os, sys
import pandas as pd
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

d = sys.argv[1]
rows = [json.loads(l) for l in open(os.path.join(d, "results.jsonl")) if l.strip()]
df = pd.DataFrame(rows)
df.to_csv(os.path.join(d, "results.csv"), index=False)

ok = df[df.status == "ok"]
piv = []
for (fam, n), g in df.groupby(["family", "n"]):
    r = {"family": fam, "n": n}
    for m in ("otf", "comp", "size"):
        x = g[g.method == m]
        if x.empty: continue
        x = x.iloc[0]
        if x.status != "ok":
            r[f"{m}_status"] = x.status; continue
        if m == "size":
            r["product_states"] = int(x.product_states); r["size_capped"] = bool(x.capped)
        else:
            r[f"{m}_ms"] = x.median_ms; r[f"{m}_peak_mb"] = round(x.peak_mb, 1); r[f"{m}_conflicting"] = bool(x.conflicting)
            if m == "comp": r["largest_intermediate"] = int(x.largest_intermediate)
    if "otf_conflicting" in r and "comp_conflicting" in r:
        r["agree"] = r["otf_conflicting"] == r["comp_conflicting"]
    if "otf_ms" in r and "comp_ms" in r:
        r["speedup_otf_over_comp"] = round(r["otf_ms"] / r["comp_ms"], 3)
    piv.append(r)
summary = pd.DataFrame(piv).sort_values(["family", "n"])
summary.to_csv(os.path.join(d, "summary.csv"), index=False)

fams = sorted(df.family.unique())
fig, axes = plt.subplots(2, (len(fams) + 1) // 2, figsize=(5 * ((len(fams) + 1) // 2), 8), squeeze=False)
for ax, fam in zip(axes.flat, fams):
    s = summary[summary.family == fam]
    for m, lab in (("otf", "IsConflicting (on-the-fly)"), ("comp", "IsConflictingCompositional")):
        if f"{m}_ms" in s:
            t = s.dropna(subset=[f"{m}_ms"])
            ax.plot(t.n, t[f"{m}_ms"], marker="o", label=lab)
        if f"{m}_status" in s:
            to = s[s[f"{m}_status"].notna()]
            for _, r in to.iterrows():
                ax.axvline(r.n, ls=":", color="C0" if m == "otf" else "C1")
    ax.set_yscale("log"); ax.set_title(fam); ax.set_xlabel("n"); ax.set_ylabel("median time (ms)"); ax.grid(True, which="both", alpha=.3)
    ax.legend(fontsize=8)
for ax in list(axes.flat)[len(fams):]: ax.axis("off")
fig.suptitle("Median time vs size (log scale); dotted line = timeout/OOM")
fig.tight_layout(); fig.savefig(os.path.join(d, "time_vs_size.png"), dpi=130)

fig, axes = plt.subplots(2, (len(fams) + 1) // 2, figsize=(5 * ((len(fams) + 1) // 2), 8), squeeze=False)
for ax, fam in zip(axes.flat, fams):
    s = summary[summary.family == fam]
    if "product_states" in s:
        t = s.dropna(subset=["product_states"]); ax.plot(t.n, t.product_states, marker="o", label="reachable product states")
    if "largest_intermediate" in s:
        t = s.dropna(subset=["largest_intermediate"]); ax.plot(t.n, t.largest_intermediate, marker="s", label="largest intermediate (compositional)")
    ax.set_yscale("log"); ax.set_title(fam); ax.set_xlabel("n"); ax.set_ylabel("states"); ax.grid(True, which="both", alpha=.3); ax.legend(fontsize=8)
for ax in list(axes.flat)[len(fams):]: ax.axis("off")
fig.suptitle("State-space size: monolithic product vs largest compositional intermediate")
fig.tight_layout(); fig.savefig(os.path.join(d, "states_vs_size.png"), dpi=130)

fig, axes = plt.subplots(2, (len(fams) + 1) // 2, figsize=(5 * ((len(fams) + 1) // 2), 8), squeeze=False)
for ax, fam in zip(axes.flat, fams):
    s = summary[summary.family == fam]
    for m, lab in (("otf", "on-the-fly"), ("comp", "compositional")):
        if f"{m}_peak_mb" in s:
            t = s.dropna(subset=[f"{m}_peak_mb"]); ax.plot(t.n, t[f"{m}_peak_mb"], marker="o", label=lab)
    ax.set_yscale("log"); ax.set_title(fam); ax.set_xlabel("n"); ax.set_ylabel("peak RSS (MB)"); ax.grid(True, which="both", alpha=.3); ax.legend(fontsize=8)
for ax in list(axes.flat)[len(fams):]: ax.axis("off")
fig.suptitle("Peak memory per process (includes .NET runtime, ~35 MB baseline)")
fig.tight_layout(); fig.savefig(os.path.join(d, "memory_vs_size.png"), dpi=130)
print(summary.to_string())
