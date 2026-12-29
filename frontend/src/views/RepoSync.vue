<template>
  <div class="repo-sync">
    <!-- Page header -->
    <div class="page-hero">
      <div>
        <div class="page-kicker">
          Ship to the pipeline
        </div>
        <h1 class="page-title">Repo Sync</h1>
        <p class="page-says">
          Check everything before a PR, write APIOps definitions into your repo checkout with a reviewable diff,
          and compare against live APIM — read-only. Commit from Settings → Git; the studio never pushes and never writes to Azure.
        </p>
      </div>
      <div class="flex flex-wrap items-center gap-2">
        <span v-if="workspace?.loaded" class="inline-flex items-center gap-2 rounded-full border border-emerald-200 bg-emerald-50 px-3 py-1.5 text-xs font-bold text-emerald-700">
          <span class="h-1.5 w-1.5 rounded-full bg-emerald-500"></span> {{ workspace.name }}
        </span>
        <span v-if="workspace?.environment" class="rounded-full border border-blue-100 bg-blue-50 px-3 py-1.5 text-xs font-bold text-blue-700">env: {{ workspace.environment }}</span>
        <span class="rounded-full border border-slate-200 bg-white px-3 py-1.5 text-xs font-bold text-slate-600">APIOps publisher v4.10.2</span>
      </div>
    </div>

    <div v-if="loadingWorkspace" class="card text-sm text-slate-500">Loading workspace…</div>

    <!-- Empty state -->
    <div v-else-if="!workspace?.loaded" class="card flex flex-col items-center gap-4 py-14 text-center">
      <PorterMark class="porter-quiet" />
      <div>
        <h2 class="text-xl font-extrabold text-slate-900">No workspace loaded</h2>
        <p class="mt-1 max-w-md text-sm text-slate-500">Load your APIOps <code class="font-mono">Global/</code> folder in the Local Gateway first — Repo Sync works on whatever is loaded there.</p>
      </div>
      <router-link to="/gateway" class="btn btn-primary gap-2"><ArrowRightIcon class="h-4 w-4" /> Open Local Gateway</router-link>
      <p v-if="workspaceError" class="text-xs text-rose-600">{{ workspaceError }}</p>
    </div>

    <template v-else>
      <!-- Tabs -->
      <div class="stage-tabs mb-6 flex flex-wrap gap-2">
        <button v-for="t in tabs" :key="t.id" @click="tab = t.id"
          class="chip-tab inline-flex items-center gap-2" :class="{ 'chip-tab--on': tab === t.id }">
          <component :is="t.icon" class="h-4 w-4" />
          {{ t.label }}
          <span v-if="t.badge" class="rounded-full px-2 py-0.5 text-[11px]" :class="tab === t.id ? 'bg-black/10' : 'bg-white/20'">{{ t.badge }}</span>
        </button>
      </div>

      <!-- ===================== A) PRE-PR CHECKS ===================== -->
      <RunningJobs :kinds="['export-preview', 'export-write', 'drift']" />

      <div v-show="tab === 'checks'" class="space-y-5">
        <div class="card">
          <div class="mb-4 flex flex-wrap items-center justify-between gap-3">
            <div>
              <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Validation</p>
              <h3 class="mt-0.5 flex items-center gap-2 font-extrabold text-slate-900">
                Pre-PR checks
                <span class="info" title="Validates every policy document in the loaded workspace (global, products, APIs, operations, fragments) with the project as context — unknown fragments, backends and named values are flagged.">i</span>
              </h3>
            </div>
            <button class="btn btn-primary gap-2" :disabled="checking" @click="runChecks">
              <ArrowPathIcon class="h-4 w-4" :class="checking ? 'animate-spin' : ''" />
              {{ checking ? 'Checking…' : 'Run all checks' }}
            </button>
          </div>
          <p v-if="checkError" class="mb-3 rounded-xl border border-rose-200 bg-rose-50 px-3 py-2 text-sm text-rose-700">{{ checkError }}</p>

          <div v-if="validation" class="grid grid-cols-2 gap-3 md:grid-cols-4">
            <div class="stat"><p class="stat-label">Documents</p><p class="stat-value text-slate-900">{{ validation.documents }}</p></div>
            <div class="stat"><p class="stat-label">Invalid</p><p class="stat-value" :class="validation.invalid ? 'text-rose-600' : 'text-emerald-600'">{{ validation.invalid }}</p></div>
            <div class="stat"><p class="stat-label">Errors</p><p class="stat-value" :class="validation.errors ? 'text-rose-600' : 'text-slate-400'">{{ validation.errors }}</p></div>
            <div class="stat"><p class="stat-label">Warnings</p><p class="stat-value" :class="validation.warnings ? 'text-amber-500' : 'text-slate-400'">{{ validation.warnings }}</p></div>
          </div>
          <p v-else-if="!checking" class="text-sm text-slate-500">Run the checks to validate every document and compute local coverage.</p>

          <template v-if="validation">
            <div v-if="issueDocs.length" class="mt-5">
              <div class="mb-2 flex items-center justify-between">
                <p class="text-xs font-extrabold uppercase tracking-wider text-slate-500">
                  Documents with issues ({{ issueDocs.length }})
                  <span class="info" title="Errors (red) and warnings (amber) per document, worst first. Click a bar to see the issues.">i</span>
                </p>
                <div class="flex items-center gap-3 text-xs text-slate-500">
                  <span class="flex items-center gap-1"><span class="h-2.5 w-2.5 rounded-sm bg-rose-500"></span>errors</span>
                  <span class="flex items-center gap-1"><span class="h-2.5 w-2.5 rounded-sm bg-amber-400"></span>warnings</span>
                </div>
              </div>
              <div ref="validationChartEl" class="w-full"></div>

              <div v-if="expandedDocItem" class="mt-3 rounded-xl border border-slate-200 bg-white">
                <div class="flex items-center justify-between border-b border-slate-100 px-4 py-2">
                  <p class="font-mono text-sm font-bold text-slate-800">{{ expandedDocItem.where }}</p>
                  <button class="text-slate-400 hover:text-slate-700" @click="expandedDoc = null"><XMarkIcon class="h-4 w-4" /></button>
                </div>
                <table class="w-full text-sm">
                  <tbody>
                    <tr v-for="(issue, i) in expandedIssues" :key="i" class="border-b border-slate-50 last:border-0">
                      <td class="w-8 px-3 py-1.5">
                        <XCircleIcon v-if="issue.severity === 'error'" class="h-4 w-4 text-rose-500" />
                        <ExclamationTriangleIcon v-else class="h-4 w-4 text-amber-500" />
                      </td>
                      <td class="w-20 px-2 py-1.5 font-mono text-xs text-slate-500">L{{ issue.line }}:{{ issue.column }}</td>
                      <td class="px-2 py-1.5 text-slate-700">{{ issue.message }}</td>
                    </tr>
                  </tbody>
                </table>
              </div>
            </div>
            <div v-else class="mt-5 flex items-center gap-2 rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm font-semibold text-emerald-700">
              <CheckCircleIcon class="h-5 w-5" /> All {{ validation.documents }} documents are valid with no warnings.
            </div>
          </template>
        </div>

        <!-- Coverage -->
        <div v-if="coverage" class="card">
          <div class="mb-4">
            <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Local fidelity</p>
            <h3 class="mt-0.5 flex items-center gap-2 font-extrabold text-slate-900">
              Policy coverage
              <span class="info" title="How many policy uses in the workspace the local gateway can actually run. Native = same as APIM; Local state = real but per-machine counters/cache; Emulated = approximated; Trace only = logged but not sent; Not emulated = skipped locally.">i</span>
            </h3>
          </div>
          <div class="grid grid-cols-1 gap-6 lg:grid-cols-[16rem_minmax(0,1fr)]">
            <div class="flex flex-col items-center">
              <div ref="ringEl"></div>
              <p class="mt-2 text-center text-sm font-bold text-slate-700">{{ coverage.runnableUses }} of {{ coverage.totalUses }} policy uses run locally</p>
              <div class="mt-3 w-full space-y-1">
                <div v-for="lvl in levelsPresent" :key="lvl.level" class="flex items-center justify-between text-xs" :title="supportMeta[lvl.level].explain">
                  <span class="flex items-center gap-1.5"><span class="h-2.5 w-2.5 rounded-sm" :style="{ background: supportColor(lvl.level) }"></span>{{ supportMeta[lvl.level].label }}</span>
                  <span class="font-mono font-bold text-slate-600">{{ lvl.uses }}</span>
                </div>
              </div>
            </div>
            <div class="min-w-0">
              <p class="mb-2 text-xs font-extrabold uppercase tracking-wider text-slate-500">
                Policies by uses
                <span class="info" title="Bar length = number of times the policy appears. Hover a bar for the support note and how many documents use it.">i</span>
              </p>
              <div ref="coverageChartEl" class="w-full"></div>
            </div>
          </div>

          <div v-if="unsupportedRows.length" class="mt-5 rounded-xl border-2 border-rose-200 bg-rose-50 p-4">
            <p class="mb-2 flex items-center gap-2 text-sm font-extrabold text-rose-700">
              <ExclamationTriangleIcon class="h-5 w-5" />
              {{ unsupportedRows.length }} polic{{ unsupportedRows.length === 1 ? 'y is' : 'ies are' }} not run locally
              <span class="info border-rose-300 text-rose-600" title="These are skipped locally — exercise them in UAT after the pipeline publishes.">i</span>
            </p>
            <div class="grid grid-cols-1 gap-2 md:grid-cols-2">
              <div v-for="row in unsupportedRows" :key="row.policy" class="rounded-lg border border-rose-200 bg-white px-3 py-2">
                <div class="flex items-center justify-between">
                  <span class="font-mono text-sm font-bold text-rose-700">&lt;{{ row.policy }}&gt;</span>
                  <span class="text-xs text-slate-500">{{ row.uses }} use{{ row.uses === 1 ? '' : 's' }} · {{ row.documents }} doc{{ row.documents === 1 ? '' : 's' }}</span>
                </div>
                <p v-if="row.note" class="mt-0.5 text-xs text-slate-600">{{ row.note }}</p>
                <p class="mt-1 truncate font-mono text-[11px] text-slate-400" :title="row.where.join('\n')">{{ row.where.slice(0, 3).join(', ') }}{{ row.where.length > 3 ? ` +${row.where.length - 3}` : '' }}</p>
              </div>
            </div>
          </div>
        </div>
      </div>

      <!-- ===================== B) WRITE TO REPO ===================== -->
      <div v-show="tab === 'write'" class="space-y-5">
        <div class="card">
          <div class="mb-4">
            <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Export</p>
            <h3 class="mt-0.5 flex items-center gap-2 font-extrabold text-slate-900">
              Write to repo
              <span class="info" title="Writes the workspace as APIOps extractor-layout files into a folder of your git checkout. You review with git diff, commit and push yourself — the GitHub Actions APIOps publisher takes it from there.">i</span>
            </h3>
          </div>
          <div class="flex flex-col gap-3 lg:flex-row lg:items-end">
            <label class="flex-1">
              <span class="mb-1 block text-xs font-bold text-slate-600">Target folder (APIOps <code>Global/</code> in your checkout)</span>
              <input v-model="target" class="input font-mono" placeholder="C:\Code\contoso-apim\Global" @keyup.enter="preview()" />
            </label>
            <label class="flex h-10 items-center gap-2 text-sm font-semibold text-slate-700">
              <input v-model="detectDeletes" type="checkbox" class="h-4 w-4 rounded border-slate-300" />
              Detect deletions
              <span class="info" title="Also lists files in the target that no longer exist in the workspace. Deletes are only applied if you select them.">i</span>
            </label>
            <button class="btn btn-secondary gap-2" :disabled="!target.trim() || previewing" @click="preview()">
              <EyeIcon class="h-4 w-4" /> {{ previewing ? 'Comparing…' : 'Preview changes' }}
            </button>
            <span v-if="diff && previewedAt && !previewing" class="text-xs text-slate-500">Compared {{ ago(previewedAt) }}</span>
          </div>
          <div class="mt-3 flex flex-wrap gap-x-5 gap-y-1 text-xs text-slate-500">
            <span class="flex items-center gap-1"><span class="info" title="Secret named values are written without a value — the publisher takes them from Pipeline/Global/configuration.<env>.yaml (or Key Vault).">i</span> Secret named values are written without a value</span>
            <span class="flex items-center gap-1"><span class="info" title="If you imported this folder and changed nothing, the preview shows zero changes — output is normalised to the extractor layout.">i</span> Unchanged imports produce zero diff</span>
          </div>

          <p v-if="writeError" class="mt-4 rounded-xl border border-rose-200 bg-rose-50 px-3 py-2 text-sm text-rose-700">{{ writeError }}</p>
          <div v-if="writeSuccess" class="mt-4 flex items-start gap-2 rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm font-semibold text-emerald-800">
            <CheckCircleIcon class="h-5 w-5 flex-none" />
            <span>{{ writeSuccess }}</span>
          </div>
        </div>

        <div v-if="diff" class="card">
          <div class="mb-4 flex flex-wrap items-center justify-between gap-3">
            <div class="flex flex-wrap items-center gap-2">
              <span class="pill border-emerald-200 bg-emerald-50 text-emerald-700">+ {{ diff.added }} added</span>
              <span class="pill border-amber-200 bg-amber-50 text-amber-700">~ {{ diff.modified }} modified</span>
              <span class="pill border-rose-200 bg-rose-50 text-rose-700">− {{ diff.deleted }} deleted</span>
              <span class="pill border-slate-200 bg-slate-50 text-slate-500">= {{ diff.unchanged }} unchanged</span>
              <span v-if="!diff.targetExists" class="pill border-blue-200 bg-blue-50 text-blue-700">folder will be created</span>
            </div>
            <div class="flex flex-wrap items-center gap-3">
              <label class="flex items-center gap-2 text-xs font-semibold text-slate-600">
                <input v-model="showUnchanged" type="checkbox" class="h-4 w-4 rounded border-slate-300" /> Show unchanged
              </label>
              <button class="btn btn-secondary !min-h-8 !px-3 !py-1 text-xs" @click="selectAll(true)">Select all</button>
              <button class="btn btn-secondary !min-h-8 !px-3 !py-1 text-xs" @click="selectAll(false)">None</button>
              <button class="btn btn-primary gap-2" :disabled="!selected.size || writing" @click="writeSelected">
                <ArrowDownTrayIcon class="h-4 w-4" /> {{ writing ? 'Writing…' : `Write selected files (${selected.size})` }}
              </button>
            </div>
          </div>

          <div v-if="!changedCount && !showUnchanged" class="rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm font-semibold text-emerald-700">
            The repo folder already matches the workspace — nothing to write.
          </div>

          <div v-else class="grid grid-cols-1 gap-4 xl:grid-cols-[24rem_minmax(0,1fr)]">
            <!-- File tree -->
            <div class="max-h-[42rem] overflow-y-auto rounded-xl border border-slate-200 bg-white">
              <div v-for="group in groupedChanges" :key="group.key">
                <div class="sticky top-0 z-10 flex items-center justify-between border-b border-slate-100 bg-slate-50 px-3 py-1.5">
                  <span class="flex items-center gap-1.5 text-xs font-extrabold text-slate-600">
                    <FolderIcon class="h-4 w-4 text-blue-400" /> {{ group.key }}{{ group.isRoot ? '' : '/' }}
                  </span>
                  <span class="text-[11px] font-bold text-slate-400">{{ group.items.length }}</span>
                </div>
                <div v-for="c in group.items" :key="c.path"
                  class="flex cursor-pointer items-center gap-2 border-b border-slate-50 px-3 py-1.5 text-xs hover:bg-blue-50"
                  :class="activePath === c.path ? 'bg-blue-50' : ''"
                  @click="activePath = c.path">
                  <input type="checkbox" class="h-3.5 w-3.5 rounded border-slate-300" :disabled="c.status === 'unchanged'"
                    :checked="selected.has(c.path)" @click.stop @change="toggle(c.path)" />
                  <PlusCircleIcon v-if="c.status === 'added'" class="h-4 w-4 flex-none text-emerald-500" />
                  <PencilSquareIcon v-else-if="c.status === 'modified'" class="h-4 w-4 flex-none text-amber-500" />
                  <MinusCircleIcon v-else-if="c.status === 'deleted'" class="h-4 w-4 flex-none text-rose-500" />
                  <CheckIcon v-else class="h-4 w-4 flex-none text-slate-300" />
                  <span class="min-w-0 flex-1 truncate font-mono text-slate-700" :title="c.path">{{ shortPath(c.path) }}</span>
                  <span v-if="c.linesAdded" class="font-mono font-bold text-emerald-600">+{{ c.linesAdded }}</span>
                  <span v-if="c.linesRemoved" class="font-mono font-bold text-rose-600">−{{ c.linesRemoved }}</span>
                </div>
              </div>
            </div>

            <!-- Diff -->
            <div class="min-w-0 rounded-xl border border-slate-200 bg-white">
              <template v-if="activeChange">
                <div class="flex items-center justify-between border-b border-slate-100 px-4 py-2">
                  <p class="truncate font-mono text-sm font-bold text-slate-800" :title="activeChange.path">{{ activeChange.path }}</p>
                  <span class="pill" :class="statusTone(activeChange.status)">{{ activeChange.status }}</span>
                </div>
                <DiffBlock :rows="activeDiff.rows" :truncated="activeDiff.truncated" />
              </template>
              <div v-else class="flex h-64 items-center justify-center text-sm text-slate-400">Select a file to see its diff</div>
            </div>
          </div>
        </div>
      </div>

      <!-- ===================== C) DRIFT ===================== -->
      <div v-show="tab === 'drift'" class="space-y-5">
        <div class="card">
          <div class="mb-3">
            <p class="text-xs font-extrabold uppercase tracking-[0.2em] text-slate-400">Read-only</p>
            <h3 class="mt-0.5 font-extrabold text-slate-900">Drift vs live APIM</h3>
          </div>
          <div class="mb-4 flex items-center gap-2 rounded-xl border border-blue-200 bg-blue-50 px-4 py-2.5 text-sm font-semibold text-blue-800">
            <ShieldCheckIcon class="h-5 w-5 flex-none" />
            Uses your az login, GET requests only — nothing is changed in Azure.
            <span class="info" title="The backend calls the Azure Resource Manager APIs with your az CLI / Visual Studio credential and only issues GET requests.">i</span>
          </div>
          <div class="grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-4">
            <label><span class="mb-1 block text-xs font-bold text-slate-600">Subscription ID</span><input v-model="driftForm.subscriptionId" class="input font-mono" placeholder="00000000-0000-0000-0000-000000000000" /></label>
            <label><span class="mb-1 block text-xs font-bold text-slate-600">Resource group</span><input v-model="driftForm.resourceGroup" class="input font-mono" placeholder="rg-apim-uat" /></label>
            <label><span class="mb-1 block text-xs font-bold text-slate-600">APIM service name</span><input v-model="driftForm.serviceName" class="input font-mono" placeholder="apim-uat" /></label>
            <label>
              <span class="mb-1 flex items-center gap-1 text-xs font-bold text-slate-600">configuration.&lt;env&gt;.yaml <span class="text-slate-400">(optional)</span>
                <span class="info" title="Apply the same per-environment named value / backend overrides the publisher uses, so you compare like with like.">i</span>
              </span>
              <input v-model="driftForm.configurationYamlPath" class="input font-mono" placeholder="C:\Code\contoso-apim\Pipeline\Global\configuration.uat.yaml" />
            </label>
          </div>
          <div class="mt-3 flex justify-end">
            <button class="btn btn-primary gap-2" :disabled="!driftReady || drifting" @click="runDrift()">
              <ArrowsRightLeftIcon class="h-4 w-4" /> {{ drifting ? 'Comparing…' : 'Compare' }}
            </button>
            <span v-if="drift && driftAt && !drifting" class="text-xs text-slate-500">Compared {{ ago(driftAt) }}</span>
          </div>
          <p v-if="driftError" class="mt-3 rounded-xl border border-rose-200 bg-rose-50 px-3 py-2 text-sm text-rose-700">{{ driftError }}</p>
        </div>

        <div v-if="drift" class="card">
          <div class="mb-4 grid grid-cols-2 gap-3 md:grid-cols-4">
            <div class="stat"><p class="stat-label">In sync</p><p class="stat-value text-emerald-600">{{ drift.inSync }}</p></div>
            <div class="stat"><p class="stat-label">Only local</p><p class="stat-value text-blue-600">{{ driftGroups['only-local'].length }}</p></div>
            <div class="stat"><p class="stat-label">Only live</p><p class="stat-value text-violet-600">{{ driftGroups['only-live'].length }}</p></div>
            <div class="stat"><p class="stat-label">Changed</p><p class="stat-value text-amber-500">{{ driftGroups.changed.length }}</p></div>
          </div>
          <p class="mb-4 text-xs text-slate-500">{{ drift.serviceName }} · compared {{ new Date(drift.comparedAt).toLocaleString() }}</p>

          <div v-if="drift.notes.length" class="mb-4 space-y-1 rounded-xl border border-slate-200 bg-slate-50 px-4 py-2">
            <p v-for="(n, i) in drift.notes" :key="i" class="flex items-start gap-2 text-xs text-slate-600"><InformationCircleIcon class="h-4 w-4 flex-none text-slate-400" />{{ n }}</p>
          </div>

          <div v-if="!drift.items.length" class="rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm font-semibold text-emerald-700">No drift — live APIM matches the workspace.</div>

          <div class="space-y-5">
            <div v-for="g in driftGroupMeta" v-show="driftGroups[g.status].length" :key="g.status">
              <p class="mb-2 flex items-center gap-2 text-sm font-extrabold" :class="g.text">
                <span class="h-2.5 w-2.5 rounded-full" :class="g.dot"></span>
                {{ g.title }} ({{ driftGroups[g.status].length }})
                <span class="info" :title="g.explain">i</span>
              </p>
              <div class="overflow-hidden rounded-xl border border-slate-200">
                <div v-for="item in driftGroups[g.status]" :key="itemKey(item)" class="border-b border-slate-100 last:border-0">
                  <div class="flex items-center gap-3 px-3 py-2 text-sm" :class="canExpand(item) ? 'cursor-pointer hover:bg-slate-50' : ''" @click="canExpand(item) && toggleDrift(item)">
                    <ChevronRightIcon v-if="canExpand(item)" class="h-4 w-4 flex-none text-slate-400 transition" :class="expandedDrift.has(itemKey(item)) ? 'rotate-90' : ''" />
                    <span v-else class="w-4"></span>
                    <span class="rounded-md bg-slate-100 px-2 py-0.5 text-xs font-bold uppercase text-slate-500">{{ item.kind }}</span>
                    <span class="min-w-0 flex-1 truncate font-mono text-slate-800">{{ item.name }}</span>
                    <span v-for="f in item.fields" :key="f" class="rounded-md border border-amber-200 bg-amber-50 px-1.5 py-0.5 text-[11px] font-semibold text-amber-700">{{ f }}</span>
                  </div>
                  <div v-if="expandedDrift.has(itemKey(item))" class="border-t border-slate-100 bg-white">
                    <div class="flex justify-between bg-slate-50 px-4 py-1 text-xs font-bold uppercase text-slate-500"><span class="text-rose-600">− live APIM</span><span class="text-emerald-600">+ local workspace</span></div>
                    <DiffBlock :rows="driftDiff(item).rows" :truncated="driftDiff(item).truncated" />
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>
      </div>
    </template>
  </div>
</template>

<script setup lang="ts">
import PorterMark from '@/components/PorterMark.vue'
import { computed, defineComponent, h, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch, type PropType } from 'vue'
import * as d3 from 'd3'
import { useRoute, useRouter } from 'vue-router'
import RunningJobs from '@/components/RunningJobs.vue'
import { ago, usePageJobs, wasStopped } from '@/services/jobs'
import {
  ArrowDownTrayIcon, ArrowPathIcon, ArrowRightIcon, ArrowsRightLeftIcon, CheckCircleIcon, CheckIcon, ChevronRightIcon,
  ClipboardDocumentCheckIcon, CloudIcon, ExclamationTriangleIcon, EyeIcon, FolderIcon, InformationCircleIcon,
  MinusCircleIcon, PencilSquareIcon, PlusCircleIcon, ShieldCheckIcon, XCircleIcon, XMarkIcon
} from '@heroicons/vue/24/outline'
import {
  gatewayApi, supportMeta,
  type CoverageResult, type CoverageRow, type DriftItem, type DriftReport, type ExportDiff, type FileChange,
  type SupportLevel, type ValidateAllResult, type ValidationIssue, type Workspace
} from '../services/gateway'

// ---------------------------------------------------------------- line diff
interface DiffRow { type: 'same' | 'add' | 'del'; a: number | null; b: number | null; text: string }
interface DiffResult { rows: DiffRow[]; truncated: boolean }
const MAX_LINES = 2000

function splitLines(s: string | null): string[] {
  if (s == null || s === '') return []
  return s.replace(/\r\n/g, '\n').replace(/\n$/, '').split('\n')
}

/** Small LCS line diff. Common prefix/suffix are trimmed first so typical edits stay cheap. */
function lineDiff(before: string | null, after: string | null): DiffResult {
  let a = splitLines(before)
  let b = splitLines(after)
  let truncated = false
  if (a.length > MAX_LINES) { a = a.slice(0, MAX_LINES); truncated = true }
  if (b.length > MAX_LINES) { b = b.slice(0, MAX_LINES); truncated = true }

  const rows: DiffRow[] = []
  let pre = 0
  while (pre < a.length && pre < b.length && a[pre] === b[pre]) { rows.push({ type: 'same', a: pre + 1, b: pre + 1, text: a[pre] }); pre++ }
  let suf = 0
  while (suf < a.length - pre && suf < b.length - pre && a[a.length - 1 - suf] === b[b.length - 1 - suf]) suf++

  const A = a.slice(pre, a.length - suf)
  const B = b.slice(pre, b.length - suf)
  const n = A.length, m = B.length
  const w = m + 1
  const dp = new Uint16Array((n + 1) * w)
  for (let i = n - 1; i >= 0; i--) {
    for (let j = m - 1; j >= 0; j--) {
      dp[i * w + j] = A[i] === B[j] ? dp[(i + 1) * w + j + 1] + 1 : Math.max(dp[(i + 1) * w + j], dp[i * w + j + 1])
    }
  }
  let i = 0, j = 0
  while (i < n || j < m) {
    if (i < n && j < m && A[i] === B[j]) { rows.push({ type: 'same', a: pre + i + 1, b: pre + j + 1, text: A[i] }); i++; j++ }
    else if (j < m && (i >= n || dp[i * w + j + 1] >= dp[(i + 1) * w + j])) { rows.push({ type: 'add', a: null, b: pre + j + 1, text: B[j] }); j++ }
    else { rows.push({ type: 'del', a: pre + i + 1, b: null, text: A[i] }); i++ }
  }
  for (let k = 0; k < suf; k++) {
    const ai = a.length - suf + k, bi = b.length - suf + k
    rows.push({ type: 'same', a: ai + 1, b: bi + 1, text: a[ai] })
  }
  return { rows: collapse(rows), truncated }
}

/** Collapse long runs of unchanged lines (keep 3 lines of context). */
function collapse(rows: DiffRow[]): DiffRow[] {
  if (!rows.some(r => r.type !== 'same')) return rows
  const keep = new Array(rows.length).fill(false)
  rows.forEach((r, idx) => {
    if (r.type !== 'same') for (let k = Math.max(0, idx - 3); k <= Math.min(rows.length - 1, idx + 3); k++) keep[k] = true
  })
  const out: DiffRow[] = []
  let skipped = 0
  rows.forEach((r, idx) => {
    if (keep[idx]) {
      if (skipped) { out.push({ type: 'same', a: null, b: null, text: `⋯ ${skipped} unchanged line${skipped === 1 ? '' : 's'}` }); skipped = 0 }
      out.push(r)
    } else skipped++
  })
  if (skipped) out.push({ type: 'same', a: null, b: null, text: `⋯ ${skipped} unchanged line${skipped === 1 ? '' : 's'}` })
  return out
}

const DiffBlock = defineComponent({
  name: 'DiffBlock',
  props: { rows: { type: Array as PropType<DiffRow[]>, required: true }, truncated: { type: Boolean, default: false } },
  setup(props) {
    return () => h('div', { class: 'max-h-[38rem] overflow-auto font-mono text-[12px] leading-5' }, [
      props.truncated ? h('div', { class: 'bg-amber-50 px-3 py-1 text-[11px] font-sans font-semibold text-amber-700' }, `Diff limited to the first ${MAX_LINES} lines of each side.`) : null,
      props.rows.length === 0 ? h('div', { class: 'px-3 py-4 font-sans text-sm text-slate-400' }, 'Empty file') : null,
      h('table', { class: 'w-full border-collapse' }, [
        h('tbody', props.rows.map((r, idx) => {
          const tone = r.type === 'add' ? 'bg-emerald-50' : r.type === 'del' ? 'bg-rose-50' : (r.a == null && r.b == null ? 'bg-slate-50 text-slate-400' : '')
          const sign = r.type === 'add' ? '+' : r.type === 'del' ? '−' : ' '
          return h('tr', { key: idx, class: tone }, [
            h('td', { class: 'w-10 select-none border-r border-slate-100 px-2 text-right text-slate-400' }, r.a ?? ''),
            h('td', { class: 'w-10 select-none border-r border-slate-100 px-2 text-right text-slate-400' }, r.b ?? ''),
            h('td', { class: 'w-5 select-none px-1 text-center ' + (r.type === 'add' ? 'text-emerald-600' : r.type === 'del' ? 'text-rose-600' : 'text-slate-400') }, sign),
            h('td', { class: 'whitespace-pre px-2 ' + (r.type === 'add' ? 'text-emerald-900' : r.type === 'del' ? 'text-rose-900' : 'text-slate-700') }, r.text)
          ])
        }))
      ])
    ])
  }
})

// ---------------------------------------------------------------- shared
function errMsg(e: unknown): string {
  const err = e as { response?: { data?: { error?: string } | string }; message?: string }
  const data = err?.response?.data
  if (data && typeof data === 'object' && data.error) return data.error
  if (typeof data === 'string' && data) return data
  return err?.message ?? 'Request failed'
}

const workspace = ref<Workspace | null>(null)
const loadingWorkspace = ref(true)
const workspaceError = ref('')
type TabId = 'checks' | 'write' | 'drift'
const route = useRoute()
const router = useRouter()
const tab = computed<TabId>({
  get: () => (route.query.tab === 'write' || route.query.tab === 'drift' ? route.query.tab : 'checks'),
  set: id => { router.replace({ query: { ...route.query, tab: id === 'checks' ? undefined : id } }) }
})

const tabs = computed(() => [
  { id: 'checks' as TabId, label: 'Pre-PR checks', icon: ClipboardDocumentCheckIcon, badge: validation.value ? `${validation.value.errors}E · ${validation.value.warnings}W` : '' },
  { id: 'write' as TabId, label: 'Write to repo', icon: ArrowDownTrayIcon, badge: diff.value ? String(changedCount.value) : '' },
  { id: 'drift' as TabId, label: 'Drift vs live APIM', icon: CloudIcon, badge: drift.value ? String(drift.value.items.length) : '' }
])

// ---------------------------------------------------------------- A) checks
const validation = ref<ValidateAllResult | null>(null)
const coverage = ref<CoverageResult | null>(null)
const checking = ref(false)
const checkError = ref('')
const expandedDoc = ref<string | null>(null)
const validationChartEl = ref<HTMLDivElement | null>(null)
const ringEl = ref<HTMLDivElement | null>(null)
const coverageChartEl = ref<HTMLDivElement | null>(null)

const SUPPORT_COLORS: Record<SupportLevel, string> = {
  Native: 'rgb(var(--e-600))', LocalState: 'rgb(var(--i-500))', Emulated: 'rgb(var(--a-500))', TraceOnly: 'rgb(var(--v-400))', Structural: 'rgb(var(--n-400))', Unsupported: 'rgb(var(--r-400))', Unknown: 'rgb(var(--r-400))'
}
const supportColor = (s: SupportLevel) => SUPPORT_COLORS[s] ?? 'rgb(var(--r-400))'
const LEVEL_ORDER: SupportLevel[] = ['Native', 'LocalState', 'Emulated', 'TraceOnly', 'Structural', 'Unsupported', 'Unknown']

const issueDocs = computed(() => (validation.value?.results ?? [])
  .filter(r => r.errors.length + r.warnings.length > 0)
  .sort((x, y) => y.errors.length - x.errors.length || y.warnings.length - x.warnings.length || x.where.localeCompare(y.where)))

const expandedDocItem = computed(() => issueDocs.value.find(d => d.where === expandedDoc.value) ?? null)
const expandedIssues = computed<ValidationIssue[]>(() => {
  const d = expandedDocItem.value
  if (!d) return []
  return [...d.errors.map(e => ({ ...e, severity: 'error' as const })), ...d.warnings.map(w => ({ ...w, severity: 'warning' as const }))]
    .sort((x, y) => x.line - y.line || x.column - y.column)
})

const levelsPresent = computed(() => {
  const m = new Map<SupportLevel, number>()
  for (const p of coverage.value?.policies ?? []) m.set(p.support, (m.get(p.support) ?? 0) + p.uses)
  return LEVEL_ORDER.filter(l => m.has(l)).map(level => ({ level, uses: m.get(level) ?? 0 }))
})

const unsupportedRows = computed<CoverageRow[]>(() => {
  const c = coverage.value
  if (!c) return []
  const names = new Set(c.unsupported)
  return c.policies.filter(p => names.has(p.policy) || p.support === 'Unsupported' || p.support === 'Unknown').sort((x, y) => y.uses - x.uses)
})

async function runChecks() {
  checking.value = true
  checkError.value = ''
  try {
    const [v, c] = await Promise.all([gatewayApi.validateAll(), gatewayApi.coverage()])
    validation.value = v
    coverage.value = c
    expandedDoc.value = null
  } catch (e) {
    checkError.value = errMsg(e)
  } finally {
    checking.value = false
  }
  await nextTick()
  drawAll()
}

function truncate(s: string, n: number) { return s.length > n ? '…' + s.slice(s.length - n + 1) : s }

function drawValidation() {
  const el = validationChartEl.value
  if (!el) return
  d3.select(el).selectAll('*').remove()
  const data = issueDocs.value
  if (!data.length) return
  const width = Math.max(320, el.clientWidth || 720)
  const rowH = 24
  const labelW = Math.min(340, Math.floor(width * 0.42))
  const countW = 56
  const height = data.length * rowH + 22
  const max = d3.max(data, d => d.errors.length + d.warnings.length) ?? 1
  const x = d3.scaleLinear().domain([0, max]).range([0, width - labelW - countW]).nice()

  const svg = d3.select(el).append('svg').attr('width', width).attr('height', height)
  svg.append('g').attr('transform', `translate(${labelW},${data.length * rowH})`)
    .call(d3.axisBottom(x).ticks(Math.min(max, 6)).tickFormat(d3.format('d')))
    .call(g => g.selectAll('text').attr('fill', 'rgb(var(--n-500))').style('font-size', '10px'))
    .call(g => g.selectAll('line,path').attr('stroke', 'rgb(var(--n-100))'))

  const row = svg.selectAll('g.row').data(data).enter().append('g')
    .attr('class', 'row').attr('transform', (_d, i) => `translate(0,${i * rowH})`).style('cursor', 'pointer')
    .on('click', (_e, d) => { expandedDoc.value = expandedDoc.value === d.where ? null : d.where; nextTick(drawValidation) })

  row.append('rect').attr('x', 0).attr('y', 1).attr('width', width).attr('height', rowH - 2).attr('rx', 6)
    .attr('fill', d => d.where === expandedDoc.value ? 'rgb(var(--n-50))' : 'transparent')
  row.append('text').attr('x', labelW - 8).attr('y', rowH / 2).attr('dy', '0.35em').attr('text-anchor', 'end')
    .attr('fill', d => d.errors.length ? 'rgb(var(--r-700))' : 'rgb(var(--n-800))').style('font', '11px ui-monospace, monospace')
    .text(d => truncate(d.where, Math.floor(labelW / 6.6)))
  row.append('rect').attr('x', labelW).attr('y', 5).attr('height', rowH - 10).attr('rx', 3)
    .attr('width', d => x(d.errors.length)).attr('fill', 'rgb(var(--r-400))')
  row.append('rect').attr('x', d => labelW + x(d.errors.length)).attr('y', 5).attr('height', rowH - 10).attr('rx', 3)
    .attr('width', d => x(d.warnings.length)).attr('fill', 'rgb(var(--a-500))')
  row.append('text').attr('x', d => labelW + x(d.errors.length + d.warnings.length) + 6).attr('y', rowH / 2).attr('dy', '0.35em')
    .style('font', 'bold 11px ui-sans-serif, system-ui').attr('fill', 'rgb(var(--n-700))')
    .text(d => `${d.errors.length ? d.errors.length + 'E ' : ''}${d.warnings.length ? d.warnings.length + 'W' : ''}`)
  row.append('title').text(d => `${d.where}\n${d.errors.length} error(s), ${d.warnings.length} warning(s)\n${[...d.errors, ...d.warnings].slice(0, 4).map(i => `L${i.line}: ${i.message}`).join('\n')}`)
}

function drawRing() {
  const el = ringEl.value
  const c = coverage.value
  if (!el || !c) return
  d3.select(el).selectAll('*').remove()
  const size = 200, r = size / 2
  const svg = d3.select(el).append('svg').attr('width', size).attr('height', size)
  const g = svg.append('g').attr('transform', `translate(${r},${r})`)
  const data = levelsPresent.value.length ? levelsPresent.value : [{ level: 'Native' as SupportLevel, uses: 0 }]
  const pie = d3.pie<{ level: SupportLevel; uses: number }>().value(d => d.uses).sort(null).padAngle(0.015)
  const arc = d3.arc<d3.PieArcDatum<{ level: SupportLevel; uses: number }>>().innerRadius(r - 30).outerRadius(r - 4).cornerRadius(3)
  g.append('circle').attr('r', r - 17).attr('fill', 'none').attr('stroke', 'rgb(var(--n-50))').attr('stroke-width', 26)
  g.selectAll('path').data(pie(data)).enter().append('path')
    .attr('d', arc).attr('fill', d => supportColor(d.data.level))
    .append('title').text(d => `${supportMeta[d.data.level].label}: ${d.data.uses} uses\n${supportMeta[d.data.level].explain}`)
  const pct = c.totalUses ? Math.round((c.runnableUses / c.totalUses) * 100) : 100
  g.append('text').attr('text-anchor', 'middle').attr('dy', '-0.1em').style('font', '800 34px ui-sans-serif, system-ui').attr('fill', 'rgb(var(--n-900))').text(`${pct}%`)
  g.append('text').attr('text-anchor', 'middle').attr('dy', '1.6em').style('font', '600 11px ui-sans-serif, system-ui').attr('fill', 'rgb(var(--n-600))').text(`${c.runnableUses} / ${c.totalUses} uses`)
}

function drawCoverage() {
  const el = coverageChartEl.value
  const c = coverage.value
  if (!el || !c) return
  d3.select(el).selectAll('*').remove()
  const data = [...c.policies].sort((x, y) => y.uses - x.uses || x.policy.localeCompare(y.policy))
  if (!data.length) return
  const width = Math.max(320, el.clientWidth || 640)
  const rowH = 20, labelW = 170, countW = 120
  const height = data.length * rowH + 4
  const x = d3.scaleLinear().domain([0, d3.max(data, d => d.uses) ?? 1]).range([0, width - labelW - countW])
  const svg = d3.select(el).append('svg').attr('width', width).attr('height', height)
  const row = svg.selectAll('g.row').data(data).enter().append('g').attr('class', 'row').attr('transform', (_d, i) => `translate(0,${i * rowH})`)
  row.append('text').attr('x', labelW - 8).attr('y', rowH / 2).attr('dy', '0.35em').attr('text-anchor', 'end')
    .style('font', '11px ui-monospace, monospace').attr('fill', d => d.support === 'Unsupported' || d.support === 'Unknown' ? 'rgb(var(--r-600))' : 'rgb(var(--n-800))')
    .text(d => d.policy.length > 24 ? d.policy.slice(0, 23) + '…' : d.policy)
  row.append('rect').attr('x', labelW).attr('y', 3).attr('height', rowH - 6).attr('rx', 3)
    .attr('width', d => Math.max(2, x(d.uses))).attr('fill', d => supportColor(d.support))
  row.append('text').attr('x', d => labelW + Math.max(2, x(d.uses)) + 6).attr('y', rowH / 2).attr('dy', '0.35em')
    .style('font', '600 10.5px ui-sans-serif, system-ui').attr('fill', 'rgb(var(--n-600))')
    .text(d => `${d.uses} · ${supportMeta[d.support]?.label ?? d.support}`)
  row.append('rect').attr('x', 0).attr('y', 0).attr('width', width).attr('height', rowH).attr('fill', 'transparent')
    .append('title').text(d => `<${d.policy}> — ${supportMeta[d.support]?.label ?? d.support}\n${d.note || supportMeta[d.support]?.explain || ''}\n${d.uses} use(s), used in ${d.documents} document${d.documents === 1 ? '' : 's'}`)
}

function drawAll() {
  if (tab.value !== 'checks') return
  drawValidation(); drawRing(); drawCoverage()
}

// ---------------------------------------------------------------- B) write
const target = ref(localStorage.getItem('repo-target') ?? '')
const detectDeletes = ref(false)
const diff = ref<ExportDiff | null>(null)
const previewing = ref(false)
const writing = ref(false)
const writeError = ref('')
const writeSuccess = ref('')
const showUnchanged = ref(false)
const selected = ref(new Set<string>())
const activePath = ref<string | null>(null)

watch(target, v => localStorage.setItem('repo-target', v))

const FOLDER_ORDER = ['apis', 'named values', 'policy fragments', 'products', 'backends', 'version sets', 'tags', 'groups', 'loggers', 'diagnostics', 'gateways', 'subscriptions']

const changedCount = computed(() => (diff.value?.changes ?? []).filter(c => c.status !== 'unchanged').length)
const visibleChanges = computed(() => (diff.value?.changes ?? []).filter(c => showUnchanged.value || c.status !== 'unchanged'))

function segments(p: string) { return p.split(/[\\/]+/).filter(Boolean) }

const groupedChanges = computed(() => {
  const groups = new Map<string, { key: string; isRoot: boolean; items: FileChange[] }>()
  for (const c of visibleChanges.value) {
    const segs = segments(c.path)
    const isRoot = segs.length <= 1
    const key = isRoot ? (segs[0] ?? c.path) : segs[0]
    if (!groups.has(key)) groups.set(key, { key, isRoot, items: [] })
    groups.get(key)!.items.push(c)
  }
  const rank = (k: string) => { const i = FOLDER_ORDER.indexOf(k.toLowerCase()); return i < 0 ? FOLDER_ORDER.length : i }
  const statusRank: Record<FileChange['status'], number> = { deleted: 0, modified: 1, added: 2, unchanged: 3 }
  return [...groups.values()]
    .sort((x, y) => Number(x.isRoot) - Number(y.isRoot) || rank(x.key) - rank(y.key) || x.key.localeCompare(y.key))
    .map(g => ({ ...g, items: g.items.sort((x, y) => statusRank[x.status] - statusRank[y.status] || x.path.localeCompare(y.path)) }))
})

function shortPath(p: string) { const s = segments(p); return s.length > 1 ? s.slice(1).join('/') : p }

const activeChange = computed(() => diff.value?.changes.find(c => c.path === activePath.value) ?? null)
const activeDiff = computed<DiffResult>(() => {
  const c = activeChange.value
  if (!c) return { rows: [], truncated: false }
  return lineDiff(c.before, c.after)
})

function statusTone(s: FileChange['status']) {
  return { added: 'border-emerald-200 bg-emerald-50 text-emerald-700', modified: 'border-amber-200 bg-amber-50 text-amber-700', deleted: 'border-rose-200 bg-rose-50 text-rose-700', unchanged: 'border-slate-200 bg-slate-50 text-slate-500' }[s]
}

function toggle(path: string) {
  const s = new Set(selected.value)
  if (s.has(path)) s.delete(path); else s.add(path)
  selected.value = s
}
function selectAll(on: boolean) {
  selected.value = on ? new Set((diff.value?.changes ?? []).filter(c => c.status !== 'unchanged').map(c => c.path)) : new Set()
}

const previewedAt = ref('')
let previews = 0

async function preview(keepBanner = false, earlier?: { answer: Promise<ExportDiff>; at: string | null }) {
  const t = target.value.trim()
  if (!t && !earlier) return
  const mine = ++previews
  previewing.value = true
  writeError.value = ''
  if (keepBanner !== true) writeSuccess.value = ''
  try {
    const d = await (earlier?.answer ?? gatewayApi.exportDiff(t, true, detectDeletes.value))
    if (mine !== previews) return
    if (earlier) {
      target.value = d.targetFolder
      if (d.deleted) detectDeletes.value = true
    }
    previewedAt.value = earlier?.at ?? new Date().toISOString()
    diff.value = d
    selected.value = new Set(d.changes.filter(c => c.status !== 'unchanged').map(c => c.path))
    if (!d.changes.some(c => c.path === activePath.value)) {
      activePath.value = d.changes.find(c => c.status === 'modified')?.path ?? d.changes.find(c => c.status !== 'unchanged')?.path ?? null
    }
  } catch (e) {
    if (mine === previews && !wasStopped(e)) writeError.value = errMsg(e)
  } finally {
    if (mine === previews) previewing.value = false
  }
}

async function writeSelected() {
  const t = target.value.trim()
  const paths = [...selected.value]
  if (!t || !paths.length) return
  const deleted = (diff.value?.changes ?? []).filter(c => c.status === 'deleted' && selected.value.has(c.path)).length
  const applyDeletes = detectDeletes.value && deleted > 0
  const msg = `Write ${paths.length} file(s) into\n${t}?` + (applyDeletes ? `\n\n${deleted} file(s) will be DELETED.` : '') + '\n\nNothing is committed — you review and push yourself.'
  if (!confirm(msg)) return
  await finishWrite(() => gatewayApi.exportWrite(t, paths, applyDeletes))
}

async function finishWrite(work: () => Promise<ExportDiff>) {
  writing.value = true
  writeError.value = ''
  writeSuccess.value = ''
  try {
    await work()
    writeSuccess.value = 'Files written. Review with git diff, commit and push — the APIOps pipeline publishes to UAT.'
    await preview(true)
  } catch (e) {
    writeError.value = errMsg(e)
  } finally {
    writing.value = false
  }
}

// ---------------------------------------------------------------- C) drift
type DriftForm = { subscriptionId: string; resourceGroup: string; serviceName: string; configurationYamlPath: string }
function loadDriftForm(): DriftForm {
  const empty: DriftForm = { subscriptionId: '', resourceGroup: '', serviceName: '', configurationYamlPath: '' }
  try { return { ...empty, ...JSON.parse(localStorage.getItem('drift-target') ?? '{}') } } catch { return empty }
}
const driftForm = reactive<DriftForm>(loadDriftForm())
watch(driftForm, v => localStorage.setItem('drift-target', JSON.stringify(v)), { deep: true })
const driftReady = computed(() => !!(driftForm.subscriptionId.trim() && driftForm.resourceGroup.trim() && driftForm.serviceName.trim()))
const drift = ref<DriftReport | null>(null)
const drifting = ref(false)
const driftError = ref('')
const expandedDrift = ref(new Set<string>())

const driftGroupMeta: Array<{ status: DriftItem['status']; title: string; explain: string; text: string; dot: string }> = [
  { status: 'changed', title: 'Changed', explain: 'Exists in both but differs. The next publish overwrites live APIM with the repo version — check the live side is not a hot-fix you need to keep.', text: 'text-amber-700', dot: 'bg-amber-400' },
  { status: 'only-local', title: 'Only local — will be CREATED on next publish', explain: 'In the workspace/repo but not in live APIM. The publisher creates these.', text: 'text-blue-700', dot: 'bg-blue-500' },
  { status: 'only-live', title: 'Only live — exists in APIM but not in the repo', explain: 'The publisher will not delete these unless configured to. Often portal hot-fixes — consider extracting them into the repo.', text: 'text-violet-700', dot: 'bg-violet-500' }
]

const driftGroups = computed<Record<DriftItem['status'], DriftItem[]>>(() => {
  const g: Record<DriftItem['status'], DriftItem[]> = { 'only-local': [], 'only-live': [], changed: [] }
  for (const i of drift.value?.items ?? []) (g[i.status] ?? (g[i.status] = [])).push(i)
  for (const k of Object.keys(g) as DriftItem['status'][]) g[k].sort((x, y) => x.kind.localeCompare(y.kind) || x.name.localeCompare(y.name))
  return g
})

const itemKey = (i: DriftItem) => `${i.status}|${i.kind}|${i.name}`
const canExpand = (i: DriftItem) => i.local != null || i.live != null
function toggleDrift(i: DriftItem) {
  const s = new Set(expandedDrift.value)
  const k = itemKey(i)
  if (s.has(k)) s.delete(k); else s.add(k)
  expandedDrift.value = s
}
const driftDiffCache = new Map<string, DiffResult>()
function driftDiff(i: DriftItem): DiffResult {
  const k = itemKey(i)
  let r = driftDiffCache.get(k)
  if (!r) { r = lineDiff(i.live, i.local); driftDiffCache.set(k, r) }
  return r
}

const driftAt = ref('')
async function runDrift(earlier?: { answer: Promise<DriftReport>; at: string | null }) {
  drifting.value = true
  driftError.value = ''
  try {
    drift.value = await (earlier?.answer ?? gatewayApi.drift({
      subscriptionId: driftForm.subscriptionId.trim(),
      resourceGroup: driftForm.resourceGroup.trim(),
      serviceName: driftForm.serviceName.trim(),
      configurationYamlPath: driftForm.configurationYamlPath.trim() || undefined
    }))
    driftAt.value = earlier?.at ?? new Date().toISOString()
    driftDiffCache.clear()
    expandedDrift.value = new Set()
  } catch (e) {
    if (!wasStopped(e)) driftError.value = errMsg(e)
  } finally {
    drifting.value = false
  }
}

// ---------------------------------------------------------------- work started before this page was left
usePageJobs(['export-preview'], (job, result) => { preview(true, { answer: result<ExportDiff>(), at: job.finishedAt }) }, { keepLast: true })
usePageJobs(['export-write'], (_job, result) => { finishWrite(() => result<ExportDiff>()) })
usePageJobs(['drift'], (job, result) => { runDrift({ answer: result<DriftReport>(), at: job.finishedAt }) }, { keepLast: true })

// ---------------------------------------------------------------- lifecycle
watch(tab, () => nextTick(drawAll))
let resizeTimer: number | undefined
function onResize() { window.clearTimeout(resizeTimer); resizeTimer = window.setTimeout(drawAll, 120) }

onMounted(async () => {
  window.addEventListener('resize', onResize)
  try {
    workspace.value = await gatewayApi.workspace()
    if (!target.value && workspace.value.source) target.value = workspace.value.source
  } catch (e) {
    workspaceError.value = errMsg(e)
  } finally {
    loadingWorkspace.value = false
  }
  if (workspace.value?.loaded) runChecks()
})
onBeforeUnmount(() => { window.removeEventListener('resize', onResize); window.clearTimeout(resizeTimer) })
</script>

<style scoped>
.info {
  @apply inline-flex h-4 w-4 flex-none cursor-help items-center justify-center rounded-full border border-slate-300 bg-white font-serif text-[10px] font-bold italic normal-case tracking-normal text-slate-500;
}
.stat {
  @apply rounded-xl border border-slate-200 bg-white px-4 py-3;
}
.stat-label {
  @apply text-[10px] font-extrabold uppercase tracking-[0.18em] text-slate-400;
}
.stat-value {
  @apply mt-1 text-3xl font-extrabold leading-none;
}
.pill {
  @apply inline-flex items-center rounded-full border px-3 py-1 text-xs font-bold;
}
</style>
