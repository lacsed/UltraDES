"""results.jsonl -> results.csv, summary.csv, orders.csv and PNG plots (log scale)."""
import json, os, sys
import pandas as pd
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

d = sys.argv[1]
df = pd.DataFrame([json.loads(l) for l in open(os.path.join(d, "results.jsonl")) if l.strip()])
df.to_csv(os.path.join(d, "results.csv"), index=False)
sc = df[df.tag == "scaling"]

def key(r):
    return r["method"] if r["method"] in ("mono", "csynth", "verify") else f'{r["method"]}-{r["vorder"]}'
sc = sc.assign(cfg=sc.apply(key, axis=1))
rows = []
for (fam, n), g in sc.groupby(["family", "n"]):
    r = {"family": fam, "n": n}
    for _, x in g.iterrows():
        c = x["cfg"]
        if x["status"] != "ok":
            r[f"{c}_status"] = x["status"]; continue
        if c == "verify":
            r["sym_equal"] = bool(x["sym_equal"]); r["csym_equal"] = bool(x["csym_equal"]); continue
        r[f"{c}_ms"] = x["median_ms"]; r[f"{c}_mb"] = round(x["peak_mb"], 1); r[f"{c}_states"] = x["supervisor_states"]
        for k in ("peak_used_nodes", "op_count", "sup_bdd_nodes", "merges", "order_used", "wes", "iterations"):
            if k in x and pd.notna(x[k]):
                r[f"{c}_{k}"] = x[k]
        if c == "mono":
            r["empty"] = bool(x["empty"])
    rows.append(r)
summary = pd.DataFrame(rows).sort_values(["family", "n"])
summary.to_csv(os.path.join(d, "summary.csv"), index=False)

series_cfg = [("mono", "MonolithicSupervisor", "o"), ("csynth", "CompositionalModular", "s"),
              ("sym-Dcsh", "Symbolic (DCSH)", "^"), ("sym-Natural", "Symbolic (natural order)", "v"),
              ("csym-Dcsh", "Compositional symbolic (DCSH)", "x")]
def grid(fname, title, suffix, ylabel, extra=()):
    fams = sorted(summary.family.unique()); cols = (len(fams) + 1) // 2
    fig, axes = plt.subplots(2, cols, figsize=(5.5 * cols, 8.5), squeeze=False)
    for ax, fam in zip(axes.flat, fams):
        s = summary[summary.family == fam]
        for c, lab, mk in list(series_cfg) + list(extra):
            col = c + suffix if suffix else c
            if col in s:
                t = s.dropna(subset=[col]); ax.plot(t.n, t[col].astype(float), marker=mk, label=lab)
        ax.set_yscale("log"); ax.set_xscale("log", base=2); ax.set_title(fam); ax.set_xlabel("n"); ax.set_ylabel(ylabel)
        ax.grid(True, which="both", alpha=.3); ax.legend(fontsize=7)
    for ax in list(axes.flat)[len(fams):]: ax.axis("off")
    fig.suptitle(title); fig.tight_layout(); fig.savefig(os.path.join(d, fname), dpi=130); plt.close(fig)

grid("time_vs_size.png", "Median synthesis time vs size (log-log)", "_ms", "median time (ms)")
grid("memory_vs_size.png", "Peak RSS per process (includes ~35 MB .NET runtime)", "_mb", "peak RSS (MB)")
grid("states_vs_size.png", "Supervisor: explicit/reachable states (solid) vs BDD nodes (dashed series)", "_states", "states",
     extra=[("sym-Dcsh_sup_bdd_nodes", "Symbolic supervisor BDD nodes", "D"), ("csym-Dcsh_sup_bdd_nodes", "Modular symbolic BDD nodes (sum)", "P")])
# BDD metrics plot
fams = sorted(summary.family.unique()); cols = (len(fams) + 1) // 2
fig, axes = plt.subplots(2, cols, figsize=(5.5 * cols, 8.5), squeeze=False)
for ax, fam in zip(axes.flat, fams):
    s = summary[summary.family == fam]
    for col, lab, mk in (("sym-Dcsh_peak_used_nodes", "peak used nodes (DCSH)", "^"), ("sym-Natural_peak_used_nodes", "peak used nodes (natural)", "v"),
                         ("sym-Dcsh_op_count", "operations (DCSH)", "s"), ("sym-Natural_op_count", "operations (natural)", "o")):
        if col in s:
            t = s.dropna(subset=[col]); ax.plot(t.n, t[col].astype(float), marker=mk, label=lab)
    ax.set_yscale("log"); ax.set_xscale("log", base=2); ax.set_title(fam); ax.set_xlabel("n"); ax.grid(True, which="both", alpha=.3); ax.legend(fontsize=7)
for ax in list(axes.flat)[len(fams):]: ax.axis("off")
fig.suptitle("BDD effort of the symbolic synthesis (Thuijsman et al. 2024 metrics)"); fig.tight_layout()
fig.savefig(os.path.join(d, "bdd_metrics_vs_size.png"), dpi=130); plt.close(fig)

# orders study
od = df[(df.tag == "orders")]
if not od.empty:
    od[["family", "n", "vorder", "eorder", "status", "median_ms", "op_count", "peak_used_nodes", "wes", "order_used"]].to_csv(
        os.path.join(d, "orders.csv"), index=False)
    fams = sorted(od.family.unique())
    fig, axes = plt.subplots(2, len(fams), figsize=(4.5 * len(fams), 8), squeeze=False)
    for j, fam in enumerate(fams):
        for i, metric in enumerate(("op_count", "peak_used_nodes")):
            ax = axes[i][j]
            t = od[(od.family == fam) & (od.status == "ok")].pivot_table(index="vorder", columns="eorder", values=metric)
            if t.empty: ax.axis("off"); continue
            im = ax.imshow(t.values.astype(float), aspect="auto", norm=matplotlib.colors.LogNorm())
            ax.set_xticks(range(len(t.columns))); ax.set_xticklabels(t.columns, rotation=60, fontsize=7)
            ax.set_yticks(range(len(t.index))); ax.set_yticklabels(t.index, fontsize=7)
            ax.set_title(f"{fam} n={int(od[od.family == fam].n.iloc[0])}: {metric}", fontsize=8); fig.colorbar(im, ax=ax)
    fig.suptitle("Variable order x edge order (timeouts left blank)"); fig.tight_layout()
    fig.savefig(os.path.join(d, "orders_heatmap.png"), dpi=130); plt.close(fig)
print(summary.to_string())
