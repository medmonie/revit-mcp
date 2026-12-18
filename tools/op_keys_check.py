"""Checks that the catalogue lists every parameter the add-in's edit operations read.

The server refuses an edit operation that carries a key the catalogue does not list (server.py,
_check_operation_keys). A parameter that a handler reads but the catalogue forgot would then be refused although it
works, so this script reads the add-in sources and reports such parameters.

    python tools/op_keys_check.py            list them; exit 1 if any is not in ACCEPTED below
    python tools/op_keys_check.py --all      also list documented parameters the scan could not trace

How it works: for each `ops["name"] = Handler;` it takes the handler's request object and collects the text that
follows it in a call (`Str(p, "key")`, `Find.Cats(doc, p, "category")`), `p["key"]`, and the same inside every helper
the object is handed to, including helpers whose key is a default argument (`ViewOrActive(doc, p, name = "view")`).
It is a text scan, not a compiler: it can miss a read (reported by --all) and it can take a default value for a key
(listed in ACCEPTED).
"""
from __future__ import annotations

import collections
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "server"))
import catalog  # noqa: E402

# Found by the scan but not parameters: a default value or a label that follows the request object in a call.
ACCEPTED = {
    "analytical_member_create": {"beam"},       # Role(p, "beam", ...): the default role
    "demand_factor_set": {"constant"},          # a value of 'rule'
    "export_sat": {"sheets"},                   # ExportOps.Views reads it; SAT refuses sheets with a message
    "grid_create": {"grid_create"},             # U.Curve(p, "grid_create", ...): the label used in error messages
    # Read by the settings code view_set shares; not offered for templates (no crop region or scope box), so the server refuses them.
    "view_template_set": {"crop", "crop_active", "crop_visible", "scope_box"},
}

MODIFIERS = r"(?:public|private|internal|protected)\s+(?:static\s+)?(?:[\w<>\[\],\.\? \(\)]+?)\s+"
BLOCK = re.compile(MODIFIERS + r"(\w+)\s*\(([^)]*)\)\s*(?:where[^{]*)?\{")
ARROW = re.compile(MODIFIERS + r"(\w+)\s*\(([^)]*)\)\s*=>")
CALL = re.compile(r"(?:(\w+)\.)?(\w+)\s*(?:<[\w, \.\[\]]+>)?\(")
LITERAL = re.compile(r'"\w+"')
Method = collections.namedtuple("Method", "owner names types defaults optional body")


def _sources() -> dict[Path, str]:
    out = {}
    for path in sorted((ROOT / "plugin").rglob("*.cs")):
        if "obj" in path.parts or "bin" in path.parts:
            continue
        text = path.read_text(encoding="utf-8-sig")
        text = re.sub(r"/\*.*?\*/", " ", text, flags=re.S)
        out[path] = re.sub(r'(?m)//[^\n"]*$', "", text)      # comments out, strings kept
    return out


def _end(text: str, start: int, opening: str, closing: str, stop: str = "") -> int:
    """Index just past the bracket that closes the one already open at `start` (or of `stop` at depth 0)."""
    depth, i, quoted = 1 if not stop else 0, start, False
    while i < len(text):
        c = text[i]
        if quoted:
            if c == "\\":
                i += 1
            elif c == '"':
                quoted = False
        elif c == '"':
            quoted = True
        elif c in opening:
            depth += 1
        elif c in closing:
            depth -= 1
            if depth == 0 and not stop:
                return i + 1
        elif stop and c == stop and depth <= 0:
            return i
        i += 1
    return i


def _methods(sources: dict[Path, str]) -> dict[str, list[Method]]:
    methods: dict[str, list[Method]] = collections.defaultdict(list)
    for text in sources.values():
        classes = [(m.start(), m.group(1)) for m in re.finditer(r"\bclass\s+(\w+)", text)]
        for pattern, block in ((BLOCK, True), (ARROW, False)):
            for m in pattern.finditer(text):
                end = _end(text, m.end(), "{", "}") if block else _end(text, m.end(), "({[", ")}]", stop=";")
                owner = next((name for at, name in reversed(classes) if at < m.start()), None)
                params = [p.strip() for p in m.group(2).split(",") if p.strip()]
                names = [re.split(r"\s+", p.split("=")[0].strip())[-1] for p in params]
                types = [" ".join(re.split(r"\s+", p.split("=")[0].strip())[:-1]) for p in params]
                defaults = {n: d.group(1) for n, p in zip(names, params) if (d := re.search(r'=\s*"(\w+)"\s*$', p))}
                optional = {n for n, p in zip(names, params) if "=" in p}
                methods[m.group(1)].append(Method(owner, names, types, defaults, optional, text[m.end():end]))
    return methods


def _arguments(text: str) -> list[str]:
    out, depth, current, quoted, i = [], 0, "", False, 0
    while i < len(text):
        c = text[i]
        if quoted:
            current += c
            if c == "\\":
                current += text[i + 1]
                i += 1
            elif c == '"':
                quoted = False
        elif c == '"':
            quoted = True
            current += c
        elif c in "([{<":
            depth += 1
            current += c
        elif c in ")]}>":
            depth -= 1
            current += c
        elif c == "," and depth == 0:
            out.append(current.strip())
            current = ""
        else:
            current += c
        i += 1
    if current.strip():
        out.append(current.strip())
    return out


def _is_object(kind: str) -> bool:
    return "Obj" in kind or "Dictionary" in kind


class Scan:
    def __init__(self) -> None:
        self.sources = _sources()
        self.methods = _methods(self.sources)

    def keys(self, owner: str | None, name: str, var: str, seen: set, depth: int = 0,
             bound: dict[str, str] | None = None, argc: int | None = None) -> set[str]:
        """Keys the method reads from its request object `var`, directly or through the helpers it hands it to.
        bound: text parameters of this method whose value at the call site is known (a literal or a default)."""
        out: set[str] = set()
        bound = bound or {}
        variants = self.methods.get(name, [])
        owners = {m.owner for m in variants}
        for m in variants:
            if owner and m.owner != owner and len(owners) > 1:
                continue
            if depth and var not in m.names:
                continue
            if argc is not None and not len([n for n in m.names if n not in m.optional]) <= argc <= len(m.names):
                continue
            mark = (m.owner, name, var, tuple(m.names), tuple(sorted(bound.items())))
            if mark in seen:
                continue
            seen.add(mark)
            out |= set(re.findall(r'\b%s\s*\[\s*"(\w+)"\s*\]' % re.escape(var), m.body))
            out |= set(re.findall(r'\b%s\s*\.\s*(?:TryGetValue|ContainsKey)\s*\(\s*"(\w+)"' % re.escape(var), m.body))
            for call in CALL.finditer(m.body):
                args = _arguments(m.body[call.end():_end(m.body, call.end(), "(", ")") - 1])
                if var not in args:
                    continue
                at = args.index(var)
                following = args[at + 1] if at + 1 < len(args) else ""
                if LITERAL.fullmatch(following):
                    out.add(following[1:-1])
                elif following in bound:
                    out.add(bound[following])
                if depth >= 6:
                    continue
                qualifier, callee = call.group(1), call.group(2)
                for target in self.methods.get(callee, []):
                    if qualifier and target.owner != qualifier and qualifier not in ("c", "ctx"):
                        continue
                    if at >= len(target.names) or not _is_object(target.types[at]):
                        continue
                    known = dict(target.defaults)
                    for i, arg in enumerate(args[:len(target.names)]):
                        if LITERAL.fullmatch(arg):
                            known[target.names[i]] = arg[1:-1]
                        elif arg in bound:
                            known[target.names[i]] = bound[arg]
                        else:
                            known.pop(target.names[i], None)       # passed, value unknown
                    out |= self.keys(target.owner, callee, target.names[at], seen, depth + 1, known, len(args))
        return out

    def handlers(self) -> dict[str, tuple[str | None, str]]:
        """operation name -> (class, method) of its handler; a lambda registration names the method it calls."""
        found: dict[str, tuple[str | None, str]] = {}
        for text in self.sources.values():
            classes = [(m.start(), m.group(1)) for m in re.finditer(r"\bclass\s+(\w+)", text)]
            for m in re.finditer(r'ops\["(\w+)"\]\s*=\s*(?:\([^)]*\)\s*=>\s*)?([\w\.]+)', text):
                owner = next((name for at, name in reversed(classes) if at < m.start()), None)
                cls, _, method = m.group(2).rpartition(".")
                found[m.group(1)] = (cls or owner, method)
        return found


def check() -> tuple[dict[str, list[str]], dict[str, list[str]], list[str]]:
    """(read by the add-in but not in the catalogue, documented but not traced, operations the scan could not read)."""
    scan = Scan()
    undocumented, untraced, blind = {}, {}, []
    for op, (owner, method) in sorted(scan.handlers().items()):
        if op not in catalog.EDIT_OPS:
            continue
        read: set[str] = set()
        variants = [m for m in scan.methods.get(method, []) if m.owner == owner] or scan.methods.get(method, [])
        for m in variants:
            for var, kind in zip(m.names, m.types):
                if kind.strip() in ("Obj", "Dictionary<string, object>"):
                    read |= scan.keys(m.owner, method, var, set())
        documented = catalog.op_keys(op)
        if not read and len(documented) > 1:
            blind.append(op)
            continue
        extra = read - documented - ACCEPTED.get(op, set())
        if extra:
            undocumented[op] = sorted(extra)
        if documented - read - {"op"}:
            untraced[op] = sorted(documented - read - {"op"})
    return undocumented, untraced, blind


if __name__ == "__main__":
    undocumented, untraced, blind = check()
    for op, keys in undocumented.items():
        print(f"{op}: the add-in reads {', '.join(keys)}; the catalogue does not list it (the server would refuse it)")
    if "--all" in sys.argv:
        for op, keys in untraced.items():
            print(f"{op}: documented, read not traced: {', '.join(keys)}")
        for op in blind:
            print(f"{op}: no parameter read was traced")
    print(f"{len(undocumented)} operation(s) with a parameter missing from the catalogue; "
          f"{sum(map(len, untraced.values()))} documented parameter(s) in {len(untraced)} operation(s) not traced; "
          f"{len(blind)} operation(s) not traced at all")
    sys.exit(1 if undocumented else 0)
