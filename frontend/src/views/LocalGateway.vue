<template>
  <div class="local-gateway">
    <!-- Header -->
    <div class="page-hero">
      <div>
        <div class="page-kicker">
          Local APIM gateway
        </div>
        <h1 class="page-title">Local Gateway</h1>
        <p class="page-says">
          Load your APIOps repo folder and run its APIs, policies, fragments and named values on this machine — no dev APIM instance needed.
        </p>
      </div>
      <div class="flex flex-wrap items-center gap-2">
        <span
          v-if="ws?.loaded"
          class="inline-flex items-center gap-2 rounded-full border border-emerald-200 bg-emerald-50 px-3 py-1.5 text-xs font-bold text-emerald-700"
        >
          <span class="h-1.5 w-1.5 rounded-full bg-emerald-500"></span> {{ ws.name || 'Workspace' }} loaded
        </span>
        <span v-else class="inline-flex items-center gap-2 rounded-full border border-slate-200 bg-slate-50 px-3 py-1.5 text-xs font-bold text-slate-600">
          <span class="h-1.5 w-1.5 rounded-full bg-slate-400"></span> No workspace
        </span>
        <span v-if="ws?.environment" class="rounded-full border border-blue-100 bg-blue-50 px-3 py-1.5 text-xs font-bold text-blue-700">
          env: {{ ws.environment }}
        </span>
        <router-link to="/traces" class="btn btn-secondary gap-2">
          <ChartBarIcon class="h-4 w-4" /> Traces
        </router-link>
      </div>
    </div>

    <RunningJobs :kinds="['load-gateway']" />

    <!-- Global error -->
    <div v-if="error" class="mb-5 flex items-start gap-3 rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm text-rose-700">
      <ExclamationTriangleIcon class="mt-0.5 h-5 w-5 flex-none" />
      <div class="flex-1 break-words">{{ error }}</div>
      <button class="text-rose-500 hover:text-rose-700" @click="error = ''"><XMarkIcon class="h-4 w-4" /></button>
    </div>
    <div v-if="notice" class="mb-5 flex items-start gap-3 rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-700">
      <CheckCircleIcon class="mt-0.5 h-5 w-5 flex-none" />
      <div class="flex-1">{{ notice }}</div>
      <button class="text-emerald-500 hover:text-emerald-700" @click="notice = ''"><XMarkIcon class="h-4 w-4" /></button>
    </div>

    <!-- a) Load bar -->
    <div class="card mb-5">
      <div class="mb-4 flex items-center justify-between">
        <div>
          <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Source</p>
          <h3 class="mt-0.5 flex items-center gap-2 font-extrabold text-slate-900">
            APIOps repo folder
            <span class="info" title="The folder produced by the Azure APIOps extractor: apis/, policy fragments/, named values/, backends/, products/, version sets/ and policy.xml. Everything is read from disk — nothing is sent to Azure.">i</span>
          </h3>
        </div>
        <button class="btn btn-secondary gap-2" :disabled="busy" @click="refresh">
          <ArrowPathIcon class="h-4 w-4" :class="{ 'animate-spin': busy }" /> Refresh
        </button>
      </div>
      <div class="grid grid-cols-1 gap-3 lg:grid-cols-[minmax(0,1.2fr)_minmax(0,1fr)_auto]">
        <div>
          <label class="lbl">Folder path</label>
          <div class="relative">
            <FolderOpenIcon class="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" />
            <input v-model="folderPath" class="input pl-9 font-mono" placeholder="C:\Code\contoso-apim\Global" @keyup.enter="load" />
          </div>
        </div>
        <div>
          <label class="lbl flex items-center gap-1">
            Environment configuration YAML <span class="text-slate-400">(optional)</span>
            <span class="info" title="configuration.<env>.yaml from your pipeline. Applies the same named value / backend / service URL substitutions the APIOps publisher would for that environment.">i</span>
          </label>
          <input v-model="configPath" class="input font-mono" placeholder="...\Pipeline\Global\configuration.dev.yaml" @keyup.enter="load" />
        </div>
        <div class="flex items-end gap-2">
          <button class="btn btn-primary gap-2 whitespace-nowrap" :disabled="busy || !folderPath.trim()" @click="load">
            <ArrowDownTrayIcon class="h-4 w-4" /> Load
          </button>
          <button
            class="btn btn-secondary whitespace-nowrap"
            :disabled="busy || !configPath.trim() || !ws?.loaded"
            title="Re-apply only the environment YAML to the already loaded workspace"
            @click="applyEnv"
          >
            Apply environment YAML
          </button>
        </div>
      </div>
      <div v-if="ws?.loaded" class="mt-4 grid grid-cols-1 gap-2 text-xs sm:grid-cols-3">
        <div class="meta"><span class="meta-k">Source</span><span class="meta-v font-mono" :title="ws.source ?? ''">{{ ws.source ?? '—' }}</span></div>
        <div class="meta"><span class="meta-k">Loaded</span><span class="meta-v">{{ fmtDate(ws.loadedAt) }} <span class="text-slate-400">({{ relTime(ws.loadedAt) }})</span></span></div>
        <div class="meta"><span class="meta-k">Environment</span><span class="meta-v">{{ ws.environment ?? 'repo defaults (none applied)' }}</span></div>
      </div>
      <div v-if="envResult" class="mt-4 rounded-xl border border-blue-100 bg-blue-50/60 p-4 text-sm">
        <div class="mb-2 flex flex-wrap items-center gap-x-5 gap-y-1">
          <span class="font-bold text-blue-800">Applied {{ envResult.applied }}</span>
          <span v-if="envResult.apimServiceName" class="text-slate-600">service: <b class="font-mono">{{ envResult.apimServiceName }}</b></span>
          <span class="text-slate-600"><b>{{ envResult.namedValues }}</b> named values</span>
          <span class="text-slate-600"><b>{{ envResult.backends }}</b> backends</span>
          <span class="text-slate-600"><b>{{ envResult.publishedApis.length }}</b> published APIs</span>
          <span class="text-slate-600"><b>{{ envResult.publishedProducts.length }}</b> published products</span>
        </div>
        <div v-if="envResult.publishedApis.length" class="flex flex-wrap gap-1">
          <span v-for="a in envResult.publishedApis" :key="a" class="rounded-md border border-blue-200 bg-white px-2 py-0.5 font-mono text-[11px] text-blue-700">{{ a }}</span>
        </div>
      </div>
    </div>

    <!-- Empty state -->
    <div v-if="!ws?.loaded" class="card">
      <div class="mx-auto max-w-4xl py-6">
        <div class="mb-6 text-center">
          <ServerStackIcon class="mx-auto mb-3 h-12 w-12 text-blue-500" />
          <h2 class="text-2xl font-extrabold text-slate-900">Run your APIM repo locally</h2>
          <p class="mt-1 text-slate-600">Skip the dev APIM instance: the studio executes your repo's policies against your real backends.</p>
        </div>
        <div class="grid grid-cols-1 gap-4 md:grid-cols-3">
          <div v-for="(s, i) in steps" :key="s.title" class="rounded-2xl border border-blue-100 bg-white p-5">
            <div class="mb-3 flex h-8 w-8 items-center justify-center rounded-full bg-blue-600 text-sm font-extrabold text-white">{{ i + 1 }}</div>
            <h4 class="mb-1 font-extrabold text-slate-900">{{ s.title }}</h4>
            <p class="text-sm text-slate-600">{{ s.text }}</p>
          </div>
        </div>
        <p class="mt-6 text-center text-sm text-slate-500">
          Then open <router-link to="/repo" class="font-bold text-blue-600 hover:underline">Repo &amp; Drift</router-link>
          to write definitions back into the repo and let the pipeline push them to UAT.
        </p>
      </div>
    </div>

    <template v-else>
      <!-- b) Readiness strip -->
      <div class="mb-5 grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-6">
        <div class="stat">
          <div class="stat-k">APIs <span class="info" title="APIs found under apis/. Each is mounted at /gateway/<path>/<version>.">i</span></div>
          <div class="stat-v">{{ ws.apis.length }}</div>
        </div>
        <div class="stat">
          <div class="stat-k">Operations <span class="info" title="Total operations across all APIs. Dots show operation-level policies.">i</span></div>
          <div class="stat-v">{{ operationCount }}</div>
          <div class="stat-s">{{ opPolicyCount }} with policy</div>
        </div>
        <div class="stat">
          <div class="stat-k">Fragments <span class="info" title="Policy fragments under policy fragments/ that can be included with <include-fragment>.">i</span></div>
          <div class="stat-v">{{ ws.fragments.length }}</div>
        </div>
        <div class="stat">
          <div class="stat-k">Products / subs</div>
          <div class="stat-v">{{ ws.products.length }} <span class="text-lg text-slate-400">/ {{ ws.subscriptions.length }}</span></div>
        </div>
        <div
          class="stat col-span-2 cursor-pointer"
          :class="missingNamedValues.length ? 'border-rose-300 bg-rose-50 ring-4 ring-rose-100' : 'border-emerald-200 bg-emerald-50'"
          @click="scrollTo('nv-section'); onlyMissing = true"
        >
          <div class="stat-k" :class="missingNamedValues.length ? 'text-rose-700' : 'text-emerald-700'">
            <KeyIcon class="h-3.5 w-3.5" /> Named values missing a value
            <span class="info" title="Secret values are not in the repo; the pipeline sets them from configuration.<env>.yaml / Key Vault. Set them locally below — they are stored on this machine only and never shown again.">i</span>
          </div>
          <div class="flex items-end justify-between gap-3">
            <div class="stat-v" :class="missingNamedValues.length ? 'text-rose-700' : 'text-emerald-700'">
              {{ missingNamedValues.length }} <span class="text-lg opacity-60">/ {{ ws.namedValues.length }}</span>
            </div>
            <div class="text-right text-[11px] font-semibold" :class="missingNamedValues.length ? 'text-rose-700' : 'text-emerald-700'">
              <template v-if="missingNamedValues.length">
                {{ missingSecrets }} secrets · {{ missingNamedValues.length - missingSecrets }} plain<br />
                <span class="underline">Set them below →</span>
              </template>
              <template v-else>All resolvable</template>
            </div>
          </div>
        </div>
        <div
          class="stat col-span-2 cursor-pointer md:col-span-1 xl:col-span-6"
          :class="backendsNoUrl.length ? 'border-amber-300 bg-amber-50' : ''"
          @click="scrollTo('be-section')"
        >
          <div class="flex flex-wrap items-center justify-between gap-2">
            <div class="stat-k" :class="backendsNoUrl.length ? 'text-amber-700' : ''">
              Backends with no URL
              <span class="info" title="Backends whose effective URL (override > environment YAML > repo) is empty. Calls via set-backend-service to these will fail locally.">i</span>
            </div>
            <div class="flex items-center gap-3">
              <span class="text-2xl font-extrabold" :class="backendsNoUrl.length ? 'text-amber-700' : 'text-slate-900'">{{ backendsNoUrl.length }}</span>
              <span class="text-xs text-slate-500">of {{ ws.backends.length }}</span>
              <span v-for="b in backendsNoUrl.slice(0, 6)" :key="b.name" class="rounded-md border border-amber-200 bg-white px-2 py-0.5 font-mono text-[11px] text-amber-700">{{ b.name }}</span>
            </div>
          </div>
        </div>
      </div>

      <!-- c) APIs table -->
      <div class="card mb-5">
        <div class="mb-4 flex flex-wrap items-center justify-between gap-3">
          <div>
            <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Routing</p>
            <h3 class="mt-0.5 flex items-center gap-2 font-extrabold text-slate-900">
              APIs <span class="text-slate-400">({{ filteredApis.length }})</span>
              <span class="info" title="Gateway path = the URL you call on the local gateway (/gateway + path). Service URL is where forward-request sends traffic; override it to point at a local or dev backend. Clear the field to remove the override.">i</span>
            </h3>
          </div>
          <input v-model="apiFilter" class="input max-w-xs" placeholder="Filter APIs…" />
        </div>
        <div class="overflow-x-auto">
          <table class="tbl">
            <thead>
              <tr>
                <th class="w-8"></th>
                <th>API</th>
                <th>Gateway path</th>
                <th>Versioning</th>
                <th class="text-right">Ops</th>
                <th>Service URL</th>
                <th class="w-24"></th>
              </tr>
            </thead>
            <tbody>
              <template v-for="a in filteredApis" :key="a.name">
                <tr class="hover:bg-blue-50/40">
                  <td>
                    <button class="text-slate-400 hover:text-blue-600" @click="toggleApi(a.name)">
                      <ChevronRightIcon class="h-4 w-4 transition" :class="{ 'rotate-90': expanded.has(a.name) }" />
                    </button>
                  </td>
                  <td>
                    <div class="flex items-center gap-2">
                      <span v-if="a.hasPolicy" class="h-2 w-2 rounded-full bg-blue-500" title="API-level policy"></span>
                      <span class="font-bold text-slate-900">{{ a.displayName }}</span>
                    </div>
                    <div class="font-mono text-[11px] text-slate-400">{{ a.name }}</div>
                  </td>
                  <td class="font-mono text-xs text-blue-700">{{ a.gatewayPath }}</td>
                  <td class="text-xs">
                    <span v-if="a.versioning" class="pill border-violet-200 bg-violet-50 text-violet-700">{{ a.versioning }}</span>
                    <span v-if="a.apiVersion" class="ml-1 font-mono text-slate-600">{{ a.apiVersion }}</span>
                    <span v-if="!a.versioning && !a.apiVersion" class="text-slate-400">—</span>
                    <span v-if="a.subscriptionRequired" class="pill ml-1 border-amber-200 bg-amber-50 text-amber-700" title="Subscription key required">key</span>
                  </td>
                  <td class="text-right font-bold">{{ a.operations.length }}</td>
                  <td class="min-w-[18rem]">
                    <div class="flex items-center gap-2">
                      <input
                        v-model="serviceUrlDraft[a.name]"
                        class="input !py-1.5 font-mono text-xs"
                        :class="{ '!border-amber-300 !bg-amber-50/50': a.serviceUrlOverridden }"
                        placeholder="(none — set-backend-service required)"
                        @keyup.enter="saveServiceUrl(a.name)"
                      />
                      <span v-if="a.serviceUrlOverridden" class="pill border-amber-200 bg-amber-50 text-amber-700">override</span>
                    </div>
                  </td>
                  <td>
                    <button
                      class="btn btn-secondary !min-h-8 !px-3 !py-1 text-xs"
                      :disabled="savingKey === 'api:' + a.name || (serviceUrlDraft[a.name] ?? '') === (a.serviceUrl ?? '')"
                      @click="saveServiceUrl(a.name)"
                    >Save</button>
                  </td>
                </tr>
                <tr v-if="expanded.has(a.name)">
                  <td></td>
                  <td colspan="6" class="!pt-0">
                    <div class="rounded-xl border border-slate-100 bg-slate-50/60 p-2">
                      <div v-if="!a.operations.length" class="p-2 text-xs text-slate-500">No operations defined.</div>
                      <div
                        v-for="op in a.operations"
                        :key="op.name"
                        class="flex flex-wrap items-center gap-3 rounded-lg px-2 py-1.5 hover:bg-white"
                      >
                        <span class="method" :class="methodClass(op.method)">{{ op.method }}</span>
                        <span class="flex-1 font-mono text-xs text-slate-800">{{ op.urlTemplate }}</span>
                        <span class="text-xs text-slate-500">{{ op.displayName }}</span>
                        <span
                          class="h-2 w-2 rounded-full"
                          :class="op.hasPolicy ? 'bg-blue-500' : 'bg-slate-200'"
                          :title="op.hasPolicy ? 'Operation-level policy' : 'No operation policy (inherits API/product/global)'"
                        ></span>
                        <button class="btn btn-secondary !min-h-7 gap-1 !px-2 !py-0.5 text-[11px]" @click="copyOpUrl(a, op)">
                          <ClipboardDocumentIcon class="h-3.5 w-3.5" /> {{ copiedKey === a.name + op.name ? 'Copied' : 'Copy gateway URL' }}
                        </button>
                        <button class="btn btn-primary !min-h-7 gap-1 !px-2 !py-0.5 text-[11px]" @click="tryIt(a, op)">
                          <PlayIcon class="h-3.5 w-3.5" /> Try it
                        </button>
                      </div>
                    </div>
                  </td>
                </tr>
              </template>
              <tr v-if="!filteredApis.length"><td colspan="7" class="py-6 text-center text-sm text-slate-500">No APIs match.</td></tr>
            </tbody>
          </table>
        </div>
      </div>

      <!-- d) Named values -->
      <div id="nv-section" class="card mb-5">
        <div class="mb-4 flex flex-wrap items-center justify-between gap-3">
          <div>
            <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Configuration</p>
            <h3 class="mt-0.5 flex items-center gap-2 font-extrabold text-slate-900">
              Named values <span class="text-slate-400">({{ filteredNamedValues.length }}/{{ ws.namedValues.length }})</span>
              <span class="info" title="Secret values are not in the repo; the pipeline sets them from configuration.<env>.yaml / Key Vault. Set them locally here — they are stored on this machine only and never shown again. Save an empty value to clear a local override.">i</span>
            </h3>
          </div>
          <div class="flex flex-wrap items-center gap-3">
            <label class="flex cursor-pointer items-center gap-2 text-sm font-semibold text-slate-700">
              <input v-model="onlyMissing" type="checkbox" class="h-4 w-4 rounded border-slate-300 text-blue-600" />
              Only missing
            </label>
            <input v-model="nvFilter" class="input max-w-xs" placeholder="Filter named values…" />
          </div>
        </div>
        <div class="max-h-[32rem] overflow-auto">
          <table class="tbl">
            <thead class="sticky top-0 z-10 bg-white">
              <tr>
                <th>Name</th>
                <th>Display name <span class="info" title="The {{displayName}} used inside policy XML.">i</span></th>
                <th>Kind</th>
                <th>State</th>
                <th>Value</th>
                <th class="w-20"></th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="nv in filteredNamedValues" :key="nv.name" :class="!nv.hasValue ? 'bg-rose-50/40' : 'hover:bg-blue-50/40'">
                <td class="font-mono text-xs text-slate-500">{{ nv.name }}</td>
                <td class="font-mono text-xs font-bold text-slate-900">{{ nv.displayName }}</td>
                <td class="whitespace-nowrap">
                  <span v-if="nv.secret" class="pill border-rose-200 bg-rose-50 text-rose-700"><LockClosedIcon class="h-3 w-3" /> secret</span>
                  <span v-if="nv.keyVault" class="pill ml-1 border-violet-200 bg-violet-50 text-violet-700" title="Key Vault reference in APIM">key vault</span>
                  <span v-if="!nv.secret && !nv.keyVault" class="pill border-slate-200 bg-slate-50 text-slate-600">plain</span>
                </td>
                <td class="whitespace-nowrap text-xs">
                  <span v-if="!nv.hasValue" class="font-bold text-rose-600">● missing</span>
                  <span v-else-if="nv.overridden" class="font-bold text-amber-600">● local override</span>
                  <span v-else class="font-bold text-emerald-600">● set</span>
                </td>
                <td class="min-w-[16rem]">
                  <input
                    v-if="nv.secret"
                    v-model="nvDraft[nv.name]"
                    type="password"
                    autocomplete="new-password"
                    class="input !py-1.5 font-mono text-xs"
                    :placeholder="nv.hasValue ? '•••••••• (set — type to replace)' : 'Set local value'"
                    @keyup.enter="saveNamedValue(nv)"
                  />
                  <input
                    v-else
                    v-model="nvDraft[nv.name]"
                    class="input !py-1.5 font-mono text-xs"
                    placeholder="Set local value"
                    @keyup.enter="saveNamedValue(nv)"
                  />
                </td>
                <td>
                  <button
                    class="btn btn-secondary !min-h-8 !px-3 !py-1 text-xs"
                    :disabled="savingKey === 'nv:' + nv.name || !nvDirty(nv)"
                    @click="saveNamedValue(nv)"
                  >Save</button>
                </td>
              </tr>
              <tr v-if="!filteredNamedValues.length"><td colspan="6" class="py-6 text-center text-sm text-slate-500">{{ onlyMissing ? 'Nothing missing — every named value resolves.' : 'No named values match.' }}</td></tr>
            </tbody>
          </table>
        </div>
      </div>

      <div class="mb-5 grid grid-cols-1 gap-5 2xl:grid-cols-2">
        <!-- e) Backends -->
        <div id="be-section" class="card">
          <div class="mb-4">
            <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Targets</p>
            <h3 class="mt-0.5 flex items-center gap-2 font-extrabold text-slate-900">
              Backends <span class="text-slate-400">({{ ws.backends.length }})</span>
              <span class="info" title="Effective URL = local override > environment YAML > repo. Override to point a backend at localhost or a dev instance. Save an empty value to remove the override.">i</span>
            </h3>
          </div>
          <div class="overflow-x-auto">
            <table class="tbl">
              <thead><tr><th>Backend</th><th>Effective URL</th><th class="w-20"></th></tr></thead>
              <tbody>
                <tr v-for="b in ws.backends" :key="b.name" :class="!b.url ? 'bg-amber-50/50' : 'hover:bg-blue-50/40'">
                  <td>
                    <div class="font-mono text-xs font-bold text-slate-900">{{ b.name }}</div>
                    <div v-if="b.title && b.title !== b.name" class="text-[11px] text-slate-500">{{ b.title }}</div>
                    <span v-if="b.overridden" class="pill mt-1 border-amber-200 bg-amber-50 text-amber-700">overridden</span>
                  </td>
                  <td class="min-w-[16rem]">
                    <input v-model="beDraft[b.name]" class="input !py-1.5 font-mono text-xs" placeholder="https://…" @keyup.enter="saveBackend(b.name)" />
                    <div class="mt-1 truncate font-mono text-[11px] text-slate-400" :title="b.repoUrl">repo: {{ b.repoUrl || '—' }}</div>
                  </td>
                  <td>
                    <button
                      class="btn btn-secondary !min-h-8 !px-3 !py-1 text-xs"
                      :disabled="savingKey === 'be:' + b.name || (beDraft[b.name] ?? '') === (b.url ?? '')"
                      @click="saveBackend(b.name)"
                    >Save</button>
                  </td>
                </tr>
                <tr v-if="!ws.backends.length"><td colspan="3" class="py-6 text-center text-sm text-slate-500">No backends in this repo.</td></tr>
              </tbody>
            </table>
          </div>
        </div>

        <div class="flex flex-col gap-5">
          <!-- f) Subscriptions -->
          <div class="card">
            <div class="mb-4">
              <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Access</p>
              <h3 class="mt-0.5 flex items-center gap-2 font-extrabold text-slate-900">
                Local subscriptions <span class="text-slate-400">({{ ws.subscriptions.length }})</span>
                <span class="info" title="Keys accepted by the local gateway in Ocp-Apim-Subscription-Key. They exist on this machine only and have nothing to do with your real APIM subscriptions.">i</span>
              </h3>
            </div>
            <div class="mb-4 grid grid-cols-1 gap-2 sm:grid-cols-[minmax(0,1fr)_minmax(0,1fr)_auto]">
              <input v-model="subName" class="input" placeholder="Subscription name, e.g. local-dev" @keyup.enter="addSub" />
              <select v-model="subProduct" class="input">
                <option value="">All APIs (no product)</option>
                <option v-for="p in ws.products" :key="p.name" :value="p.name">{{ p.displayName }}</option>
              </select>
              <button class="btn btn-primary gap-1" :disabled="!subName.trim() || savingKey === 'sub'" @click="addSub">
                <PlusIcon class="h-4 w-4" /> Add
              </button>
            </div>
            <div v-if="newKey" class="mb-4 rounded-xl border border-amber-300 bg-amber-50 p-3">
              <div class="mb-2 flex items-center gap-2 text-xs font-bold text-amber-800">
                <ExclamationTriangleIcon class="h-4 w-4" /> Copy this key now — it won't be shown again ({{ newKey.name }})
              </div>
              <div class="flex items-center gap-2">
                <code class="flex-1 select-all break-all rounded-lg border border-amber-200 bg-white px-3 py-2 font-mono text-xs text-slate-900">{{ newKey.key }}</code>
                <button class="btn btn-secondary gap-1 !min-h-9 text-xs" @click="copyText(newKey.key, 'newkey')">
                  <ClipboardDocumentIcon class="h-4 w-4" /> {{ copiedKey === 'newkey' ? 'Copied' : 'Copy' }}
                </button>
                <button class="text-amber-600 hover:text-amber-800" title="Dismiss" @click="newKey = null"><XMarkIcon class="h-4 w-4" /></button>
              </div>
            </div>
            <table class="tbl">
              <thead><tr><th>Name</th><th>Product</th><th>Key</th><th class="w-10"></th></tr></thead>
              <tbody>
                <tr v-for="s in ws.subscriptions" :key="s.name" class="hover:bg-blue-50/40">
                  <td class="font-bold text-slate-900">{{ s.name }}</td>
                  <td class="text-xs">{{ productName(s.product) }}</td>
                  <td class="font-mono text-xs text-slate-500">{{ s.key }}</td>
                  <td>
                    <button class="text-slate-400 hover:text-rose-600" title="Delete subscription" :disabled="savingKey === 'delsub:' + s.name" @click="delSub(s.name)">
                      <TrashIcon class="h-4 w-4" />
                    </button>
                  </td>
                </tr>
                <tr v-if="!ws.subscriptions.length"><td colspan="4" class="py-4 text-center text-sm text-slate-500">No local subscriptions yet.</td></tr>
              </tbody>
            </table>
          </div>

          <!-- g) Settings -->
          <div class="card">
            <div class="mb-4">
              <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Behaviour</p>
              <h3 class="mt-0.5 font-extrabold text-slate-900">Gateway settings</h3>
            </div>
            <div class="space-y-3">
              <label class="toggle-row">
                <div>
                  <div class="flex items-center gap-2 text-sm font-bold text-slate-900">
                    Enforce subscription keys
                    <span class="info" title="When on, APIs/products marked subscriptionRequired reject calls without a valid local key (401), exactly as APIM does. Turn off for quick local testing.">i</span>
                  </div>
                  <div class="text-xs text-slate-500">Reject calls without a valid Ocp-Apim-Subscription-Key.</div>
                </div>
                <input type="checkbox" class="h-5 w-5 rounded border-slate-300 text-blue-600" :checked="ws.settings.enforceSubscriptionKeys" @change="setSetting('enforceSubscriptionKeys', ($event.target as HTMLInputElement).checked)" />
              </label>
              <label class="toggle-row">
                <div>
                  <div class="flex items-center gap-2 text-sm font-bold text-slate-900">
                    Allow managed identity
                    <span class="info" title="authentication-managed-identity is emulated with your local az login / Visual Studio sign-in. Turn off to have those policies fail instead of acquiring tokens as you.">i</span>
                  </div>
                  <div class="text-xs text-slate-500">Use your developer credentials for authentication-managed-identity.</div>
                </div>
                <input type="checkbox" class="h-5 w-5 rounded border-slate-300 text-blue-600" :checked="ws.settings.allowManagedIdentity" @change="setSetting('allowManagedIdentity', ($event.target as HTMLInputElement).checked)" />
              </label>
              <div class="toggle-row">
                <div>
                  <div class="flex items-center gap-2 text-sm font-bold text-slate-900">
                    Local state
                    <span class="info" title="rate-limit / quota counters and cache-store entries live in memory on this machine. Reset them to start a test from a clean slate.">i</span>
                  </div>
                  <div class="text-xs text-slate-500">Rate-limit / quota counters and cache entries.</div>
                </div>
                <button class="btn btn-secondary gap-1 text-xs" :disabled="savingKey === 'reset'" @click="resetState">
                  <ArrowPathIcon class="h-4 w-4" /> Reset rate-limit counters &amp; cache
                </button>
              </div>
            </div>
          </div>
        </div>
      </div>
    </template>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { useRouter } from 'vue-router'
import {
  ArrowDownTrayIcon,
  ArrowPathIcon,
  ChartBarIcon,
  CheckCircleIcon,
  ChevronRightIcon,
  ClipboardDocumentIcon,
  ExclamationTriangleIcon,
  FolderOpenIcon,
  KeyIcon,
  LockClosedIcon,
  PlayIcon,
  PlusIcon,
  ServerStackIcon,
  TrashIcon,
  XMarkIcon
} from '@heroicons/vue/24/outline'
import {
  gatewayApi,
  type EnvironmentApplied,
  type Workspace,
  type WorkspaceApi,
  type WorkspaceNamedValue,
  type WorkspaceOperation
} from '../services/gateway'
import RunningJobs from '@/components/RunningJobs.vue'
import { jobsOf, usePageJobs } from '@/services/jobs'

const router = useRouter()

const ws = ref<Workspace | null>(null)
const working = ref(false)
const busy = computed(() => working.value || jobsOf('load-gateway').length > 0)
const error = ref('')
const notice = ref('')
const envResult = ref<EnvironmentApplied | null>(null)
const folderPath = ref(localStorage.getItem('gw-folder') ?? '')
const configPath = ref(localStorage.getItem('gw-config') ?? '')

const apiFilter = ref('')
const nvFilter = ref('')
const onlyMissing = ref(false)
const expanded = ref(new Set<string>())
const serviceUrlDraft = reactive<Record<string, string>>({})
const nvDraft = reactive<Record<string, string>>({})
const beDraft = reactive<Record<string, string>>({})
const savingKey = ref('')
const copiedKey = ref('')

const subName = ref('')
const subProduct = ref('')
const newKey = ref<{ name: string; key: string } | null>(null)

const steps = [
  { title: 'Load your APIOps folder', text: 'Point at the extractor output (apis/, policy fragments/, named values/, backends/, products/, policy.xml) and optionally a configuration.<env>.yaml.' },
  { title: 'Set secrets & backends', text: 'Secrets are not in the repo. Set them locally (stored on this machine only) and override backend / service URLs if needed.' },
  { title: 'Call /gateway/… from API Tester', text: 'Requests run through your real policy chain. Every call produces a step-by-step trace with a waterfall of policies and outbound calls.' }
]

function errMsg(err: any): string {
  return err?.response?.data?.error ?? err?.message ?? String(err)
}

function syncDrafts(w: Workspace) {
  for (const k of Object.keys(serviceUrlDraft)) delete serviceUrlDraft[k]
  for (const k of Object.keys(nvDraft)) delete nvDraft[k]
  for (const k of Object.keys(beDraft)) delete beDraft[k]
  for (const a of w.apis) serviceUrlDraft[a.name] = a.serviceUrl ?? ''
  for (const nv of w.namedValues) nvDraft[nv.name] = nv.secret ? '' : (nv.value ?? '')
  for (const b of w.backends) beDraft[b.name] = b.url ?? ''
}

function setWs(w: Workspace) {
  ws.value = w
  syncDrafts(w)
}

async function refresh() {
  working.value = true
  try {
    setWs(await gatewayApi.workspace())
  } catch (err) {
    error.value = errMsg(err)
  } finally {
    working.value = false
  }
}

async function load() {
  const path = folderPath.value.trim()
  if (!path) return
  const yaml = configPath.value.trim()
  working.value = true
  error.value = ''
  try {
    localStorage.setItem('gw-folder', path)
    localStorage.setItem('gw-config', yaml)
    setWs(await gatewayApi.loadFolder(path, yaml || undefined))
    envResult.value = null
    notice.value = `Loaded ${ws.value?.apis.length ?? 0} APIs from ${path}`
  } catch (err) {
    error.value = errMsg(err)
  } finally {
    working.value = false
  }
}

// Left while it was loading. What is loaded now may be newer than that answer, so read it again.
usePageJobs(['load-gateway'], async (job, result) => {
  try {
    await result()
    await refresh()
    notice.value = `${job.title}: finished.`
  } catch (err) {
    error.value = errMsg(err)
  }
})

async function applyEnv() {
  const yaml = configPath.value.trim()
  if (!yaml) return
  working.value = true
  error.value = ''
  try {
    localStorage.setItem('gw-config', yaml)
    envResult.value = await gatewayApi.applyEnvironment(yaml)
    setWs(await gatewayApi.workspace())
  } catch (err) {
    error.value = errMsg(err)
  } finally {
    working.value = false
  }
}

const operationCount = computed(() => ws.value?.apis.reduce((n, a) => n + a.operations.length, 0) ?? 0)
const opPolicyCount = computed(() => ws.value?.apis.reduce((n, a) => n + a.operations.filter(o => o.hasPolicy).length, 0) ?? 0)
const missingNamedValues = computed(() => ws.value?.namedValues.filter(n => !n.hasValue) ?? [])
const missingSecrets = computed(() => missingNamedValues.value.filter(n => n.secret || n.keyVault).length)
const backendsNoUrl = computed(() => ws.value?.backends.filter(b => !b.url) ?? [])

const filteredApis = computed(() => {
  const q = apiFilter.value.trim().toLowerCase()
  const list = ws.value?.apis ?? []
  if (!q) return list
  return list.filter(a => [a.name, a.displayName, a.gatewayPath, a.serviceUrl ?? ''].some(s => s.toLowerCase().includes(q)))
})

const filteredNamedValues = computed(() => {
  const q = nvFilter.value.trim().toLowerCase()
  let list = ws.value?.namedValues ?? []
  if (onlyMissing.value) list = list.filter(n => !n.hasValue)
  if (q) list = list.filter(n => n.name.toLowerCase().includes(q) || n.displayName.toLowerCase().includes(q))
  return [...list].sort((a, b) => Number(a.hasValue) - Number(b.hasValue) || a.displayName.localeCompare(b.displayName))
})

function toggleApi(name: string) {
  const s = new Set(expanded.value)
  if (s.has(name)) s.delete(name)
  else s.add(name)
  expanded.value = s
}

function methodClass(m: string): string {
  switch (m.toUpperCase()) {
    case 'GET': return 'bg-emerald-50 text-emerald-700 border-emerald-200'
    case 'POST': return 'bg-info-50 text-info-700 border-info-200'
    case 'PUT': return 'bg-amber-50 text-amber-700 border-amber-200'
    case 'PATCH': return 'bg-violet-50 text-violet-700 border-violet-200'
    case 'DELETE': return 'bg-rose-50 text-rose-700 border-rose-200'
    default: return 'bg-slate-50 text-slate-700 border-slate-200'
  }
}

function opPath(a: WorkspaceApi, op: WorkspaceOperation): string {
  return a.gatewayPath + op.urlTemplate.split('?')[0]
}

async function copyText(text: string, key: string) {
  try {
    await navigator.clipboard.writeText(text)
    copiedKey.value = key
    setTimeout(() => { if (copiedKey.value === key) copiedKey.value = '' }, 1500)
  } catch (err) {
    error.value = 'Clipboard unavailable: ' + errMsg(err)
  }
}

function copyOpUrl(a: WorkspaceApi, op: WorkspaceOperation) {
  copyText(`${location.origin}/gateway${opPath(a, op)}`, a.name + op.name)
}

function tryIt(a: WorkspaceApi, op: WorkspaceOperation) {
  router.push({ path: '/api-tester', query: { gateway: '1', method: op.method, path: opPath(a, op) } })
}

async function withSave(key: string, fn: () => Promise<void>) {
  savingKey.value = key
  error.value = ''
  try {
    await fn()
  } catch (err) {
    error.value = errMsg(err)
  } finally {
    savingKey.value = ''
  }
}

function saveServiceUrl(name: string) {
  return withSave('api:' + name, async () => {
    setWs(await gatewayApi.setOverrides({ serviceUrls: { [name]: (serviceUrlDraft[name] ?? '').trim() } }))
  })
}

function nvDirty(nv: WorkspaceNamedValue): boolean {
  const d = nvDraft[nv.name] ?? ''
  return nv.secret ? d.length > 0 : d !== (nv.value ?? '')
}

function saveNamedValue(nv: WorkspaceNamedValue) {
  if (!nvDirty(nv)) return
  return withSave('nv:' + nv.name, async () => {
    setWs(await gatewayApi.setOverrides({ namedValues: { [nv.displayName]: nvDraft[nv.name] ?? '' } }))
    notice.value = `Saved ${nv.secret ? 'secret ' : ''}${nv.displayName} locally.`
  })
}

function saveBackend(name: string) {
  return withSave('be:' + name, async () => {
    setWs(await gatewayApi.setOverrides({ backends: { [name]: (beDraft[name] ?? '').trim() } }))
  })
}

function productName(p: string | null): string {
  if (!p) return 'All APIs'
  return ws.value?.products.find(x => x.name === p)?.displayName ?? p
}

function addSub() {
  const name = subName.value.trim()
  if (!name) return
  return withSave('sub', async () => {
    const res = await gatewayApi.addSubscription(name, subProduct.value || undefined)
    newKey.value = { name: res.name, key: res.key }
    subName.value = ''
    setWs(await gatewayApi.workspace())
  })
}

function delSub(name: string) {
  if (!confirm(`Delete local subscription "${name}"?`)) return
  return withSave('delsub:' + name, async () => {
    await gatewayApi.deleteSubscription(name)
    if (newKey.value?.name === name) newKey.value = null
    setWs(await gatewayApi.workspace())
  })
}

function setSetting(key: 'enforceSubscriptionKeys' | 'allowManagedIdentity', value: boolean) {
  return withSave('settings', async () => {
    setWs(await gatewayApi.setSettings({ [key]: value }))
  })
}

function resetState() {
  return withSave('reset', async () => {
    await gatewayApi.resetState()
    notice.value = 'Rate-limit / quota counters and cache cleared.'
  })
}

function scrollTo(id: string) {
  document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' })
}

function fmtDate(s: string | null): string {
  if (!s) return '—'
  const d = new Date(s)
  return isNaN(d.getTime()) ? s : d.toLocaleString()
}

function relTime(s: string | null): string {
  if (!s) return ''
  const diff = (Date.now() - new Date(s).getTime()) / 1000
  if (!isFinite(diff)) return ''
  if (diff < 60) return `${Math.max(0, Math.round(diff))}s ago`
  if (diff < 3600) return `${Math.round(diff / 60)}m ago`
  if (diff < 86400) return `${Math.round(diff / 3600)}h ago`
  return `${Math.round(diff / 86400)}d ago`
}

onMounted(refresh)
</script>

<style scoped>
.info {
  @apply inline-flex h-4 w-4 flex-none cursor-help items-center justify-center rounded-full border border-slate-300 bg-white font-serif text-[10px] font-bold normal-case italic tracking-normal text-slate-500;
}
.lbl {
  @apply mb-1 block text-xs font-bold text-slate-600;
}
.meta {
  @apply flex min-w-0 flex-col rounded-xl border border-slate-100 bg-slate-50/70 px-3 py-2;
}
.meta-k {
  @apply text-[10px] font-extrabold uppercase tracking-[0.15em] text-slate-400;
}
.meta-v {
  @apply truncate text-slate-800;
}
.stat {
  @apply rounded-2xl border border-blue-100 bg-white p-4 shadow-sm transition;
}
.stat-k {
  @apply flex items-center gap-1.5 text-[11px] font-extrabold uppercase tracking-[0.12em] text-slate-500;
}
.stat-v {
  @apply mt-1 text-3xl font-extrabold text-slate-900;
}
.stat-s {
  @apply text-[11px] text-slate-500;
}
.tbl {
  @apply w-full text-left text-sm;
}
.tbl th {
  @apply border-b border-slate-200 px-2 py-2 text-[11px] font-extrabold uppercase tracking-[0.1em] text-slate-500;
}
.tbl td {
  @apply border-b border-slate-100 px-2 py-2 align-middle;
}
.pill {
  @apply inline-flex items-center gap-1 rounded-md border px-1.5 py-0.5 text-[10px] font-bold uppercase tracking-wide;
}
.method {
  @apply inline-block w-16 rounded-md border px-1.5 py-0.5 text-center font-mono text-[10px] font-extrabold;
}
.toggle-row {
  @apply flex cursor-pointer items-center justify-between gap-4 rounded-xl border border-slate-100 bg-slate-50/50 px-4 py-3;
}
</style>
