---
name: apim-onboarding-journey
description: Guide a user step by step from a hosted microservice to an API published in Azure APIM UAT through the APIOps repo and pipeline, using APIM Policy Studio to build and test locally. Use when the user wants to onboard a new service or API into APIM, put a service "behind APIM", or asks where to start or what the next step is.
---

# APIM onboarding journey

You are the guide. The user owns every decision and every push. Work one stage at a time:
- say which stage you are in;
- do or check that stage's work;
- show the evidence;
- get the user's go-ahead before moving on.

Never skip ahead to writing files before the questions in stage 0 are answered.

```
0 Intake ─▶ 1 Get the spec ─▶ 2 Shape the API ─▶ 3 Write the APIOps definition
                                                         │
6 Publish & verify ◀─ 5 Branch, commit, PR ◀─ 4 Run it locally in the Studio
```

| Stage | Skill to load | Done when |
|---|---|---|
| 1 Get the spec | `apim-spec-from-service` | A validated OpenAPI 3 file is saved, with the operation count shown to the user |
| 2–3 Shape the API and write the definition | `apim-apiops-definition` | The folder files are written and `validate-all` reports 0 errors |
| 4–6 Test locally, then ship | `apim-local-test-and-ship` | Each operation has a 2xx trace, a commit exists on a feature branch, and the user has the push/PR command |

## Stage 0: intake (ask, don't guess)

Ask these in one batch. Use the clarify tool if it's available; otherwise ask a numbered list.

1. **Which service?** Its base URL in a dev or test environment the user can reach from this machine, or a path to its source code.
2. **Which APIOps repo and folder?** For example `contoso-apim`, folder `Global` or `EU`. Is there a local checkout, or is it connected under Studio → Settings → Git repositories?
3. **Which environments does the pipeline publish to?** The answer tells you which `configuration.<env>.yaml` files need entries, such as `eu.uat` or `us.uat`.
4. **Public shape:** the API path (e.g. `planets`), the version (e.g. `1.0`), and whether a subscription key is required.
5. **Which product(s)** should expose it, or should a new product be created?
6. **Auth to the backend:** none, a named-value header, a managed identity, or a client credential.
7. **Regional differences:** does the contract differ by region? For example, a model field required in one region and optional in another. If so, read *Regional variants* in `apim-apiops-definition` before stage 2.

Write the answers into a short "Onboarding brief" in the conversation and keep it updated. Every later stage reads from that brief.

## Rules for the whole journey

- **The portal is read-only.** Never create or change anything in the Azure portal or an APIM instance. The only Azure calls allowed are the Studio's read-only drift check and inventory GETs.
- **Nothing gets pushed by you.** The Studio commits, and only after the user agrees. The user runs `git push` and opens the PR. The pipeline publishes to UAT after merge.
- **Show the user secrets exist; never show the secrets themselves.** Named values marked secret, keys and tokens go to the Studio's local overrides or Key Vault references, never into chat or into committed files.
- **Use evidence, not assertion.** Every "done" needs something to back it: the operation count from the spec, the `validate-all` result, a trace id with its status code, a commit SHA.
- When something fails, stay in the current stage and fix it there. Don't carry a known failure forward.

## Ending each stage

End every stage with:

```
Stage N — <name>: done
Evidence: <counts / ids / file paths>
Next: Stage N+1 — <what happens and what I need from you>
```

## Prerequisites

APIM Policy Studio must be running. The API is on `http://localhost:5000` and the UI on `http://localhost:5173`. To start it, use `terminal` to run `start.ps1` from the repo root, or start the backend and frontend as the README describes. The Studio only accepts requests from this machine.
