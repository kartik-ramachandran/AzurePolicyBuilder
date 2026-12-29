<template>
  <div class="api-tester">
    <div class="page-hero">
      <div>
        <div class="page-kicker">
          Request workspace
        </div>
        <h1 class="page-title">API Tester</h1>
        <p class="page-says">Compose, authenticate and inspect API calls in one focused workspace.</p>
      </div>
      <div class="flex flex-wrap items-center gap-2">
        <span class="inline-flex items-center gap-2 rounded-full border border-emerald-200 bg-emerald-50 px-3 py-1.5 text-xs font-bold text-emerald-700">
          <span class="h-1.5 w-1.5 rounded-full bg-emerald-500"></span> Agent online
        </span>
        <span class="rounded-full border border-blue-100 bg-blue-50 px-3 py-1.5 text-xs font-bold text-blue-700">Local environment</span>
      </div>
    </div>

    <nav class="page-tabs" aria-label="API Tester">
      <button v-for="t in pageTabs" :key="t.id" type="button" :aria-current="page === t.id ? 'page' : undefined" @click="page = t.id">{{ t.label }}</button>
    </nav>

    <TestResults v-if="page === 'results'" />
    <LoadTest v-else-if="page === 'load'" :current="request" :collections="collections" />

    <RunningJobs v-if="page === 'request'" :kinds="['send']" />

    <div v-show="page === 'request'" class="grid grid-cols-1 gap-5 xl:grid-cols-[17rem_minmax(0,1fr)]">
      <!-- Sidebar - Collections & History -->
      <div>
        <div class="card xl:sticky xl:top-24">
          <div class="flex items-center justify-between mb-4">
            <div>
              <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Library</p>
              <h3 class="mt-0.5 font-extrabold text-slate-900">Collections</h3>
            </div>
            <button @click="showNewCollection = true" class="grid h-9 w-9 place-items-center rounded-xl bg-blue-50 text-primary-600 transition hover:bg-blue-600 hover:text-white" title="New collection">
              <svg class="w-5 h-5" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M12 4v16m8-8H4" />
              </svg>
            </button>
          </div>

          <!-- Collections List -->
          <div class="space-y-2 mb-6 max-h-60 overflow-y-auto">
            <div
              v-for="collection in collections"
              :key="collection.id"
              class="rounded-xl border border-transparent p-2.5 transition hover:border-blue-100 hover:bg-blue-50/70"
            >
              <div class="flex items-center justify-between cursor-pointer" @click="toggleCollection(collection)">
                <div class="flex items-center gap-2">
                  <svg class="w-4 h-4 text-gray-400" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                    <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M3 7v10a2 2 0 002 2h14a2 2 0 002-2V9a2 2 0 00-2-2h-6l-2-2H5a2 2 0 00-2 2z" />
                  </svg>
                  <span class="text-sm font-medium">{{ collection.name }}</span>
                </div>
                <span class="flex items-center gap-2">
                  <button
                    v-if="collection.requests.length"
                    type="button"
                    class="rounded-lg bg-blue-50 px-2 py-0.5 text-xs font-bold text-primary-600 hover:bg-blue-100 disabled:opacity-50"
                    :disabled="run?.running"
                    :aria-label="`Run all requests in ${collection.name}`"
                    @click.stop="runCollection(collection)"
                  >Run all</button>
                  <span class="text-xs text-gray-500">{{ collection.requests.length }}</span>
                </span>
              </div>

              <div v-if="selectedCollection?.id === collection.id" class="ml-6 mt-1 space-y-1">
                <div
                  v-for="(saved, sIdx) in collection.requests"
                  :key="sIdx"
                  class="flex items-center justify-between rounded px-1 py-0.5 hover:bg-gray-100"
                >
                  <div class="flex-1 cursor-pointer truncate" @click="loadSavedRequest(collection, saved)">
                    <span :class="['text-xs font-semibold mr-1', methodClass(saved.method)]">{{ saved.method }}</span>
                    <span class="text-xs text-gray-700">{{ saved.name }}</span>
                  </div>
                  <button
                    @click="deleteSavedRequest(collection, sIdx)"
                    class="text-gray-400 hover:text-red-600 ml-1"
                    title="Remove"
                  >
                    <svg class="w-3.5 h-3.5" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                      <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M6 18L18 6M6 6l12 12" />
                    </svg>
                  </button>
                </div>
                <div v-if="collection.requests.length === 0" class="text-xs text-gray-400">
                  No saved requests
                </div>
              </div>
            </div>
          </div>

          <!-- History -->
          <div class="border-t border-slate-100 pt-5">
            <div class="mb-2 flex items-center justify-between">
              <h3 class="font-extrabold text-slate-900">Recent</h3>
              <span class="rounded-full bg-slate-100 px-2 py-0.5 text-[11px] font-bold text-slate-500">{{ history.length }}</span>
            </div>
            <div class="space-y-1 max-h-60 overflow-y-auto">
              <div
                v-for="(item, idx) in history.slice(0, 10)"
                :key="idx"
                class="p-2 rounded hover:bg-gray-50 cursor-pointer text-sm"
                @click="loadFromHistory(item)"
              >
                <div :class="['text-xs font-semibold mb-1', methodClass(item.method)]">
                  {{ item.method }}
                </div>
                <div class="text-xs text-gray-600 truncate">{{ item.url }}</div>
                <div v-if="item.resultId" :class="['text-xs', item.passed ? 'text-gray-500' : 'text-red-600']">{{ item.status || 'No answer' }}, {{ formatMs(item.timeMs) }}</div>
              </div>
            </div>
          </div>

          <button @click="clearHistory" class="btn btn-secondary w-full mt-4 text-sm">
            Clear History
          </button>
        </div>
      </div>

      <!-- Main Content - Request Builder -->
      <div class="min-w-0 space-y-5">
        <section v-if="run" class="card collection-run">
          <div class="flex flex-wrap items-center gap-x-3 gap-y-2">
            <h3 class="font-extrabold text-slate-900">{{ run.name }}</h3>
            <span class="text-sm text-slate-500" role="status">{{ runText }}</span>
            <span class="ml-auto flex gap-2">
              <button v-if="run.running" type="button" class="btn btn-secondary text-sm" @click="stopRun">Stop</button>
              <template v-else>
                <button type="button" class="btn btn-secondary text-sm" v-if="run.collection" @click="runAgain">Run again</button>
                <button type="button" class="btn btn-secondary text-sm" @click="run = null">Close</button>
              </template>
            </span>
          </div>
          <ul class="mt-3 divide-y divide-slate-100">
            <li v-for="item in run.items" :key="item.request.id">
              <button type="button" class="flex w-full items-center gap-3 py-2 text-left text-sm" :disabled="!item.result" @click="showRunItem(item)">
                <PassChip v-if="item.result" :passed="item.result.passed" />
                <span v-else class="w-16 shrink-0 text-xs font-semibold text-slate-400">{{ item.sending ? 'Sending' : run.running ? 'Waiting' : 'Skipped' }}</span>
                <span class="min-w-0 flex-1">
                  <span class="block truncate"><span :class="['mr-1.5 text-xs font-bold', methodClass(item.request.method)]">{{ item.request.method }}</span>{{ item.request.name }}</span>
                  <span v-if="item.result?.reason" class="block truncate text-xs text-red-600" :title="item.result.reason">{{ item.result.reason }}</span>
                </span>
                <span v-if="item.result" class="shrink-0 text-right text-xs tabular-nums text-slate-500">{{ item.result.status || 'No answer' }}<br>{{ formatMs(item.result.timeMs) }}</span>
              </button>
            </li>
          </ul>
        </section>

        <div class="card overflow-hidden !p-0">
          <div class="flex items-center justify-between border-b border-blue-100/70 bg-gradient-to-r from-blue-50/80 to-orange-50/40 px-5 py-3.5">
            <div class="flex items-center gap-2 text-sm font-extrabold text-slate-800">
              <span class="grid h-7 w-7 place-items-center rounded-lg bg-white text-blue-600 shadow-sm">
                <svg class="h-4 w-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M5 12h14m-6-6 6 6-6 6" /></svg>
              </span>
              {{ loaded ? loaded.saved.name : 'New request' }}
            </div>
            <span class="flex items-center gap-3 text-xs font-semibold text-slate-400">
              {{ !loaded ? 'Unsaved request' : edited ? 'Edited, not saved' : `Saved in ${loaded.collection.name}` }}
              <button v-if="loaded" type="button" class="font-bold text-primary-600 hover:underline" @click="startNew">New request</button>
            </span>
          </div>
          <div class="p-5 sm:p-6">
          <!-- Target: direct call vs through the local APIM gateway -->
          <div class="mb-4 flex flex-col gap-3 rounded-2xl border border-blue-100 bg-white p-3 lg:flex-row lg:items-center">
            <div class="inline-flex rounded-xl border border-slate-200 bg-slate-50 p-1 text-xs font-extrabold">
              <button
                type="button"
                :class="['rounded-lg px-3 py-1.5 transition', request.mode === 'direct' ? 'bg-white text-slate-900 shadow' : 'text-slate-500 hover:text-slate-800']"
                @click="request.mode = 'direct'"
              >Direct to backend</button>
              <button
                type="button"
                :class="['rounded-lg px-3 py-1.5 transition', request.mode === 'gateway' ? 'bg-orange-500 text-[#0c1f16] shadow' : 'text-slate-500 hover:text-slate-800']"
                @click="request.mode = 'gateway'"
              >Through local gateway</button>
            </div>
            <p v-if="request.mode === 'direct'" class="text-xs text-slate-500">
              Calls the URL as-is. No APIM policies run.
            </p>
            <div v-else class="flex min-w-0 flex-1 flex-col gap-2 sm:flex-row sm:items-center">
              <select v-model="gatewayOperationKey" class="input sm:max-w-md" @change="applyGatewayOperation">
                <option value="">Pick an operation…</option>
                <optgroup v-for="api in gatewayApis" :key="api.name" :label="`${api.displayName} · ${api.gatewayPath}`">
                  <option v-for="op in api.operations" :key="op.name" :value="`${api.name}|${op.name}`">
                    {{ op.method }} {{ op.urlTemplate }}
                  </option>
                </optgroup>
              </select>
              <select v-model="request.subscription" class="input sm:max-w-[14rem]" title="Local subscription key added as Ocp-Apim-Subscription-Key">
                <option value="">No subscription key</option>
                <option v-for="s in gatewaySubscriptions" :key="s.name" :value="s.name">{{ s.name }} ({{ s.key }})</option>
              </select>
              <input v-model="request.origin" class="input sm:max-w-[14rem]" placeholder="Origin (CORS test)" title="Sent as x-studio-origin; the gateway treats it as the Origin header" />
              <span
                class="grid h-5 w-5 shrink-0 place-items-center rounded-full border border-slate-300 text-[11px] font-bold text-slate-500"
                title="Requests go to /gateway/<api path>/<operation> on this machine. The studio runs your APIOps policies (global → product → API → operation, fragments, named values) and then calls the real downstream API. No APIM instance needed."
              >i</span>
            </div>
          </div>
          <p v-if="request.mode === 'gateway' && !gatewayLoaded" class="mb-4 rounded-xl border border-amber-200 bg-amber-50 px-3 py-2 text-xs font-semibold text-amber-800">
            No project is loaded in the local gateway yet.
            <router-link to="/gateway" class="underline">Load your APIOps folder</router-link> first.
          </p>

          <!-- Request URL -->
          <div class="request-composer mb-5 flex flex-col gap-2 rounded-2xl border border-blue-100 bg-slate-50/70 p-2 shadow-inner sm:flex-row">
            <span v-if="request.mode === 'gateway'" class="hidden items-center rounded-xl bg-orange-50 px-3 text-xs font-extrabold text-orange-700 sm:inline-flex">/gateway</span>
            <select v-model="request.method" class="input font-extrabold sm:w-32">
              <option value="GET">GET</option>
              <option value="POST">POST</option>
              <option value="PUT">PUT</option>
              <option value="PATCH">PATCH</option>
              <option value="DELETE">DELETE</option>
              <option value="HEAD">HEAD</option>
              <option value="OPTIONS">OPTIONS</option>
            </select>
            <input
              v-model="request.url"
              type="text"
              :placeholder="request.mode === 'gateway' ? '/space/1.0/planets/PL-1' : 'https://api.example.com/endpoint'"
              class="input flex-1"
              @keyup.enter="sendRequest"
            />
            <button v-if="loading && jobsOf('send').length" type="button" class="btn btn-secondary" @click="cancelSend">Cancel</button>
            <button @click="sendRequest" class="btn btn-primary min-w-28" :disabled="loading">
              <svg v-if="!loading" class="mr-2 h-4 w-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="m5 12 14-7-4 14-3-6-7-1Z" /></svg>
              <svg v-else class="mr-2 h-4 w-4 animate-spin" fill="none" viewBox="0 0 24 24"><circle class="opacity-25" cx="12" cy="12" r="10" stroke="currentColor" stroke-width="4"/><path class="opacity-75" fill="currentColor" d="M4 12a8 8 0 0 1 8-8v4a4 4 0 0 0-4 4H4Z"/></svg>
              {{ loading ? 'Sending' : 'Send' }}
            </button>
            <button @click="saveToCollection" class="btn btn-secondary" title="Save request">
              <svg class="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M8 7H5a2 2 0 00-2 2v9a2 2 0 002 2h14a2 2 0 002-2V9a2 2 0 00-2-2h-3m-1 4l-3 3m0 0l-3-3m3 3V4" />
              </svg>
            </button>
          </div>

          <!-- Tabs -->
          <div class="mb-5 border-b border-gray-200">
            <nav class="flex gap-7 overflow-x-auto">
              <button
                v-for="tab in requestTabs"
                :key="tab"
                @click="activeRequestTab = tab"
                :class="[
                  'pb-3 border-b-2 font-bold text-sm transition-colors',
                  activeRequestTab === tab
                    ? 'border-primary-500 text-primary-600'
                    : 'border-transparent text-gray-500 hover:text-gray-700'
                ]"
              >
                {{ tab }}
              </button>
            </nav>
          </div>

          <!-- Tab Content -->
          <div>
            <!-- Headers Tab -->
            <div v-show="activeRequestTab === 'Headers'" class="space-y-2">
              <div v-for="(header, idx) in request.headers" :key="idx" class="flex gap-2">
                <input
                  v-model="header.key"
                  type="text"
                  placeholder="Key"
                  class="input flex-1"
                />
                <input
                  v-model="header.value"
                  type="text"
                  placeholder="Value"
                  class="input flex-1"
                />
                <button @click="request.headers.splice(idx, 1)" class="btn btn-secondary">
                  <svg class="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                    <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M19 7l-.867 12.142A2 2 0 0116.138 21H7.862a2 2 0 01-1.995-1.858L5 7m5 4v6m4-6v6m1-10V4a1 1 0 00-1-1h-4a1 1 0 00-1 1v3M4 7h16" />
                  </svg>
                </button>
              </div>
              <button @click="request.headers.push({ key: '', value: '' })" class="btn btn-secondary">
                Add Header
              </button>
            </div>

            <!-- Body Tab -->
            <div v-show="activeRequestTab === 'Body'">
              <div class="mb-3">
                <select v-model="request.bodyType" class="input w-48">
                  <option value="none">None</option>
                  <option value="json">JSON</option>
                  <option value="xml">XML</option>
                  <option value="text">Text</option>
                  <option value="form">Form Data</option>
                </select>
              </div>
              <textarea
                v-if="request.bodyType !== 'none' && request.bodyType !== 'form'"
                v-model="request.body"
                class="input w-full font-mono text-sm"
                rows="10"
                :placeholder="getBodyPlaceholder()"
              ></textarea>
              <div v-else-if="request.bodyType === 'form'" class="space-y-2">
                <div v-for="(field, idx) in request.formData" :key="idx" class="flex gap-2">
                  <input v-model="field.key" placeholder="Key" class="input flex-1" />
                  <input v-model="field.value" placeholder="Value" class="input flex-1" />
                  <button @click="request.formData.splice(idx, 1)" class="btn btn-secondary">
                    <svg class="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                      <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M6 18L18 6M6 6l12 12" />
                    </svg>
                  </button>
                </div>
                <button @click="request.formData.push({ key: '', value: '' })" class="btn btn-secondary">
                  Add Field
                </button>
              </div>
            </div>

            <!-- Checks Tab -->
            <div v-show="activeRequestTab === 'Checks'" class="grid gap-4 sm:grid-cols-3">
              <p class="text-sm text-slate-500 sm:col-span-3">What makes this request a pass, here and when its collection or a load test runs.</p>
              <label class="block text-sm font-medium">Status is
                <input v-model="request.checks.status" type="text" class="input mt-1 w-full" placeholder="2xx" />
                <span class="mt-1 block text-xs font-normal text-slate-500">200, 2xx, 200-204 or a list such as 200, 404</span>
              </label>
              <label class="block text-sm font-medium">Body contains
                <input v-model="request.checks.bodyContains" type="text" class="input mt-1 w-full" placeholder="Anything" />
                <span class="mt-1 block text-xs font-normal text-slate-500">Capitals matter</span>
              </label>
              <label class="block text-sm font-medium">Faster than (ms)
                <input v-model.number="request.checks.maxMs" type="number" min="1" class="input mt-1 w-full" placeholder="No limit" />
              </label>
            </div>

            <!-- Options Tab -->
            <div v-show="activeRequestTab === 'Options'" class="space-y-4">
              <label class="block max-w-xs text-sm font-medium">Give up after (seconds)
                <input v-model.number="request.timeoutSeconds" type="number" min="1" max="600" class="input mt-1 w-full" placeholder="30" />
              </label>
              <label class="flex items-center gap-2 text-sm font-medium"><input v-model="request.followRedirects" type="checkbox" /> Follow redirects</label>
            </div>

            <!-- Auth Tab -->
            <div v-show="activeRequestTab === 'Auth'">
              <select v-model="request.authType" class="input w-48 mb-3">
                <option value="none">No Auth</option>
                <option value="bearer">Bearer Token</option>
                <option value="apikey">API Key</option>
                <option value="basic">Basic Auth</option>
              </select>

              <div v-if="request.authType === 'bearer'" class="space-y-2">
                <label class="block text-sm font-medium">Token</label>
                <input v-model="request.auth.token" type="text" class="input w-full" />
              </div>

              <div v-else-if="request.authType === 'apikey'" class="space-y-2">
                <label class="block text-sm font-medium">Key</label>
                <input v-model="request.auth.key" type="text" class="input w-full mb-2" />
                <label class="block text-sm font-medium">Value</label>
                <input v-model="request.auth.value" type="text" class="input w-full" />
              </div>

              <div v-else-if="request.authType === 'basic'" class="space-y-2">
                <label class="block text-sm font-medium">Username</label>
                <input v-model="request.auth.username" type="text" class="input w-full mb-2" />
                <label class="block text-sm font-medium">Password</label>
                <input v-model="request.auth.password" type="password" class="input w-full" />
              </div>
            </div>
          </div>
          </div>
        </div>

        <!-- Response -->
        <div v-if="response" class="card overflow-hidden">
          <div class="mb-4 flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
            <h3 class="flex items-center gap-3 font-semibold">Response <PassChip :passed="response.passed" /></h3>
            <div class="flex flex-wrap items-center gap-x-4 gap-y-2 text-sm">
              <span :class="['rounded px-2 py-1 font-semibold', statusClass(response.status)]">
                {{ response.status ? `${response.status} ${response.statusText}` : 'No answer' }}
              </span>
              <span class="text-gray-600">{{ formatMs(response.timeMs) }}</span>
              <span class="text-gray-600">{{ formatSize(response.size) }}</span>
              <router-link
                v-if="response.traceId"
                :to="{ path: '/traces', query: { id: response.traceId } }"
                class="inline-flex items-center gap-1.5 rounded-lg bg-orange-50 px-2.5 py-1 text-xs font-extrabold text-orange-700 hover:bg-orange-100"
                title="Step-by-step policy execution for this request"
              >View policy trace →</router-link>
            </div>
          </div>
          <ResponseView :result="response" />
        </div>

        <div v-else-if="!error" class="response-empty">
          <div class="response-empty__icon">
            <svg class="h-7 w-7" fill="none" stroke="currentColor" viewBox="0 0 24 24">
              <path stroke-linecap="round" stroke-linejoin="round" stroke-width="1.8" d="M8 9h8m-8 4h5m-8 8h14a2 2 0 0 0 2-2V7a2 2 0 0 0-2-2h-3l-2-2h-4L8 5H5a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2Z" />
            </svg>
          </div>
          <div>
            <h3 class="font-extrabold text-slate-900">Your response will appear here</h3>
            <p class="mt-1 text-sm text-slate-500">Enter a URL, configure the request and press Send.</p>
          </div>
          <div class="ml-auto hidden items-center gap-4 text-xs font-bold text-slate-400 sm:flex">
            <span>Status</span><span>Time</span><span>Size</span>
          </div>
        </div>

        <!-- Error -->
        <div v-if="error" class="card bg-red-50 border-red-200">
          <div class="flex items-start gap-3">
            <svg class="w-5 h-5 text-red-600 mt-0.5" fill="none" stroke="currentColor" viewBox="0 0 24 24">
              <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M12 8v4m0 4h.01M21 12a9 9 0 11-18 0 9 9 0 0118 0z" />
            </svg>
            <div>
              <h4 class="font-semibold text-red-900 mb-1">Not sent</h4>
              <p class="text-red-700 text-sm">{{ error }}</p>
            </div>
          </div>
        </div>
      </div>
    </div>

    <!-- Save to Collection Modal -->
    <div v-if="showSaveModal" class="fixed inset-0 bg-black bg-opacity-50 flex items-center justify-center z-50">
      <div class="bg-white rounded-lg p-6 max-w-md w-full mx-4">
        <h3 class="text-lg font-semibold mb-4">Save Request to Collection</h3>

        <label class="block text-sm font-medium mb-1">Request Name</label>
        <input
          v-model="saveRequestName"
          type="text"
          placeholder="My request"
          class="input w-full mb-4"
        />

        <label class="block text-sm font-medium mb-1">Collection</label>
        <select v-model="saveTargetCollectionId" class="input w-full mb-4">
          <option v-for="collection in collections" :key="collection.id" :value="collection.id">
            {{ collection.name }}
          </option>
          <option value="__new__">+ New collection…</option>
        </select>

        <input
          v-if="saveTargetCollectionId === '__new__'"
          v-model="saveNewCollectionName"
          type="text"
          placeholder="New collection name"
          class="input w-full mb-4"
          @keyup.enter="confirmSaveToCollection"
        />

        <div class="flex flex-wrap gap-2 justify-end">
          <button @click="showSaveModal = false" class="btn btn-secondary">Cancel</button>
          <button v-if="loaded" @click="confirmSaveToCollection" class="btn btn-secondary">Save as new</button>
          <button v-if="loaded" @click="updateSaved" class="btn btn-primary">Update “{{ loaded.saved.name }}”</button>
          <button v-else @click="confirmSaveToCollection" class="btn btn-primary">Save</button>
        </div>
      </div>
    </div>

    <!-- New Collection Modal -->
    <div v-if="showNewCollection" class="fixed inset-0 bg-black bg-opacity-50 flex items-center justify-center z-50">
      <div class="bg-white rounded-lg p-6 max-w-md w-full mx-4">
        <h3 class="text-lg font-semibold mb-4">New Collection</h3>
        <input
          v-model="newCollectionName"
          type="text"
          placeholder="Collection Name"
          class="input w-full mb-4"
          @keyup.enter="createCollection"
        />
        <div class="flex gap-2 justify-end">
          <button @click="showNewCollection = false" class="btn btn-secondary">Cancel</button>
          <button @click="createCollection" class="btn btn-primary">Create</button>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup lang="ts">
import { ref, computed, onMounted, onBeforeUnmount } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import RunningJobs from '@/components/RunningJobs.vue'
import LoadTest from '@/components/tester/LoadTest.vue'
import PassChip from '@/components/tester/PassChip.vue'
import ResponseView from '@/components/tester/ResponseView.vue'
import TestResults from '@/components/tester/TestResults.vue'
import { gatewayApi, type WorkspaceApi } from '@/services/gateway'
import { jobsApi, jobsOf, markSeen, stopJob, usePageJobs, wasStopped, type Job } from '@/services/jobs'
import { error, loaded, request, response, run, sent, type CollectionRun, type RunItem } from '@/services/tester-page'
import { completeRequest, formatMs, formatSize, methodClass, newRequest, statusClass, testerApi, testerError, type Collection, type SavedRequest, type TestResult, type TesterRequest } from '@/services/tester'

interface HistoryItem {
  method: string
  url: string
  timestamp: string
  mode?: 'direct' | 'gateway'
  resultId?: string
  status?: number
  timeMs: number
  passed?: boolean
}

const route = useRoute()
const router = useRouter()

// ── Page tabs; the address keeps the choice so a refresh stays put ──
const pageTabs = [{ id: 'request', label: 'Request' }, { id: 'results', label: 'Results' }, { id: 'load', label: 'Load test' }] as const
type Page = typeof pageTabs[number]['id']
const page = computed<Page>({
  get: () => pageTabs.find(t => t.id === route.query.tab)?.id ?? 'request',
  set: id => { router.replace({ query: { ...route.query, tab: id === 'request' ? undefined : id } }) }
})

const loading = ref(false)

const activeRequestTab = ref('Headers')
const requestTabs = ['Headers', 'Body', 'Auth', 'Checks', 'Options']

const collections = ref<Collection[]>([])
const selectedCollection = ref<Collection | null>(null)
const showNewCollection = ref(false)
const newCollectionName = ref('')
const showSaveModal = ref(false)
const saveRequestName = ref('')
const saveTargetCollectionId = ref('')
const saveNewCollectionName = ref('')
const history = ref<HistoryItem[]>([])

// ── Which saved request is open ──
const compared = [...Object.keys(newRequest()), 'key', 'value', 'token', 'username', 'password', 'status', 'bodyContains', 'maxMs']
const plain = (r: TesterRequest) => JSON.stringify(completeRequest(r), compared)
const edited = computed(() => !!loaded.value && plain(request) !== plain(loaded.value.saved))

// ── Local gateway mode ──
const gatewayApis = ref<WorkspaceApi[]>([])
const gatewaySubscriptions = ref<Array<{ name: string; product: string | null; key: string }>>([])
const gatewayLoaded = ref(false)
const gatewayOperationKey = ref('')

async function refreshGatewayWorkspace() {
  try {
    const ws = await gatewayApi.workspace()
    gatewayLoaded.value = ws.loaded
    gatewayApis.value = ws.apis
    gatewaySubscriptions.value = ws.subscriptions
  } catch {
    gatewayLoaded.value = false
  }
}

function applyGatewayOperation() {
  const [apiName, opName] = gatewayOperationKey.value.split('|')
  const api = gatewayApis.value.find(a => a.name === apiName)
  const op = api?.operations.find(o => o.name === opName)
  if (!api || !op) return
  request.method = op.method.toUpperCase()
  const [path, query] = op.urlTemplate.split('?')
  request.url = api.gatewayPath + path + (query ? '?' + query : '')
}

onMounted(async () => {
  // Older versions kept pasted subscription keys here; the server adds them now
  sessionStorage.removeItem('gw-sub-keys')
  await refreshGatewayWorkspace()
  if (route.query.gateway === '1') {
    startNew()
    request.mode = 'gateway'
    if (typeof route.query.method === 'string') request.method = route.query.method.toUpperCase()
    if (typeof route.query.path === 'string') request.url = route.query.path
  }
})
let left = false
onBeforeUnmount(() => { left = true })

// Load from localStorage
const newId = () => crypto.randomUUID()
collections.value = (JSON.parse(localStorage.getItem('api-tester-collections') || '[]') as Collection[]).map(c => ({
  ...c,
  requests: c.requests.map(r => ({ ...completeRequest(r), id: r.id ?? newId(), name: r.name ?? r.url }))
}))
history.value = JSON.parse(localStorage.getItem('api-tester-history') || '[]')
// The lists were just read again, so point what was open at the new copies
if (loaded.value) {
  const { collection: c, saved: s } = loaded.value
  const collection = collections.value.find(x => x.id === c.id)
  const saved = collection?.requests.find(x => x.id === s.id)
  loaded.value = collection && saved ? { collection, saved } : null
}
if (run.value?.collection) run.value.collection = collections.value.find(c => c.id === run.value!.collection!.id) ?? null

function getBodyPlaceholder(): string {
  const placeholders: Record<string, string> = {
    json: '{\n  "key": "value"\n}',
    xml: '<root>\n  <element>value</element>\n</root>',
    text: 'Enter text here...'
  }
  return placeholders[request.bodyType] || ''
}

async function sendRequest() {
  if (loading.value) return
  localStorage.setItem('api-tester-mode', request.mode)
  const saved = loaded.value?.saved
  const same = saved && saved.method === request.method && saved.url === request.url
  sent.url = request.url
  await receive(testerApi.send({ ...request, name: same ? saved.name : undefined }))
}

async function receive(answer: Promise<TestResult>, asked = false) {
  loading.value = true
  error.value = null
  response.value = null
  try {
    const result = await answer
    response.value = result
    const known = !result.url.includes('••••')
    // After a reload, or for one opened from the Jobs page, the form doesn't hold this request
    if ((asked || !request.url) && known) {
      loaded.value = null
      Object.assign(request, { method: result.method, url: result.url, mode: result.mode })
    }
    if (!asked) addToHistory(result, sent.url || result.url)
  } catch (e) {
    if (!wasStopped(e)) error.value = testerError(e)
  } finally {
    loading.value = false
  }
}

function cancelSend() {
  const jobs = jobsOf('send')
  if (jobs.length) stopJob(jobs[jobs.length - 1].id)
}

usePageJobs(['send'], (_job, result, asked) => {
  if (asked) page.value = 'request'
  receive(result<TestResult>(), asked)
}, { shown: () => page.value === 'request' })

// ── Running a whole collection ──
const runText = computed(() => {
  const r = run.value!
  const done = r.items.filter(i => i.result).length
  const passed = r.items.filter(i => i.result?.passed).length
  if (r.running) return `${done} of ${r.items.length} done`
  return `${passed} of ${r.items.length} passed${r.stopped ? ', stopped early' : ''}`
})

async function runCollection(collection: Collection) {
  error.value = null
  const requests = JSON.parse(JSON.stringify(collection.requests)) as SavedRequest[]
  run.value = { jobId: '', name: collection.name, collection, running: true, stopped: false, items: requests.map(r => ({ request: r })) }
  const mine = run.value
  try {
    mine.jobId = (await testerApi.run(collection.name, requests)).id
    sessionStorage.setItem('api-tester-run', JSON.stringify({ jobId: mine.jobId, collection: collection.id }))
    await followRun(mine)
  } catch (e) {
    error.value = testerError(e)
    if (run.value === mine) run.value = null
  }
}

/** The server sends them; this only shows how far it is. */
async function followRun(r: CollectionRun) {
  for (let misses = 0; !left && run.value === r;) {
    try {
      const job = await jobsApi.get(r.jobId)
      const results = await testerApi.runResults(r.jobId)
      misses = 0
      const known = r.items.length >= results.length && r.items.length > 0
      if (!known) r.items = results.map(x => ({ request: { id: x.id, name: x.name || x.url, method: x.method, url: x.url } }))
      r.items.forEach((item, i) => {
        item.result = results[i]
        item.sending = job.status === 'running' && i === results.length
      })
      if (job.status !== 'running') {
        r.running = false
        r.stopped = job.status !== 'done'
        if (!left && page.value === 'request') markSeen(r.jobId)
        return
      }
    } catch (e) {
      if (++misses < 5) { /* a hiccup */ } else {
        r.running = false
        r.stopped = true
        error.value = testerError(e)
        return
      }
    }
    await new Promise(next => setTimeout(next, 500))
  }
}

function reopenRun(job: Job) {
  if (run.value?.jobId === job.id) { if (!run.value.running) markSeen(job.id); return }
  let started: { jobId?: string; collection?: string } = {}
  try { started = JSON.parse(sessionStorage.getItem('api-tester-run') ?? '{}') } catch { /* show what the server knows */ }
  const collection = started.jobId === job.id ? collections.value.find(c => c.id === started.collection) ?? null : null
  run.value = {
    jobId: job.id, name: /^Run collection (.*) \(\d+ requests?\)$/.exec(job.title)?.[1] ?? job.title, collection, running: true, stopped: false,
    items: (collection?.requests ?? []).map(r => ({ request: r }))
  }
  followRun(run.value)
}

usePageJobs(['run'], (job, _result, asked) => {
  if (asked) page.value = 'request'
  reopenRun(job)
}, { shown: () => page.value === 'request' })
if (run.value?.running) followRun(run.value)

function stopRun() { if (run.value?.jobId) stopJob(run.value.jobId) }
function runAgain() { if (run.value?.collection) runCollection(run.value.collection) }

async function showRunItem(item: RunItem) {
  if (!item.result) return
  const collection = run.value?.collection
  const saved = collection?.requests.find(r => r.id === item.request.id)
  if (saved) loadSavedRequest(collection!, saved)
  error.value = null
  try { response.value = await testerApi.result(item.result.id) } catch (e) { error.value = testerError(e) }
}

// ── History ──
function addToHistory(result: TestResult, url: string) {
  if (history.value.some(h => h.resultId === result.id)) return
  history.value.unshift({
    method: result.method, url, timestamp: result.at, mode: result.mode,
    resultId: result.id, status: result.status, timeMs: result.timeMs, passed: result.passed
  })
  if (history.value.length > 50) history.value.pop()
  localStorage.setItem('api-tester-history', JSON.stringify(history.value))
}

async function loadFromHistory(item: HistoryItem) {
  loaded.value = null
  request.method = item.method
  request.url = item.url
  if (item.mode) request.mode = item.mode
  error.value = null
  response.value = null
  if (!item.resultId) return
  // Its response, if the server still keeps it
  try { response.value = await testerApi.result(item.resultId) } catch { /* cleared or too old */ }
}

function clearHistory() {
  history.value = []
  localStorage.removeItem('api-tester-history')
}

// ── Collections ──
function createCollection() {
  if (!newCollectionName.value.trim()) return
  collections.value.push({ id: newId(), name: newCollectionName.value.trim(), requests: [] })
  persistCollections()
  newCollectionName.value = ''
  showNewCollection.value = false
}

function persistCollections() {
  localStorage.setItem('api-tester-collections', JSON.stringify(collections.value))
}

function toggleCollection(collection: Collection) {
  selectedCollection.value = selectedCollection.value?.id === collection.id ? null : collection
}

function saveToCollection() {
  if (!request.url.trim()) {
    alert('Enter a request URL before saving')
    return
  }
  saveRequestName.value = loaded.value?.saved.name ?? request.url
  saveTargetCollectionId.value =
    loaded.value?.collection.id ?? selectedCollection.value?.id ?? collections.value[0]?.id ?? '__new__'
  saveNewCollectionName.value = ''
  showSaveModal.value = true
}

const snapshot = (id: string): SavedRequest => ({ ...completeRequest(request), id, name: saveRequestName.value.trim() || request.url })

function confirmSaveToCollection() {
  let target: Collection | undefined
  if (saveTargetCollectionId.value === '__new__') {
    const name = saveNewCollectionName.value.trim()
    if (!name) {
      alert('Enter a name for the new collection')
      return
    }
    collections.value.push({ id: newId(), name, requests: [] })
    target = collections.value[collections.value.length - 1]
  } else {
    target = collections.value.find(c => c.id === saveTargetCollectionId.value)
  }
  if (!target) return

  target.requests.push(snapshot(newId()))
  loaded.value = { collection: target, saved: target.requests[target.requests.length - 1] }
  persistCollections()
  selectedCollection.value = target
  showSaveModal.value = false
}

/** Keeps its place in the collection it came from. */
function updateSaved() {
  if (!loaded.value) return
  Object.assign(loaded.value.saved, snapshot(loaded.value.saved.id))
  persistCollections()
  showSaveModal.value = false
}

function loadSavedRequest(collection: Collection, saved: SavedRequest) {
  Object.assign(request, completeRequest(saved), { name: undefined })
  loaded.value = { collection, saved }
  response.value = null
  error.value = null
}

function startNew() {
  Object.assign(request, newRequest(), { mode: request.mode })
  loaded.value = null
  response.value = null
  error.value = null
}

function deleteSavedRequest(collection: Collection, index: number) {
  const [gone] = collection.requests.splice(index, 1)
  if (loaded.value?.saved.id === gone.id) loaded.value = null
  persistCollections()
}
</script>

<style scoped>

.response-empty {
  display: flex;
  min-height: 8rem;
  align-items: center;
  gap: 1rem;
  border: 1px dashed rgb(var(--g-300) / 0.8);
  border-radius: 1.25rem;
  padding: 1.25rem;
  background: linear-gradient(120deg, rgb(var(--n-50) / 0.78), rgb(var(--o-50) / 0.58));
}

.response-empty__icon {
  display: grid;
  height: 3.25rem;
  width: 3.25rem;
  flex: none;
  place-items: center;
  border-radius: 1rem;
  color: rgb(var(--g-600));
  background: rgb(var(--card));
  box-shadow: 0 10px 24px rgb(var(--shade) / 0.12);
}

@media (min-width: 640px) {
  .request-composer > .input:not(:first-child) {
    border-color: transparent;
    box-shadow: none;
  }
}
</style>
