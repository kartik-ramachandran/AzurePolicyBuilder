---
name: apim-spec-from-service
description: Obtain a clean OpenAPI 3 specification from a hosted microservice (probe its docs endpoints, or generate it from source), validate it, and fix the problems that break APIM import. Use in stage 1 of APIM onboarding, or when the user asks for "the swagger", "the OpenAPI file" or "the spec" of a running service.
---

# Get the spec from a hosted microservice

The output is one file, `specification.json` or `specification.yaml`, that APIM imports cleanly and that lists every operation the user expects. The Studio uses this file to build operations, which `OpenApiOperations.Read` does, so a spec the Studio can't read means an API with no operations.

## Procedure

1. **Probe the running service (read-only GETs).**
   Use `terminal` to run `python .claude/skills/apim-spec-from-service/scripts/find_spec.py <base-url>`, adding `--header "Name: value"` if the docs endpoint needs auth. The script tries the usual locations, prints which ones answer with a valid spec, and saves the best one to `.apim-onboarding/<host>/specification.json`.
   *Done when* the script reports `FOUND` with the OpenAPI version and the operation count.

2. **If nothing is found, generate the spec from source instead.** Ask the user which repo or folder, then:

   | Stack | Command (run with `terminal`) |
   |---|---|
   | ASP.NET Core + Swashbuckle | `dotnet tool install -g Swashbuckle.AspNetCore.Cli`, then `swagger tofile --output spec.json <bin>/<App>.dll v1` (build first; the CLI version must match the package) |
   | ASP.NET Core 9+ built-in OpenAPI | add the `Microsoft.Extensions.ApiDescription.Server` package and build. The file appears in `obj/` or the build output (`<App>.json`) |
   | NSwag | `nswag aspnetcore2openapi /project:<csproj> /output:spec.json` |
   | Spring Boot (springdoc) | run the app, then probe `/v3/api-docs` with step 1 |
   | FastAPI | `python -c "import json,app.main as m; print(json.dumps(m.app.openapi()))" > spec.json` |
   | Node (NestJS) | `SwaggerModule.createDocument` writes the JSON. Add a script that dumps it |

   Never invent operations by reading controllers and hand-writing a spec unless the user explicitly asks for that, and if they do, mark the spec as hand-written in the onboarding brief.

3. **Validate and normalise.** Use `terminal` to run `python .claude/skills/apim-spec-from-service/scripts/find_spec.py --check <file>`. Fix every item it reports, editing the spec with `patch`:
   - **Swagger 2.0:** convert it to OpenAPI 3. APIM accepts 2.0, but the Studio and the publisher behave best with 3.x. Ask before converting.
   - **Missing `operationId`:** APIM derives operation names from it. Add stable kebab-case ids (`get-planet`), because renaming one later breaks operation-level policies.
   - **Duplicate `operationId`.**
   - **`servers[0].url`:** this becomes the backend URL. It must be the service's own URL, not localhost, and not the APIM gateway. Write it into the brief. The per-environment URL is set in stage 3.
   - **Paths:** they should be relative to the service (`/planets/{id}`). If every path repeats a prefix that will become the APIM API path, remove the prefix and note it.
   - **Security schemes:** record them in the brief. They decide the auth policies in stage 3.
   - **Schemas and `required`:** list every schema where `required` differs from what the user said about regions in stage 0.

   *Done when* `--check` prints `OK` and the operation count matches what the user expects. Show them the operation list and ask.

4. Record the spec path, the OpenAPI version, the operation count, the backend URL and the security schemes in the onboarding brief.

## Pitfalls

- **Docs often only run in Development.** Production deployments usually switch Swagger off, so probe a dev or test URL.
- **An HTML page is not a spec.** `/swagger` and `/docs` usually serve the UI page, not the JSON. The script follows the `url` the page points to.
- **Version-prefixed specs.** `/swagger/v2/swagger.json` exists when the service has several versions, so ask which version is being onboarded.
- **Corporate proxy or VPN.** A timeout from this machine doesn't mean the service is down. Say so, and offer the generate-from-source route.
- **Don't keep tokens.** Never save auth headers in the brief or in files.
