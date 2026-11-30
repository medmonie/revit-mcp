r"""Probe (Revit 2027): which crank settings Revit can solve on a straight bar. Detached copy, closed without saving.
Output tests\results\live_crank_probe.txt."""
import json, sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "server"))
import bridge_client  # noqa: E402

FOLDER = r"C:\Users\mohamed.hamed\Desktop\New folder\detached\detached"
conn = bridge_client.pin()
call = lambda m, p=None, timeout=1800: bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)
files = [f for f in call("model_files", {"folder": FOLDER}).get("files", []) if "-S-" in f.get("file", "") and not f.get("savedInLaterVersion")]
o = call("model_open", {"path": files[0]["path"], "activate": True})
doc = o["documentId"]
def edit(ops, dry=False):
    r = call("edit", {"document_id": doc, "dry_run": dry, "operations": ops})
    return r
lv = sorted(call("list_levels", {"document_id": doc})["levels"], key=lambda l: l["elevation"])[0]
E = lv["elevation"]
beams = [t for t in call("list_types", {"category": "framing", "document_id": doc})["types"] if "concrete" in (t["family"] + t["type"]).lower()]
X, Y = 200000, 200000
r = edit([{"op": "beam_create", "type": str(beams[0]["id"]), "level": lv["name"], "z_justification": "center", "beams": [{"start": [X, Y, E + 3000], "end": [X + 8000, Y, E + 3000]}]}])
beam = r["results"][0]["result"]["ids"][0]
r = edit([{"op": "rebar_from_curves", "host": beam, "bar": "T16", "bars": [{"points": [[X + 300, Y, E + 3000], [X + 7700, Y, E + 3000]]}]}])
bar = r["results"][0]["result"]["items"][0]["id"]
r = edit([{"op": "rebar_beam", "ids": [beam], "bottom_bar": "T16", "bottom_count": 2, "top_bar": "T16", "top_count": 2, "stirrup": "R10", "stirrup_spacing": 200, "cover": 40, "ends": "none"}])
beam_bars = r["results"][0]["result"]["items"][0]["rebarIds"][:1]
types = [("A r6 l10 o1", {"ratio": 6, "length_multiplier": 10, "offset_multiplier": 1}),
         ("B r6 l40 o1", {"ratio": 6, "length_multiplier": 40, "offset_multiplier": 1}),
         ("C r10 l20 o2", {"ratio": 10, "length_multiplier": 20, "offset_multiplier": 2}),
         ("D defaults", {})]
for name, vals in types:
    print(name, json.dumps(edit([{"op": "crank_type_create", "name": name, **vals}]).get("results", [{}])[0].get("result")), flush=True)
cases = []
for name, _ in types:
    for target, ids in (("curve bar", [bar]), ("rebar_beam bar", beam_bars)):
        for end in ("start", "both"):
            for extra in ({}, {"straight_length": 200}, {"crank_length": 300}):
                r = edit([{"op": "rebar_crank_set", "ids": ids, "end": end, "crank_type": name, **extra}], dry=True)
                ok = bool(r.get("succeeded") or r.get("previewSucceeded")) and not r.get("error")
                res = (r.get("results") or r.get("resultsBeforeRollback") or [{}])[0].get("result") or {}
                cases.append((name, target, end, extra, ok, r.get("error") or r.get("errors") or r.get("revitErrors"), res.get("items", [{}])[0].get("ends") if res else None))
for c in cases:
    print(json.dumps(c, default=str)[:600], flush=True)
call("model_new", {"activate": True})
print(call("model_close", {"document_id": doc, "discard_changes": True}))
