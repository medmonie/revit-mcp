r"""0.60.0 in Revit (2024 or 2027) on a COPY of the Task 03 electrical model (copied to tests\results, closed WITHOUT
saving): home runs from wire_create, wire_set (tick marks, conductors, arc / chamfer, type), the electrical_wires read,
and conduit and cable tray runs that change size along the run (mep_route size_changes, transitions), with refusals.
Edit permission: Mohamed answers Revit's dialog; the test waits up to 30 minutes. Output tests\results\live_v060.txt.
"""
import json
import shutil
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "server"))
import bridge_client  # noqa: E402


FAILED, SKIPPED = [], []
conn = bridge_client.pin()
P = bridge_client.call("ping", connection=conn)
REV = str(P.get("revitVersion") or "")
IS2027 = REV.startswith("2027")
print("Revit", REV, "bridge", P.get("bridgeVersion"), flush=True)
RES = HERE / "results"
RES.mkdir(exist_ok=True)
doc = None


def call(m, p=None, timeout=900):
    return bridge_client.call(m, dict(p or {}), connection=conn, timeout=timeout)


def out(title, v, limit=2500):
    t = json.dumps(v, indent=1, default=str, ensure_ascii=False)
    print(f"===== {title}\n" + (t if len(t) < limit else t[:limit] + "\n... (truncated)"), flush=True)


def check(title, ok, detail=""):
    print(f"----- check {title}: {'OK' if ok else 'NOT AS EXPECTED'} {str(detail)[:600]}", flush=True)
    if not ok:
        FAILED.append(title)


def edit(title, ops, dry=False):
    try:
        r = call("edit", {"document_id": doc, "operations": ops, "dry_run": dry})
    except Exception as exc:
        r = {"applied": False, "error": str(exc)}
    out(title, r)
    return r


def res(r, i=0):
    return (((r.get("results") or [{}])[i]).get("result")) or {}


def err(r):
    return json.dumps(r, default=str)


def read(m, p=None):
    return call(m, {**(p or {}), "document_id": doc})


def allowed():
    try:
        return bool(call("get_edit_permission", timeout=60).get("editingAllowed"))
    except Exception:
        return False


def ensure_permission():
    if allowed():
        return
    print("Asking Revit for edit permission: Mohamed clicks Yes in Revit's dialog ...", flush=True)
    try:
        call("edit", {"document_id": doc, "dry_run": True, "operations": [{"op": "view_3d_create", "name": "MCP permission probe"}]}, timeout=60)
    except Exception as exc:
        print("probe:", exc, flush=True)
    for _ in range(900):
        if allowed():
            print("permission granted", flush=True)
            return
        time.sleep(2)
    raise SystemExit("Edit permission was not granted within 30 minutes; stopping.")





def info(title, v):
    print(f"----- INFO {title}: {str(v)[:600]}", flush=True)


def near(a, b, tol=0.6):
    return a is not None and b is not None and abs(a - b) < tol



SOURCE = Path(r"C:\Users\mohamed.hamed\Desktop\Revit MCP\Electrical\Mohamed Khaled-Task 03-67227036.rvt")
X0, Y0 = 150000, 170000   # an empty corner far from the building for the runs


def info(title, v):
    print(f"----- INFO {title}: {str(v)[:700]}", flush=True)


def near(a, b, tol=0.6):
    return a is not None and b is not None and abs(a - b) < tol


def types_of(category):
    try:
        return read("list_types", {"category": category, "limit": 300}).get("types", [])
    except Exception as exc:
        print(f"list_types {category}: {exc}", flush=True)
        return []


def pick(types, *words):
    for t in types:
        if all(w.lower() in f"{t.get('family')} : {t.get('type')}".lower() for w in words):
            return t
    return None


check("bridge 0.60 or later", tuple(int(x) for x in str(P.get("bridgeVersion") or "0.0").split(".")[:2]) >= (0, 60), P.get("bridgeVersion"))
if not SOURCE.exists():
    raise SystemExit("Task 03 model not found")
COPY = RES / f"task03_copy_v060_{REV[:4]}.rvt"
shutil.copyfile(SOURCE, COPY)
o = call("model_open", {"path": str(COPY), "activate": True}, timeout=1800)
out("model_open Task 03 copy", {k: o.get(k) for k in ("title", "documentId", "active", "alreadyOpen")})
if not o.get("documentId") or o.get("alreadyOpen") or not o.get("active"):
    raise SystemExit("The test needs a newly opened, active copy of Task 03. No test edits were sent to it.")
doc = o["documentId"]
ensure_permission()

levels = read("list_levels").get("levels", [])
lv = next((x["name"] for x in levels if "GROUND" in x["name"].upper()), levels[0]["name"])
views = read("list_views", {"limit": 300}).get("views", [])
gl = next((v for v in views if v["name"] == "01-Lighting - Ground Floor"), None)
pw = next((v for v in views if v["name"] == "01-Power - Ground Floor"), None)
ec = read("electrical_circuits", {"limit": 600})
circuits = ec.get("circuits") or []
lc = next((c for c in circuits if (c.get("panel") or "").startswith("LP-") and (c.get("panel") or "").endswith("-G") and (c.get("elementCount") or 0) >= 2), None)
pc = next((c for c in circuits if (c.get("panel") or "").startswith("PP-") and (c.get("panel") or "").endswith("-G") and (c.get("elementCount") or 0) >= 2), None)
info("views / circuits", {"lighting view": bool(gl), "power view": bool(pw), "lighting circuit": (lc or {}).get("id"), "power circuit": (pc or {}).get("id")})

# ---------------------------------------------------------------- wires: home runs and wire_set
if gl and lc:
    a, b = lc["elements"][0], lc["elements"][1]
    r = edit("home run from a lighting fixture, arc, through a via point", [{"op": "wire_create", "view": gl["name"], "wiring": "arc",
                                                                           "items": [{"from": a, "home_run": [X0 - 140000, Y0 - 160000]}]}])
    w = ((res(r).get("wires") or [{}])[0])
    info("home run point", "far point; Revit draws the arrow at the free end")
    hid = w.get("id")
    check("home run made: one open end, on the fixture's circuit", r.get("applied") and hid and w.get("homeRun") is True and w.get("to") is None, err(res(r)))
    # a home run near the fixture: use the fixture's own location from the wire's first vertex is not exposed; the read gives the rest
    rd = read("electrical_wires", {"view": gl["name"], "limit": 5000})
    mine = next((x for x in rd.get("wires") or [] if x.get("id") == hid), {})
    check("electrical_wires: the home run is listed with homeRun and tickMarks", mine.get("homeRun") is True and "tickMarks" in mine, err(mine))
    info("home run circuits (Revit decides whether a free-ended wire joins the circuit)", mine.get("circuits"))
    r = edit("wire between two fixtures, chamfer", [{"op": "wire_create", "view": gl["name"], "wiring": "chamfer", "items": [{"from": a, "to": b}]}])
    w2 = ((res(r).get("wires") or [{}])[0])
    wid = w2.get("id")
    check("wire between two fixtures: no open end", r.get("applied") and wid and w2.get("homeRun") is False, err(res(r)))
    r = edit("home run and to together (refused)", [{"op": "wire_create", "view": gl["name"], "items": [{"from": a, "to": b, "home_run": [0, 0]}]}])
    check("home run with to refused", not r.get("applied") and "not both" in err(r), r.get("error"))

    tm0 = mine.get("tickMarks")
    info("tick marks label before", tm0)
    r = edit("tick marks: an unknown label (refused, lists Revit's choices)", [{"op": "wire_set", "wires": [hid], "tick_marks": "zzz"}])
    e = err(r)
    check("unknown tick marks label refused with the choices", not r.get("applied") and "choices here are" in e, r.get("error"))
    choices = []
    if "choices here are " in e:
        choices = [x.strip().rstrip('.').rstrip('"').rstrip('\\') for x in e.split("choices here are ", 1)[1].split('"')[0].split(".")[0].split(",")]
    info("Revit's tick marks choices", choices)
    other = next((x for x in choices if x and x != tm0), None)
    if other:
        r = edit(f"tick marks -> {other}", [{"op": "wire_set", "wires": [hid, wid], "tick_marks": other}])
        rows = res(r).get("wires") or []
        check(f"tick marks now {other} on both wires", r.get("applied") and len(rows) == 2 and all(x.get("tickMarks") == other for x in rows), err(rows))
        if tm0:
            edit(f"tick marks back to {tm0}", [{"op": "wire_set", "wires": [hid, wid], "tick_marks": tm0}])
    else:
        SKIPPED.append("tick marks change: Revit listed no other choice")
    r = edit("conductors 2 hot, 1 neutral, 1 ground; arc", [{"op": "wire_set", "wires": [wid], "hot": 2, "neutral": 1, "ground": 1, "wiring": "arc"}])
    row = (res(r).get("wires") or [{}])[0]
    cd = row.get("conductors") or {}
    check("wiring now Arc", r.get("applied") and row.get("wiring") == "Arc", err(row))
    if (cd.get("hot"), cd.get("neutral"), cd.get("ground")) == (2, 1, 1):
        check("conductors 2 / 1 / 1", True)
    else:
        check("Revit kept the circuit's conductors and said so", any("keeps the conductors" in str(x) for x in r.get("warnings") or []), err({"conductors": cd, "warnings": r.get("warnings")}))
    wtypes = read("electrical_settings").get("wireTypes") or []
    wtn = [x.get("name") for x in wtypes if x.get("name")]
    info("wire types", wtn)
    if len(wtn) >= 2 and row.get("type") in wtn:
        to = next(x for x in wtn if x != row.get("type"))
        r = edit(f"wire type -> {to}", [{"op": "wire_set", "wires": [wid], "type": to}])
        check("wire type changed", r.get("applied") and ((res(r).get("wires") or [{}])[0]).get("type") == to, err(res(r)))
    else:
        SKIPPED.append("wire type change: fewer than two wire types (or names not listed)")
    r = edit("hot 25 (refused)", [{"op": "wire_set", "wires": [wid], "hot": 25}])
    check("hot 25 refused", not r.get("applied") and "0..20" in err(r), r.get("error"))
    r = edit("nothing to set (refused)", [{"op": "wire_set", "wires": [wid]}])
    check("empty wire_set refused", not r.get("applied") and "Nothing to set" in err(r), r.get("error"))
    r = edit("wire_set on a fixture (refused)", [{"op": "wire_set", "wires": [a], "hot": 1}])
    check("non-wire refused", not r.get("applied") and "is not a wire" in err(r), r.get("error"))
    if pw and pc:
        r = edit("home run from a socket, chamfer, with a via point", [{"op": "wire_create", "view": pw["name"], "wiring": "chamfer",
                 "items": [{"from": pc["elements"][0], "via": [[X0 - 141000, Y0 - 160000]], "home_run": [X0 - 141000, Y0 - 158000]}]}])
        w3 = ((res(r).get("wires") or [{}])[0])
        check("power home run made with 3+ vertices", r.get("applied") and w3.get("homeRun") is True and (w3.get("vertices") or 0) >= 3, err(res(r)))
else:
    SKIPPED.append("wires: no ground floor lighting view or circuit")

# ---------------------------------------------------------------- runs that change size
cond = pick(types_of("conduits"), "with Fittings") or pick(types_of("conduits"), "")
tray = pick(types_of("cable trays"), "with Fittings") or pick(types_of("cable trays"), "")
info("types", {"conduit": cond, "tray": tray})
if cond:
    r = edit("conduit 32 mm, reducing to 20 mm halfway along the first leg, with an elbow", [{"op": "mep_route", "kind": "conduit", "level": lv, "type": str(cond["id"]),
             "path": [[X0, Y0 + 40000], [X0 + 6000, Y0 + 40000], [X0 + 6000, Y0 + 43000]], "z": 2900, "diameter": 32,
             "size_changes": [{"at": [X0 + 3000, Y0 + 40000], "diameter": 20}]}])
    m = res(r)
    items = m.get("items") or []
    tr = m.get("transitions") or []
    check("conduit: 3 segments, 1 transition 32 -> 20, 1 elbow", r.get("applied") and len(items) == 3 and len(tr) == 1 and len(m.get("fittings") or []) == 2, err(m))
    info("conduit sizes and transition", {"sizes": [x.get("size") for x in items], "transition": tr})
    check("sizes along the run: 32, 20, 20", [str(x.get("size")) for x in items][:1] != [str(x.get("size")) for x in items][1:2]
          and str(items[1].get("size")) == str(items[2].get("size")) if len(items) == 3 else False, err([x.get("size") for x in items]))
    r = edit("size change at a path point (refused)", [{"op": "mep_route", "kind": "conduit", "level": lv, "type": str(cond["id"]),
             "path": [[X0, Y0 + 45000], [X0 + 6000, Y0 + 45000], [X0 + 6000, Y0 + 48000]], "z": 2900, "diameter": 32,
             "size_changes": [{"at": [X0 + 6000, Y0 + 45000], "diameter": 20}]}])
    check("size change at a path point refused", not r.get("applied") and "within 50 mm" in err(r), r.get("error"))
    r = edit("size change off the path (refused)", [{"op": "mep_route", "kind": "conduit", "level": lv, "type": str(cond["id"]),
             "path": [[X0, Y0 + 45000], [X0 + 6000, Y0 + 45000]], "z": 2900, "diameter": 32, "size_changes": [{"at": [X0 + 3000, Y0 + 46000], "diameter": 20}]}])
    check("size change off the path refused", not r.get("applied") and "not on a straight segment" in err(r), r.get("error"))
    r = edit("conduit size change with width (refused)", [{"op": "mep_route", "kind": "conduit", "level": lv, "type": str(cond["id"]),
             "path": [[X0, Y0 + 45000], [X0 + 6000, Y0 + 45000]], "z": 2900, "diameter": 32, "size_changes": [{"at": [X0 + 3000, Y0 + 45000], "width": 20}]}])
    check("conduit width refused", not r.get("applied") and "takes a diameter" in err(r), r.get("error"))
else:
    SKIPPED.append("conduit size change: no conduit type")
if tray:
    r = edit("cable tray 600 x 100 narrowing to 300 x 100, two changes on a straight run", [{"op": "mep_route", "kind": "cable_tray", "level": lv, "type": str(tray["id"]),
             "path": [[X0, Y0 + 50000], [X0 + 9000, Y0 + 50000]], "z": 3200, "width": 600, "height": 100,
             "size_changes": [{"at": [X0 + 3000, Y0 + 50000], "width": 450}, {"at": [X0 + 6000, Y0 + 50000], "width": 300}]}])
    m = res(r)
    items = m.get("items") or []
    check("tray: 3 segments, 2 transitions", r.get("applied") and len(items) == 3 and len(m.get("transitions") or []) == 2, err(m))
    info("tray sizes", [x.get("size") for x in items])
else:
    SKIPPED.append("tray size change: no cable tray type")

call("model_new", {"activate": True})
cl = call("model_close", {"document_id": doc, "discard_changes": True})
out("model_close the copy (changes discarded)", cl)
check("Task 03 copy closed without saving", "closed" in cl and cl.get("discardedChanges") in (True, False), err(cl))

print("\nSKIPPED: " + "; ".join(SKIPPED) if SKIPPED else "\nSKIPPED: none", flush=True)
print("SUMMARY: ALL CHECKS OK" if not FAILED else "SUMMARY: NOT AS EXPECTED: " + "; ".join(FAILED), flush=True)
sys.exit(1 if FAILED else 0)
