"""Find and check an OpenAPI spec for a hosted service. Standard library only; read-only GETs.

  python find_spec.py <base-url> [--header "Name: value"] [--out DIR]
  python find_spec.py --check <spec-file>
"""
import argparse, json, os, re, ssl, sys, urllib.error, urllib.parse, urllib.request

CANDIDATES = [
    "/swagger/v1/swagger.json", "/swagger/v2/swagger.json", "/swagger.json", "/openapi.json", "/openapi/v1.json",
    "/openapi.yaml", "/v3/api-docs", "/v2/api-docs", "/api-docs", "/api/swagger.json", "/api/openapi.json",
    "/docs/openapi.json", "/swagger/docs/v1", "/swagger", "/swagger/index.html", "/docs",
]
METHODS = {"get", "put", "post", "delete", "patch", "head", "options", "trace"}


def fetch(url, headers):
    req = urllib.request.Request(url, headers={"Accept": "application/json, application/yaml, text/yaml, */*", **headers})
    ctx = ssl.create_default_context()
    try:
        with urllib.request.urlopen(req, timeout=15, context=ctx) as r:
            return r.status, r.headers.get("Content-Type", ""), r.read(5_000_000).decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        return e.code, "", ""
    except Exception as e:  # timeouts, DNS, TLS
        return None, str(e), ""


def parse(text):
    text = text.strip()
    if text.startswith("{"):
        try:
            return json.loads(text)
        except json.JSONDecodeError:
            return None
    try:
        import yaml  # optional
        doc = yaml.safe_load(text)
        return doc if isinstance(doc, dict) else None
    except Exception:
        return None


def is_spec(doc):
    return isinstance(doc, dict) and ("openapi" in doc or "swagger" in doc) and isinstance(doc.get("paths"), dict)


def operations(doc):
    return [(m.upper(), p, (op or {}).get("operationId")) for p, item in (doc.get("paths") or {}).items()
            if isinstance(item, dict) for m, op in item.items() if m in METHODS]


def check(doc):
    problems = []
    version = str(doc.get("openapi") or doc.get("swagger"))
    if version.startswith("2"):
        problems.append("Swagger 2.0: convert to OpenAPI 3.x (ask the user first)")
    ops = operations(doc)
    if not ops:
        problems.append("no operations under paths")
    ids = [o[2] for o in ops if o[2]]
    for m, p, i in ops:
        if not i:
            problems.append(f"missing operationId: {m} {p}")
    dupes = sorted({i for i in ids if ids.count(i) > 1})
    if dupes:
        problems.append("duplicate operationId: " + ", ".join(dupes))
    servers = doc.get("servers") or ([{"url": doc.get("host", "")}] if doc.get("host") else [])
    url = (servers[0] or {}).get("url", "") if servers else ""
    if not url:
        problems.append("no servers[0].url: the backend URL must be set in stage 3")
    elif re.search(r"localhost|127\.0\.0\.1|azure-api\.net", url):
        problems.append(f"servers[0].url looks wrong for a backend: {url}")
    prefixes = {p.strip("/").split("/")[0] for _, p, _ in ops if p.strip("/")}
    if len(prefixes) == 1 and len(ops) > 2:
        problems.append(f"every path starts with '/{prefixes.pop()}': decide whether that becomes the APIM API path")
    schemes = list(((doc.get("components") or {}).get("securitySchemes") or doc.get("securityDefinitions") or {}).keys())
    return version, ops, url, schemes, problems


def report(doc, where):
    version, ops, url, schemes, problems = check(doc)
    print(f"FOUND {where}\n  OpenAPI {version}, {len(ops)} operation(s), backend: {url or '(none)'}, security: {', '.join(schemes) or 'none'}")
    for m, p, i in ops:
        print(f"    {m:7} {p}  [{i or 'NO operationId'}]")
    print("OK" if not problems else "PROBLEMS:\n  - " + "\n  - ".join(problems))
    return not problems


def probe(base, headers, out_dir):
    base = base.rstrip("/")
    found = []
    for path in CANDIDATES:
        url = base + path
        status, ctype, body = fetch(url, headers)
        if status != 200:
            print(f"  {status or 'ERR':>4}  {path}")
            continue
        doc = parse(body)
        if not is_spec(doc) and "html" in (ctype or "").lower():
            # Swagger UI / Redoc page: follow the spec url it references
            for ref in re.findall(r"""(?:url|spec-url)\s*[:=]\s*["']([^"']+\.(?:json|ya?ml)[^"']*)["']""", body):
                status2, _, body2 = fetch(urllib.parse.urljoin(url, ref), headers)
                doc2 = parse(body2) if status2 == 200 else None
                if is_spec(doc2):
                    doc, path = doc2, urllib.parse.urlparse(urllib.parse.urljoin(url, ref)).path
                    break
        print(f"  {'SPEC' if is_spec(doc) else ' 200'}  {path}")
        if is_spec(doc):
            found.append((path, doc))
    if not found:
        print("NOT FOUND: no docs endpoint answered with a spec. Use the generate-from-source route.")
        return 1
    path, doc = max(found, key=lambda f: (str(f[1].get("openapi", "")).startswith("3"), len(operations(f[1]))))
    host = urllib.parse.urlparse(base).netloc.replace(":", "_") or "service"
    target = os.path.join(out_dir, host)
    os.makedirs(target, exist_ok=True)
    file = os.path.join(target, "specification.json")
    with open(file, "w", encoding="utf-8") as f:
        json.dump(doc, f, indent=2)
    print(f"saved {file}")
    return 0 if report(doc, base + path) else 2


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("base", nargs="?")
    ap.add_argument("--header", action="append", default=[])
    ap.add_argument("--out", default=".apim-onboarding")
    ap.add_argument("--check")
    a = ap.parse_args()
    if a.check:
        with open(a.check, encoding="utf-8") as f:
            doc = parse(f.read())
        if not is_spec(doc):
            print("NOT A SPEC: no openapi/swagger key or no paths (YAML needs PyYAML installed)")
            return 1
        return 0 if report(doc, a.check) else 2
    if not a.base:
        ap.error("give a base URL or --check FILE")
    headers = dict(h.split(":", 1) for h in a.header if ":" in h)
    headers = {k.strip(): v.strip() for k, v in headers.items()}
    return probe(a.base, headers, a.out)


if __name__ == "__main__":
    sys.exit(main())
