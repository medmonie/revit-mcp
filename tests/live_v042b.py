r"""0.42.x test (any year, any KTR15 G26 E / HV / PL / FF set) on the models Mohamed has open in Revit 2024 (KTR15 G26 detached copies: E, HV with the FR link, PL, FF).
Reads, and DRY RUN edits only (run and rolled back; nothing is changed or saved). Output tests\results\live_v042b.txt.
"""
import json
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402

FAILED = []
conn = bridge_client.pin()
P = bridge_client.call("ping", connection=conn)
REVIT = str(P.get("revitVersion"))
print("Revit", REVIT, "bridge", P.get("bridgeVersion"), flush=True)


def call(m, p=None, timeout=900):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def out(title, v, limit=2500):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:400]}", flush=True)
    if not ok:
        FAILED.append(title)


if not str(P.get("bridgeVersion", "")).startswith("0.42."):
    raise SystemExit("This test needs bridge 0.42.x.")
docs = call("list_documents")["documents"]
initial_dirty = {d["documentId"]: d["unsaved"] for d in docs}
D = {}
for d in docs:
    for key, tag in (("E", "-B-E-GN-"), ("HV", "-B-M-HV-"), ("PL", "-B-M-PL-"), ("FF", "-B-M-FF-")):
        if tag in d["title"]:
            if key in D:
                raise SystemExit(f"More than one open document matches fixture {key}.")
            D[key] = d["documentId"]
if {"E", "HV", "PL", "FF"} - D.keys():
    raise SystemExit("Open all four fixture models before starting this test.")
print("models:", {k: v[:12] for k, v in D.items()}, flush=True)


def read(key, m, p=None, timeout=900):
    return call(m, {**(p or {}), "document_id": D[key]}, timeout=timeout)


# ---------------------------------------------------------------- bug 1: counts by level, category honoured
q = read("E", "mep_quantities", {"category": "Lighting Fixtures", "group_by": "level"})
out("E mep_quantities Lighting Fixtures by level", q)
cats = [c.get("category") for c in q.get("counts") or []]
check("counts only the category asked", cats == ["Lighting Fixtures"], cats)
bg = ((q.get("counts") or [{}])[0].get("byGroup")) or []
check("counts grouped by level", len(bg) > 1 and sum(g["count"] for g in bg) == (q.get("counts") or [{}])[0].get("count"), bg[:6])

# ---------------------------------------------------------------- bug 2: unwired loads show their level
ec = read("E", "electrical_circuits", {"limit": 50})
un = ec.get("unassigned") or []
out("E unassigned loads (first 5)", un[:5])
check("unwired loads have a level", un and sum(1 for u in un if u.get("level")) >= 0.9 * len(un), f"{sum(1 for u in un if u.get('level'))} of {len(un)}")

# ---------------------------------------------------------------- bug 3: run slope and reference level (any sloped pipe)
pl_pipes = read("PL", "get_elements", {"category": "Pipes", "limit": 3000, "params": ["Start Middle Elevation", "System Type"]}).get("elements") or []
el = next((e for e in pl_pipes if (e.get("location") or {}).get("slopePercent") not in (None, 0)
           and (e.get("params") or {}).get("Start Middle Elevation") is not None), {})
out("PL sloped pipe", el)
loc = el.get("location") or {}
rl = loc.get("referenceLevel") or {}
mid = (el.get("params") or {}).get("Start Middle Elevation")
if loc.get("start"):
    (x0, y0, z0), (x1, y1, z1) = loc["start"], loc["end"]
    geo = abs(z1 - z0) / max(((x1 - x0) ** 2 + (y1 - y0) ** 2) ** 0.5, 1e-9) * 100
else:
    geo = None
check("run reports slope % matching its geometry", geo is not None and abs(loc["slopePercent"] - geo) < 0.01 * max(geo, 1), f"{loc.get('slopePercent')} vs {geo}")
check("reference level elevation explains the level-relative parameters",
      rl.get("elevation") is not None and mid is not None and abs((z0 - rl["elevation"]) - mid) < 2, f"{loc.get('start')} {rl} {mid}")

# ---------------------------------------------------------------- bug 4: link clashes default host categories
links = (read("HV", "list_links").get("revitLinks") or [])
if links:
    lc = read("HV", "link_clashes", {"link": links[0]["id"], "max_seconds": 120, "limit": 20}, timeout=1200)
    out("HV link_clashes (defaults)", {k: lc.get(k) for k in ("hostCategories", "hostElementsInScope", "scanned", "clashCount", "byCategories", "complete", "resumeAfter")})
    check("MEP host elements are checked by default", (lc.get("hostElementsInScope") or 0) > 100 and "Ducts" in (lc.get("hostCategories") or []), lc.get("hostElementsInScope"))
else:
    print("HV has no Revit link: link_clashes default check skipped", flush=True)

# ---------------------------------------------------------------- new: sprinklers
cbc = read("FF", "count_by_category").get("categories") or {}
sp = read("FF", "sprinklers", {"limit": 5})
out("FF sprinklers", sp, 4000)
check("sprinklers counted (same as count_by_category)", sp.get("sprinklers") == cbc.get("Sprinklers", 0), f"{sp.get('sprinklers')} vs {cbc.get('Sprinklers')}")
if sp.get("sprinklers"):
    check("sprinklers by system and level", bool(sp.get("bySystem")) and bool(sp.get("byLevel")))
else:
    print("this FF model has no sprinklers: by-system / by-level check skipped", flush=True)
spp = read("FF", "sprinklers", {"problems_only": True, "limit": 5})
check("problems_only lists only problem heads", all((r.get("connected") is False) or r.get("system") in (None, "") or r.get("flowLps") is None for r in spp.get("rows") or []))

# ---------------------------------------------------------------- new: hosting check
hc = read("E", "hosting_check", {"limit": 5})
out("E hosting_check", hc, 4000)
check("hosting_check counts hosted families", (hc.get("hostedChecked") or 0) > 0, hc.get("hostedChecked"))
items = hc.get("orphanedItems") or []
if items:
    g = read("E", "get_element", {"id": items[0]["id"]})
    check("an orphaned item really has no host", (g.get("parameters") or {}).get("Host Id") is None, (g.get("parameters") or {}).get("Host"))
else:
    print("E has no orphaned hosted families", flush=True)

# ---------------------------------------------------------------- new: mep_slope_set (dry runs on PL, the active model)
pd = D["PL"]
if call("ping").get("documentId") != pd:
    raise SystemExit("Activate the PL fixture before starting slope previews.")


def wait_edit(d):
    for i in range(150):
        try:
            if call("get_edit_permission", timeout=60).get("editingAllowed"):
                return
        except Exception as exc:
            print("waiting for Revit:", str(exc)[:120], flush=True)
        if i == 0:
            print("Asking for edit permission: click Yes in Revit ...", flush=True)
            try:
                call("edit", {"document_id": d, "dry_run": True, "operations": [{"op": "view_3d_create", "name": "probe"}]}, timeout=60)
            except Exception as exc:
                print("probe:", exc, flush=True)
        time.sleep(2)
    raise SystemExit("Edit permission was not granted before the timeout.")


wait_edit(pd)
pipes = read("PL", "get_elements", {"category": "Pipes", "limit": 3000, "params": ["System Type"]}).get("elements") or []
cand = [e for e in pipes if (e.get("location") or {}).get("slopePercent") is not None and 0.3 <= e["location"]["slopePercent"] <= 5
        and e["location"].get("length", 0) > 400 and "DR" in str(((e.get("params") or {}).get("System Type") or {}).get("name"))]
print("sloped drainage candidates:", len(cand), flush=True)
byid = {e["id"]: e for e in pipes}


def neighbours(eid):
    r = read("PL", "mep_connectors", {"ids": [eid]})
    res = []
    for it in r.get("items") or []:
        for c in it.get("connectors") or []:
            res += [t["id"] for t in c.get("connectedTo") or []]
    return res


def gentle(eid):
    e = byid.get(eid)
    sp = (e or {}).get("location", {}).get("slopePercent")
    return sp is not None and 0.3 <= sp <= 5


def find_chain(c0, avoid):
    ch, cur, seen = [c0], c0, {c0} | avoid
    for _ in range(2):
        nxt = None
        for f in neighbours(cur):
            if f in seen or f in byid:
                continue
            seen.add(f)
            for p2 in neighbours(f):
                if p2 not in seen and gentle(p2):
                    nxt = p2
                    break
            if nxt:
                break
        if not nxt:
            break
        ch.append(nxt)
        seen.add(nxt)
        cur = nxt
    return ch if len(ch) >= 2 else None


def edit(title, ops):
    try:
        res = call("edit", {"document_id": pd, "dry_run": True, "operations": ops})
    except Exception as exc:
        res = {"applied": False, "error": str(exc)}
    out(title, res, 3000)
    return res


def refused_cleanly(r):
    return not r.get("previewSucceeded") and any("connectivity" in str(e) or "direction" in str(e) for e in r.get("revitErrors") or [])


ok_chain, refused, tried = None, 0, 0
for c0 in cand[:60]:
    ch = find_chain(c0["id"], set())
    if not ch:
        continue
    tried += 1
    r = edit(f"DRY mep_slope_set 2 % on chain {ch}", [{"op": "mep_slope_set", "ids": ch, "slope": 2}])
    items = (((r.get("results") or [{}])[0].get("result")) or {}).get("items") or []
    if r.get("previewSucceeded") and len(items) == len(ch) and all(abs(i["slopeAfterPercent"] - 2) < 0.05
            and i["upstreamZ"] > i["downstreamZ"] for i in items):
        ok_chain = ch
        break
    if refused_cleanly(r):
        refused += 1
    if tried >= 6:
        break
print(f"chains tried {tried}, refused by Revit (fittings that cannot take the new angle) {refused}", flush=True)
check("a drainage chain re-sloped to 2 % (dry run)", ok_chain is not None, ok_chain)

single_ok = False
for rid in (ok_chain or [])[:3] + [c["id"] for c in cand[:8]]:
    r = edit(f"DRY mep_slope_set 1.5 % on run {rid}", [{"op": "mep_slope_set", "ids": [rid], "slope": 1.5}])
    it = ((((r.get("results") or [{}])[0].get("result")) or {}).get("items") or [{}])[0]
    if r.get("previewSucceeded") and abs(it.get("slopeAfterPercent", 0) - 1.5) < 0.05:
        single_ok = True
        break
    check(f"run {rid}: Revit's refusal is reported (nothing changed)", refused_cleanly(r), r.get("revitErrors"))
check("a single run re-sloped to 1.5 % (dry run)", single_ok)

if ok_chain:
    r = edit("DRY repeated pipe ID is refused", [{"op": "mep_slope_set", "ids": [ok_chain[0]] * 2, "slope": 2}])
    check("duplicate IDs refused before moving pipes", "only once" in str(r.get("error", "")), r.get("error"))
    r = edit("DRY mep_slope_set with start_elevation 500 mm below (connected upstream end: warned)",
             [{"op": "mep_slope_set", "ids": [ok_chain[0]], "slope": 1, "start_elevation": -500}])
    w = " ".join(r.get("warnings") or [])
    check("start_elevation on a connected end is warned about", "start_elevation moves the connected upstream end" in w, w[:300])
    check("result is either applied or Revit's refusal is reported", r.get("previewSucceeded") or refused_cleanly(r), r.get("revitErrors"))

v = [e for e in pipes if (e.get("location") or {}).get("vertical")]
if v:
    r = edit("DRY mep_slope_set on a riser (refused)", [{"op": "mep_slope_set", "ids": [v[0]["id"]], "slope": 2}])
    check("riser refused", "vertical" in str(r.get("error", "")).lower(), r.get("error"))

after = call("list_documents")["documents"]
check("open documents and their unsaved flags match the initial snapshot",
      {d["documentId"]: d["unsaved"] for d in after} == initial_dirty, [(d["title"][:30], d["unsaved"]) for d in after])

print("ALL CHECKS AS EXPECTED" if not FAILED else "NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
