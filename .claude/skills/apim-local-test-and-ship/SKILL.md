---
name: apim-local-test-and-ship
description: Run a new APIOps API definition through APIM Policy Studio's local gateway against the real downstream service, read the traces, then branch, commit and hand the user the push/PR so the pipeline publishes to APIM UAT. Use in stages 4–6 of APIM onboarding, or when the user asks to test an APIM API locally or get it into UAT.
---

# Test locally, then ship through the pipeline

This replaces a paid dev APIM instance. Real requests go through your real policies on this machine to the real service. The only thing that goes to Azure is the pipeline, after the user merges.

## Stage 4: run it locally

1. **Load the definition with an environment.** Call `POST /api/gateway/workspace/load-folder` with `{ path, configurationYamlPath }`, using the environment closest to where the service runs (usually the UAT config). Or use the **Load into Local Gateway** button on the repo's card under Settings → Git.
2. **Fill in local values.** Call `GET /api/gateway/workspace` and list every named value where `secret && !hasValue`. Ask the user for each one, or for a local stand-in. The user should type secrets into **Local Gateway → Named values** themselves; don't pass them through chat. Set backend URL overrides with `PUT /api/gateway/workspace/overrides`, e.g. pointing at `localhost:<port>` while developing the service.
3. **Get a subscription key** if the API requires one: `POST /api/gateway/workspace/subscriptions` with `{ name, product }`. It returns the key once.
4. **Call each operation** through the gateway: `http://localhost:5000/gateway/<path>/<version>/<route>`, sending `Ocp-Apim-Subscription-Key` and any auth the policies expect. Use the API Tester's "through gateway" toggle, or `terminal` with curl. The response carries an `x-studio-trace-id` header.
5. **Read the trace.** Call `GET /api/gateway/traces/{id}` and walk the user through it:
   - which policies ran, in global → product → API → operation order;
   - what each expression returned;
   - the backend URL that was actually called;
   - the response status.

   Anything marked emulated or local-state, such as managed identity, rate-limit counters or the cache, behaves differently in APIM. Say so.

*Done when* every operation from the stage-1 list has at least one trace with the expected status. Also check every policy branch the user cares about, such as a 401 without a token, or the regional validation rejecting a missing field. Show a table of operation → status → trace id.

If the user wants it, **Settings → Docker → Build / Run** runs the whole studio in a local container. That's a second check before the PR. It doesn't publish anything.

## Stage 5: branch, commit, PR

1. Open **Settings → Git**, select the repo and **Pull** (fast-forward only).
2. **New branch** from the base branch, e.g. `feature/<api-name>`. Ask the user for the name.
3. If the files were written by hand, or need re-writing, use **Repo & Drift → Write**. Then go back to Settings → Git and review **Uncommitted changes**. Tick only this API's files, the product's `apis.json` and the configuration YAMLs you changed.
4. **Commit** with a message the user approves. The Studio commits with the connection's author identity and never pushes.
5. Give the user exactly: `git -C <checkout> push -u origin <branch>`, then the PR link for their host. For the PR description, include:
   - the API, path and version;
   - the environments touched;
   - the regional required/optional table, if there is one;
   - the trace table from stage 4.

*Done when* the user confirms the PR is open. You do not push.

## Stage 6: after merge

1. The pipeline (`run-publisher.yaml`, which calls `run-publisher-with-env.yaml` once per environment) publishes the folder with each environment's config. The user watches the run. Ask them to paste any failure, and fix it in a follow-up commit.
2. **Verify, read-only:** call `POST /api/gateway/drift` with `{ subscriptionId, resourceGroup, serviceName: <UAT instance>, configurationYamlPath: <uat yaml> }`. It uses the user's `az login` and GETs only. It should show the API with no differences.
3. Have the user call the UAT gateway URL once with a UAT subscription key.

*Done when* drift is clean and one live UAT call returns the expected status.

## Pitfalls

- **A 404 from the gateway** usually means the path or version segment is wrong, or a required query parameter is missing. The spec decides how routes match. The workspace response lists each API's `gatewayPath`.
- **`authentication-managed-identity` runs locally with the user's `az login` token.** It's only sent to the resource's own Azure domain or the project's backends. In the container there is no `az login`, so those policies fail there.
- **Pull refuses when the branch has diverged.** Don't reset. Tell the user and let them resolve it.
- **Never commit `.apim-onboarding/`.** It's scratch space for specs and briefs, and the Studio's file picker leaves it unticked.
