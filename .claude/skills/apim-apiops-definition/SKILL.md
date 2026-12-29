---
name: apim-apiops-definition
description: Turn a validated OpenAPI spec into an APIOps extractor/publisher definition (apiInformation.json, specification, policy.xml, version set, product link, backend, named values) plus the per-environment configuration.<env>.yaml entries, in the exact layout the pipeline publishes. Covers regional variants where a model is required in one region and optional in another. Use in stages 2–3 of APIM onboarding.
---

# Write the APIOps definition

The output is the files under the repo's APIOps folder (`Global/`, `EU/` …) plus entries in each `Pipeline/<Folder>/configuration.<env>.yaml`. The layout must match what the publisher reads. Copy an existing API in the same folder rather than writing from memory.

## Layout (inside the APIOps folder)

```
apis/<api-name>/apiInformation.json          properties: displayName, path, apiVersion, apiVersionSetId, serviceUrl, protocols,
                                             subscriptionRequired, subscriptionKeyParameterNames, isCurrent, apiRevision
apis/<api-name>/specification.json|yaml      the stage-1 spec
apis/<api-name>/policy.xml                   API-scope policy (always starts each section with <base />)
apis/<api-name>/operations/<operationId>/policy.xml   only where an operation needs its own policy
version sets/<vs-name>/apiVersionSetInformation.json  { displayName, versioningScheme: Segment|Header|Query }
products/<product>/apis.json                 [ { "name": "<api-name>" }, ... ]: add the new API here
backends/<backend-name>/backendInformation.json       { url, protocol: http, tls: {...} }
named values/<name>/namedValueInformation.json        { displayName, value | keyVault.secretIdentifier, secret }
```

Naming: `<api-name>` is kebab-case and matches the existing pattern in that folder (e.g. `contoso-robots-integration`). Ask before inventing a new pattern.

## Procedure

1. **Look at the neighbours first.** Use `search_files` with `target='files'` and `path='<repo>/<Folder>/apis'`, then `read_file` one similar API's `apiInformation.json` and `policy.xml`. Use the closest one as your template.
   *Done when* you have told the user which API you are using as the template, and why.

2. **Shape the API (stage 2). Confirm each item with the user:**
   - `path` and version.
   - Versioning: if the folder uses version sets, reuse or create one. The path segment then comes from the version set, e.g. `/space/1.0`.
   - `subscriptionRequired`.
   - The product (or products).
   - The backend: reference it as a `backends/<name>` entity and set it with `<set-backend-service backend-id="..."/>` in `policy.xml`. Don't hard-code `serviceUrl` per environment. The real URL per environment goes in the configuration YAML.
   - Auth: pick the matching fragment that already exists in `policy fragments/`. Use `include-fragment`; don't paste the fragment's logic into the API's policy.
   - Any extra policies the user asks for: rate limits, CORS, header rewrites.

3. **Write the files.** Two routes; prefer A.
   - **A. In the Studio.** Project Builder → paste the spec, then fill in the API details and policies. Load the result with Local Gateway → `POST /api/gateway/workspace/load-project`. Then use Repo & Drift → **Preview diff** and **Write**. Behind the scenes that is `POST /api/gateway/export/diff`, then `/export/write`, with `targetFolder` set to the repo's APIOps folder. The Studio refuses to write outside a git checkout.
   - **B. By hand.** `write_file` each file in the layout above, copying the shape from the template API.

   *Done when* the diff shows only the new or changed files for this API (plus the product's `apis.json`), and the user has seen that list.

4. **Environment configuration.** For every environment from stage 0, add the entries this API needs to `Pipeline/<Folder>/configuration.<env>.yaml`:
   - `backends: - name: <backend>` with `properties: { url: <that env's service URL> }`;
   - `namedValues`: one per value that differs by environment;
   - `products: - name: <product>` with `apis: - name: <api-name>`.

   The publisher filters on the product's `apis` list, so an API missing from it is never published to that environment.
   Never put secret values in these files. Use a Key Vault reference, or leave a placeholder and say which variable group provides it.
   *Done when* every target environment file has a backend URL, the named values and a product entry for the API. List them back to the user.

5. **Validate.** Load the folder with `POST /api/gateway/workspace/load-folder`, using `{ path: <repo>/<Folder>, configurationYamlPath: <one env yaml> }`. Then call `GET /api/gateway/validate-all` and `GET /api/gateway/coverage`.
   *Done when* there are 0 errors. Read every warning to the user, and either fix it or have them accept it. Coverage shows any policy the local gateway emulates rather than runs natively; call those out.

## Regional variants (required vs optional models)

`configuration.<env>.yaml` can only change named values, backends, products, loggers and diagnostics. It can't change the specification or the schemas. So a model that is required in one region and optional in another has to be handled one of these ways. Offer them in this order:

1. **One spec, regional enforcement in policy (preferred).** Make the spec's `required` list the loosest common contract. In `policy.xml`, use `validate-content`, or a `choose` driven by a named value like `{{Region-Code}}` or `{{Strict-<Model>}}`, to reject requests that are missing fields required in that region. Set the named value per environment in the configuration YAML. One definition, one spec; the difference lives in the environment config and is visible there.
2. **One API per region folder.** The repo may split regions into folders, such as `Global/` and `EU/`. If the region already has its own folder, keep a separate `specification.json` there with that region's `required` lists. Name both files in the PR description so reviewers diff them.
3. **Separate API versions.** Only do this when the difference is a real contract change that clients must opt into.

Whatever you pick, add one line per region to the PR description stating which fields are required, so reviewers can check it against the specs.

## Pitfalls

- **Use APIOps folder names exactly:** `named values`, `policy fragments` and `version sets` contain spaces.
- **Fragments are referenced by name:** `include-fragment fragment-id="X"` must match a folder under `policy fragments/` exactly. Check with `GET /api/gateway/fragments/usage`.
- **Every section of an API or operation `policy.xml` needs `<base />`.** Without it the global and product policies stop running. `validate-all` flags this.
- **Don't edit unrelated APIs.** A full export can produce diffs for files you didn't mean to touch. Write only the paths listed for this API.
