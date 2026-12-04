"""Plots/CSVs for bench_driver_v2.py. Usage: python3 make_plots_v2.py <scaling_dir> <orders_dir> <outdir>"""
import json, math, os, sys
import pandas as pd
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

sdir, odir, outdir = sys.argv[1], sys.argv[2], sys.argv[3]
os.makedirs(outdir, exist_ok=True)
load = lambda d: pd.DataFrame([json.loads(l) for l in open(os.path.join(d, "results.jsonl"))]) if os.path.exists(os.path.join(d, "results.jsonl")) else pd.DataFrame()
S, O = load(sdir), load(odir)
fams = ["transfer", "phil-fixed", "cluster", "phil-deadlock", "random"]
cfgs = ["mono-v2", "csynth-v2", "sym-v1", "sym-v2", "sym-v2-chain", "sym-v2-natural", "csym-v1", "csym-v2"]

if not S.empty:
    S.to_csv(os.path.join(outdir, "results.csv"), index=False)
    sc = S[(S.tag == "scaling") & (S.method != "verify")]
    ok = sc[sc.status == "ok"]
    cols = [c for c in ["median_ms", "peak_mb", "peak_used_nodes", "op_count", "image_ops", "sup_bdd_nodes", "supervisor_states"] if c in ok]
    ok[["family", "n", "config"] + cols].sort_values(["family", "config", "n"]).to_csv(os.path.join(outdir, "summary.csv"), index=False)
    # largest n solved per config
    rows = []
    for f in fams:
        for c in cfgs:
            x = ok[(ok.family == f) & (ok.config == c)]
            fail = sc[(sc.family == f) & (sc.config == c) & (sc.status != "ok")]
            if x.empty and fail.empty: continue
            r = x.loc[x.n.idxmax()] if not x.empty else None
            rows.append({"family": f, "config": c, "max_n_ok": None if r is None else int(r.n),
                         "median_ms_at_max": None if r is None else r.median_ms, "peak_mb_at_max": None if r is None else r.peak_mb,
                         "peak_nodes_at_max": None if r is None else r.get("peak_used_nodes"),
                         "first_failure": None if fail.empty else f"{fail.iloc[0].status}@{int(fail.iloc[0].n)}"})
    pd.DataFrame(rows).to_csv(os.path.join(outdir, "max_size.csv"), index=False)
    # before/after at the largest n where v1 and v2 both finished
    ba = []
    for f in fams:
        for m in ["sym", "csym"]:
            a, b = ok[(ok.family == f) & (ok.config == f"{m}-v1")], ok[(ok.family == f) & (ok.config == f"{m}-v2")]
            common = sorted(set(a.n) & set(b.n))
            if not common: continue
            n = common[-1]; ra, rb = a[a.n == n].iloc[0], b[b.n == n].iloc[0]
            ba.append({"family": f, "method": m, "n": n, "v1_ms": ra.median_ms, "v2_ms": rb.median_ms, "v1_mb": ra.peak_mb, "v2_mb": rb.peak_mb,
                       "v1_peak_nodes": ra.get("peak_used_nodes"), "v2_peak_nodes": rb.get("peak_used_nodes"),
                       "v1_max_n": int(a.n.max()), "v2_max_n": int(b.n.max())})
    pd.DataFrame(ba).to_csv(os.path.join(outdir, "before_after.csv"), index=False)
    ver = S[S.method == "verify"]
    if not ver.empty:
        ver[["family", "n", "status", "sym_equal", "csym_equal", "mono_states"]].to_csv(os.path.join(outdir, "verify.csv"), index=False)
    for metric, ylabel, fname in [("median_ms", "median time (ms)", "time_vs_size.png"), ("peak_mb", "peak RSS (MB)", "memory_vs_size.png"),
                                  ("peak_used_nodes", "peak used BDD nodes", "bdd_peak_vs_size.png"), ("op_count", "BDD operations", "bdd_ops_vs_size.png")]:
        if metric not in ok: continue
        fig, axes = plt.subplots(1, len(fams), figsize=(5 * len(fams), 4))
        for ax, f in zip(axes, fams):
            for c in cfgs:
                x = ok[(ok.family == f) & (ok.config == c)].sort_values("n")
                x = x[x[metric].notna() & (x[metric] > 0)]
                if x.empty: continue
                ax.plot(x.n, x[metric], marker="o", ms=3, label=c, ls="--" if c.endswith("v1") else "-")
            ax.set_yscale("log"); ax.set_xscale("log", base=2); ax.set_title(f); ax.set_xlabel("n"); ax.set_ylabel(ylabel)
        axes[0].legend(fontsize=7); fig.tight_layout(); fig.savefig(os.path.join(outdir, fname), dpi=110); plt.close(fig)

if not O.empty:
    o = O[O.tag == "orders"].copy()
    o.to_csv(os.path.join(outdir, "orders.csv"), index=False)
    vos = ["Natural", "ReverseNatural", "WeightedCuthillMcKee", "ReverseWeightedCuthillMcKee", "Sloan", "ReverseSloan", "Dcsh"]
    eos = ["Model", "ReverseModel", "Sorted", "ReverseSorted", "Random"]
    tmo = 60000.0
    o["t"] = o.apply(lambda r: r.median_ms if r.status == "ok" else tmo, axis=1)
    # score: geometric mean over families of time / best time in that family (timeouts count as the timeout)
    rows = []
    for vo in vos:
        for eo in eos:
            ratios, rec = [], {"vorder": vo, "eorder": eo}
            for f in fams:
                x = o[(o.family == f)]
                if x.empty: continue
                best = x.t.min(); y = x[(x.vorder == vo) & (x.eorder == eo)]
                if y.empty: continue
                r = y.iloc[0]
                rec[f] = (f"{r.median_ms:.0f}" if r.status == "ok" else r.status)
                rec[f + "_peak"] = r.get("peak_used_nodes") if r.status == "ok" else None
                ratios.append(r.t / best)
            rec["geo_mean_slowdown"] = math.exp(sum(map(math.log, ratios)) / len(ratios)) if ratios else None
            rec["timeouts"] = int(((o.vorder == vo) & (o.eorder == eo) & (o.status != "ok")).sum())
            rows.append(rec)
    T = pd.DataFrame(rows).sort_values("geo_mean_slowdown")
    T.to_csv(os.path.join(outdir, "orders_table.csv"), index=False)
    sizes = o.groupby("family").n.first().to_dict()
    pd.Series(sizes).to_csv(os.path.join(outdir, "orders_sizes.csv"))
    fig, axes = plt.subplots(1, len(fams), figsize=(4.2 * len(fams), 4.5))
    for ax, f in zip(axes, fams):
        x = o[o.family == f]
        if x.empty: ax.set_axis_off(); continue
        M = [[math.log10(max(1.0, x[(x.vorder == vo) & (x.eorder == eo)].t.iloc[0])) if not x[(x.vorder == vo) & (x.eorder == eo)].empty else float("nan") for eo in eos] for vo in vos]
        im = ax.imshow(M, cmap="viridis_r", aspect="auto")
        ax.set_xticks(range(len(eos))); ax.set_xticklabels(eos, rotation=45, ha="right", fontsize=7)
        ax.set_yticks(range(len(vos))); ax.set_yticklabels(vos, fontsize=7)
        ax.set_title(f"{f} n={sizes.get(f)} (log10 ms)", fontsize=9)
        for i in range(len(vos)):
            for j in range(len(eos)):
                y = x[(x.vorder == vos[i]) & (x.eorder == eos[j])]
                if not y.empty: ax.text(j, i, "TO" if y.iloc[0].status != "ok" else f"{y.iloc[0].median_ms:.0f}", ha="center", va="center", fontsize=6, color="w")
        fig.colorbar(im, ax=ax, fraction=0.04)
    fig.tight_layout(); fig.savefig(os.path.join(outdir, "orders_heatmap.png"), dpi=110); plt.close(fig)
print("plots done", os.listdir(outdir))
