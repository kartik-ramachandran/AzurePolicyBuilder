<template>
  <div class="settings-page">
    <!-- Header -->
    <div class="page-hero">
      <div>
        <div class="page-kicker">
          Workspace
        </div>
        <h1 class="page-title">Settings</h1>
        <p class="page-says">
          Connect the APIOps repos your pipelines publish from, choose the AI behind Porter, and run the studio in Docker on this machine.
        </p>
      </div>
      <div class="segmented">
        <button v-for="t in tabs" :key="t.id" type="button" class="segmented-item" :class="{ 'segmented-item--active': tab === t.id }" @click="tab = t.id">
          <component :is="t.icon" class="h-[18px] w-[18px]" />
          {{ t.label }}
          <span v-if="t.badge" class="segmented-badge" :class="t.badgeTone">{{ t.badge }}</span>
        </button>
      </div>
    </div>

    <RunningJobs :kinds="['git-test', 'git-sync', 'git-checkout', 'git-commit', 'load-gateway', 'docker', 'ai-test']" />

    <transition name="fade">
      <div v-if="banner" class="banner mb-6" :class="banner.ok ? 'banner--ok' : 'banner--err'">
        <component :is="banner.ok ? CheckCircleIcon : ExclamationTriangleIcon" class="h-5 w-5 flex-none" />
        <span class="flex-1">{{ banner.text }}</span>
        <button type="button" class="opacity-60 hover:opacity-100" aria-label="Dismiss" @click="banner = null"><XMarkIcon class="h-4 w-4" /></button>
      </div>
    </transition>

    <!-- ============================== GIT ============================== -->
    <div v-show="tab === 'git'" class="grid items-start gap-6" :class="{ 'xl:grid-cols-[20rem_minmax(0,1fr)]': connections.length }">
      <!-- repo list: only once there is a repo, as the empty card has its own button -->
      <aside v-if="connections.length" class="space-y-3 xl:sticky xl:top-24">
        <p class="section-eyebrow on-stage px-1">Repositories</p>
        <button v-for="c in connections" :key="c.id" type="button" class="repo-tile glow" :class="{ 'repo-tile--active': selectedId === c.id && !editing }" @click="select(c.id)">
          <span class="repo-tile__icon"><CodeBracketSquareIcon class="h-5 w-5" /></span>
          <span class="min-w-0 flex-1 text-left">
            <span class="block truncate font-extrabold text-slate-900">{{ c.name }}</span>
            <span class="mt-0.5 block truncate text-xs text-slate-500">{{ c.repoUrl.replace('https://', '') }}</span>
            <span class="mt-2.5 flex flex-wrap gap-1.5">
              <span class="chip"><ArrowsRightLeftIcon class="h-3 w-3 rotate-90" />{{ c.branch }}</span>
              <span v-if="c.apimFolder" class="chip">{{ c.apimFolder }}/</span>
              <span class="chip" :class="c.hasToken ? 'chip--ok' : 'chip--warn'">
                <LockClosedIcon v-if="c.hasToken" class="h-3 w-3" />{{ c.hasToken ? 'token' : 'no token' }}
              </span>
            </span>
          </span>
        </button>
        <button type="button" class="repo-add" @click="startNew">
          <PlusIcon class="h-5 w-5" />
          <span>Connect a repository</span>
        </button>
      </aside>

      <!-- editor -->
      <section v-if="editing" class="card space-y-7">
        <div class="flex flex-wrap items-start justify-between gap-4">
          <div>
            <p class="section-eyebrow">{{ form.id ? 'Edit connection' : 'New connection' }}</p>
            <h2 class="mt-1 text-2xl font-extrabold text-slate-900">{{ form.id ? form.name : 'Connect a repository' }}</h2>
          </div>
        </div>

        <fieldset class="form-section">
          <legend class="form-legend">Repository</legend>
          <div class="grid gap-5 md:grid-cols-2">
            <label class="field md:col-span-2">
              <span class="field-label">Clone URL <Tip text="The https clone URL without credentials, e.g. https://github.com/contoso/contoso-apim.git" /></span>
              <input v-model.trim="form.repoUrl" class="input font-mono" placeholder="https://github.com/org/repo.git" />
            </label>
            <label class="field">
              <span class="field-label">Display name</span>
              <input v-model.trim="form.name" class="input" placeholder="Defaults to the repo name" />
            </label>
            <label class="field">
              <span class="field-label">Base branch</span>
              <input v-model.trim="form.branch" class="input font-mono" placeholder="main" />
            </label>
            <label class="field md:col-span-2">
              <span class="field-label">Local checkout folder <Tip text="An existing clone of this repo, or an empty folder the studio clones into. Leave blank to clone under the studio's data folder." /></span>
              <input v-model.trim="form.localPath" class="input font-mono" :placeholder="defaultCloneRoot + '\\<name>'" />
            </label>
          </div>
        </fieldset>

        <fieldset class="form-section">
          <legend class="form-legend">APIOps</legend>
          <div class="grid gap-5 md:grid-cols-2">
            <label class="field">
              <span class="field-label">APIOps folder <Tip text="The extractor/publisher folder the pipeline reads, relative to the repo root, e.g. Global." /></span>
              <input v-model.trim="form.apimFolder" class="input font-mono" placeholder="Global" />
            </label>
            <label class="field">
              <span class="field-label">Environment config <Tip text="configuration.<env>.yaml relative to the repo root. Applied when you load this repo into the Local Gateway." /></span>
              <input v-model.trim="form.configFile" class="input font-mono" placeholder="configuration.dev.yaml" />
            </label>
          </div>
        </fieldset>

        <fieldset class="form-section">
          <legend class="form-legend">Commits &amp; access</legend>
          <div class="grid gap-5 md:grid-cols-2">
            <label class="field">
              <span class="field-label">Author name</span>
              <input v-model.trim="form.authorName" class="input" placeholder="Jane Doe" />
            </label>
            <label class="field">
              <span class="field-label">Author email</span>
              <input v-model.trim="form.authorEmail" class="input" type="email" placeholder="jane@company.com" />
            </label>
            <div class="field md:col-span-2">
              <span class="field-label">Personal access token <Tip text="Read access is enough (Contents: read on a fine-grained GitHub token) — the studio never pushes. Encrypted at rest and never sent back to the browser." /></span>
              <div v-if="editingHasToken && !replaceToken" class="token-saved" :class="{ 'token-saved--removing': removeToken }">
                <LockClosedIcon class="h-5 w-5 flex-none" />
                <div class="min-w-0 flex-1">
                  <p class="font-bold">{{ removeToken ? 'Token will be deleted on save' : 'Token saved' }}</p>
                  <p class="text-xs opacity-80">{{ editingTokenSetAt ? 'Set ' + fmtDate(editingTokenSetAt) + ' · ' : '' }}it can't be shown again</p>
                </div>
                <button type="button" class="btn btn-secondary btn-sm" @click="replaceToken = true; removeToken = false">Replace</button>
                <button type="button" class="btn btn-secondary btn-sm" :class="removeToken ? '' : 'text-rose-600'" @click="removeToken = !removeToken">{{ removeToken ? 'Keep' : 'Remove' }}</button>
              </div>
              <input v-else v-model="tokenInput" class="input font-mono" type="password" autocomplete="new-password" placeholder="github_pat_…   (optional for public repos)" />
            </div>
          </div>
        </fieldset>

        <div class="flex flex-wrap items-center justify-between gap-4 border-t border-slate-100 pt-6">
          <button v-if="form.id" type="button" class="btn btn-ghost-danger gap-2" :disabled="busy !== ''" @click="removeConnection">
            <TrashIcon class="h-4 w-4" /> Forget connection
          </button>
          <span v-else></span>
          <div class="flex gap-3">
            <button type="button" class="btn btn-secondary" @click="cancelEdit">Cancel</button>
            <button type="button" class="btn btn-primary min-w-[8rem]" :disabled="busy !== ''" @click="save">{{ busy === 'save' ? 'Saving…' : 'Save connection' }}</button>
          </div>
        </div>
      </section>

      <!-- empty -->
      <section v-else-if="!selected" class="card empty">
        <PorterMark class="porter-quiet" />
        <h2 class="text-xl font-extrabold text-slate-900">No repository connected</h2>
        <p class="max-w-md text-sm text-slate-500">Connect the repo your pipeline publishes from (e.g. <code class="font-mono">contoso-apim</code>). The studio clones, pulls, branches and commits — you push.</p>
        <button type="button" class="btn btn-primary gap-2" @click="startNew"><PlusIcon class="h-4 w-4" /> Connect a repository</button>
      </section>

      <!-- selected repo -->
      <div v-else class="space-y-6">
        <!-- overview -->
        <section class="card">
          <div class="flex flex-wrap items-start justify-between gap-4">
            <div class="min-w-0">
              <p class="section-eyebrow">Repository</p>
              <h2 class="mt-1 truncate text-2xl font-extrabold text-slate-900">{{ selected.name }}</h2>
              <p class="mt-1 flex items-center gap-1.5 truncate text-xs text-slate-500" :title="selected.localPath">
                <FolderIcon class="h-3.5 w-3.5 flex-none" /><span class="truncate font-mono">{{ selected.localPath }}</span>
              </p>
            </div>
            <div class="flex gap-2">
              <button type="button" class="icon-btn" title="Test access with the saved token" :disabled="busy !== ''" @click="testConnection">
                <SignalIcon class="h-[18px] w-[18px]" :class="{ 'animate-pulse': busy === 'test' }" />
              </button>
              <button type="button" class="icon-btn" title="Edit connection" :disabled="busy !== ''" @click="edit(selected)">
                <PencilSquareIcon class="h-[18px] w-[18px]" />
              </button>
            </div>
          </div>

          <div v-if="status?.cloned" class="mt-6 grid gap-4 sm:grid-cols-2 2xl:grid-cols-4">
            <div class="stat">
              <p class="stat-label">Current branch</p>
              <p class="stat-value truncate font-mono text-[15px]">{{ status.currentBranch }}</p>
            </div>
            <div class="stat">
              <p class="stat-label">Sync <Tip :text="`Compared with ${status.upstream ?? 'no upstream'}. Ahead = committed here but not pushed; behind = on the remote but not pulled. Fetch to update.`" /></p>
              <p class="stat-value flex items-baseline gap-4">
                <span class="text-blue-700">↑ {{ status.ahead }}</span>
                <span class="text-orange-600">↓ {{ status.behind }}</span>
              </p>
              <p class="stat-sub truncate">{{ status.upstream ?? 'no upstream yet' }}</p>
            </div>
            <div class="stat">
              <p class="stat-label">Uncommitted</p>
              <p class="stat-value">{{ status.changes.length }}</p>
              <p class="stat-sub">{{ apimChanges.length }} in {{ selected.apimFolder || 'repo' }}/</p>
            </div>
            <div class="stat">
              <p class="stat-label">Last commit</p>
              <p class="mt-1.5 line-clamp-2 text-sm font-semibold leading-snug text-slate-700" :title="status.lastCommit ?? ''">{{ status.lastCommit }}</p>
            </div>
          </div>
          <div v-else-if="status" class="mt-6 rounded-xl border border-dashed border-blue-200 bg-blue-50/50 px-5 py-4 text-sm text-slate-600">
            Not cloned yet. <b>Clone</b> checks out <code class="font-mono">{{ selected.branch }}</code> into the folder above.
          </div>

          <div class="action-bar">
            <div class="action-group">
              <span class="action-group__label">Remote</span>
              <button type="button" class="btn btn-primary gap-2" :disabled="busy !== ''" @click="sync">
                <ArrowDownTrayIcon class="h-4 w-4" /> {{ busy === 'sync' ? 'Working…' : status?.cloned ? 'Pull' : 'Clone' }}
              </button>
              <button v-if="status?.cloned" type="button" class="btn btn-secondary gap-2" :disabled="busy !== ''" @click="fetchRemote">
                <ArrowPathIcon class="h-4 w-4" :class="{ 'animate-spin': busy === 'fetch' }" /> Fetch
              </button>
            </div>
            <div v-if="status?.cloned" class="action-group">
              <span class="action-group__label">Studio</span>
              <button type="button" class="btn btn-secondary gap-2" :disabled="busy !== '' || !status.apimFolderExists" @click="loadIntoGateway">
                <ServerStackIcon class="h-4 w-4" /> {{ busy === 'load' ? 'Loading…' : 'Load into gateway' }}
              </button>
              <button type="button" class="btn btn-secondary gap-2" :disabled="!status.apimFolderExists" @click="writeFromStudio">
                <ArrowsRightLeftIcon class="h-4 w-4" /> Write studio changes
              </button>
            </div>
          </div>
          <p v-if="status?.cloned && !status.apimFolderExists" class="hint hint--warn mt-4"><ExclamationTriangleIcon class="h-4 w-4" /> Folder “{{ selected.apimFolder }}” isn't in the checkout — fix it in Edit.</p>
          <p v-else-if="status?.cloned && selected.configFile && !status.configFileExists" class="hint hint--warn mt-4"><ExclamationTriangleIcon class="h-4 w-4" /> “{{ selected.configFile }}” not found; the gateway loads without an environment config.</p>
        </section>

        <!-- branch -->
        <section v-if="status?.cloned" class="card">
          <div class="mb-5 flex items-center justify-between gap-3">
            <div>
              <p class="section-eyebrow">Branch</p>
              <h3 class="mt-1 flex items-center gap-2 text-lg font-extrabold text-slate-900">
                Work on a branch <Tip text="Create a feature branch, commit here, then push it and open the PR yourself. The pipeline publishes after merge." />
              </h3>
            </div>
          </div>
          <div class="grid gap-5 lg:grid-cols-2">
            <div class="sub-panel">
              <p class="field-label mb-2.5">Switch to an existing branch</p>
              <div class="flex gap-3">
                <select v-model="switchTo" class="input flex-1 font-mono">
                  <option v-for="b in status.localBranches" :key="b" :value="b">{{ b }}</option>
                </select>
                <button type="button" class="btn btn-secondary min-w-[6.5rem]" :disabled="busy !== '' || switchTo === status.currentBranch" @click="checkout(switchTo, false)">Switch</button>
              </div>
            </div>
            <div class="sub-panel">
              <p class="field-label mb-2.5">Create a new branch from <code class="font-mono text-slate-800">{{ status.currentBranch }}</code></p>
              <div class="flex gap-3">
                <input v-model.trim="newBranch" class="input flex-1 font-mono" placeholder="feature/rate-limit-robots" @keydown.enter="newBranch && checkout(newBranch, true)" />
                <button type="button" class="btn btn-secondary min-w-[6.5rem] gap-1.5" :disabled="busy !== '' || !newBranch" @click="checkout(newBranch, true)"><PlusIcon class="h-4 w-4" /> Create</button>
              </div>
            </div>
          </div>
        </section>

        <!-- changes -->
        <section v-if="status?.cloned" class="card">
          <div class="mb-5 flex flex-wrap items-end justify-between gap-4">
            <div>
              <p class="section-eyebrow">Commit</p>
              <h3 class="mt-1 flex items-center gap-2 text-lg font-extrabold text-slate-900">
                Uncommitted changes
                <span class="count-pill">{{ visibleChanges.length }}</span>
                <Tip text="Only ticked files are staged and committed. Files outside the APIOps folder start unticked." />
              </h3>
            </div>
            <label class="toggle">
              <input v-model="showOutside" type="checkbox" class="sr-only peer" />
              <span class="toggle__track"></span>
              <span class="text-sm font-semibold text-slate-600">Show files outside {{ selected.apimFolder || 'the APIOps folder' }}/</span>
            </label>
          </div>

          <div v-if="!visibleChanges.length" class="empty empty--inline">
            <CheckCircleIcon class="h-7 w-7 text-emerald-500" />
            <p class="font-semibold text-slate-700">Working tree is clean.</p>
          </div>

          <template v-else>
            <div class="grid gap-5 lg:grid-cols-[minmax(0,24rem)_minmax(0,1fr)]">
              <div class="file-list">
                <div class="file-list__head">
                  <label class="flex items-center gap-2.5">
                    <input type="checkbox" class="checkbox" :checked="allPicked" :indeterminate.prop="somePicked" @change="toggleAll" />
                    <span>{{ picked.size }} of {{ visibleChanges.length }} selected</span>
                  </label>
                </div>
                <ul class="max-h-[24rem] overflow-y-auto p-1.5">
                  <li v-for="f in visibleChanges" :key="f.path" class="file-row" :class="{ 'file-row--active': activeDiff === f.path }" @click="showDiff(f.path)">
                    <input type="checkbox" class="checkbox" :checked="picked.has(f.path)" @click.stop="togglePick(f.path)" />
                    <span class="status-tag" :class="statusTone(f.status)">{{ statusShort(f.status) }}</span>
                    <span class="min-w-0 flex-1">
                      <span class="block truncate text-[13px] font-semibold text-slate-800">{{ fileName(f.path) }}</span>
                      <span class="block truncate font-mono text-[11px] text-slate-400">{{ fileDir(f.path) }}</span>
                    </span>
                  </li>
                </ul>
              </div>
              <div class="diff-panel">
                <div class="diff-panel__head">
                  <DocumentTextIcon class="h-4 w-4" />
                  <span class="truncate font-mono">{{ activeDiff ?? 'Diff' }}</span>
                </div>
                <pre class="diff-panel__body"><template v-if="diffText"><span v-for="(l, i) in diffLines" :key="i" class="block" :class="diffTone(l)">{{ l || ' ' }}</span></template><span v-else class="flex h-full items-center justify-center font-sans text-sm text-slate-500">Click a file to see its diff</span></pre>
              </div>
            </div>

            <div class="mt-6 border-t border-slate-100 pt-6">
              <label class="field">
                <span class="field-label">Commit message</span>
                <textarea v-model="commitMessage" rows="3" class="input resize-y" placeholder="Add rate limit to Robots API"></textarea>
              </label>
              <div class="mt-4 flex flex-wrap items-center justify-between gap-4">
                <p class="hint">
                  <InformationCircleIcon class="h-4 w-4" />
                  <span v-if="!selected.authorEmail" class="text-amber-700">Set the commit author under Edit first.</span>
                  <span v-else>Nothing is pushed. Afterwards run <code class="code-inline">git push -u origin {{ status.currentBranch }}</code></span>
                </p>
                <button type="button" class="btn btn-primary min-w-[11rem] gap-2" :disabled="busy !== '' || !picked.size || !commitMessage.trim() || !selected.authorEmail" @click="commit">
                  <CheckCircleIcon class="h-4 w-4" /> {{ busy === 'commit' ? 'Committing…' : `Commit ${picked.size} file${picked.size === 1 ? '' : 's'}` }}
                </button>
              </div>
            </div>
          </template>
        </section>

        <details v-if="lastLog" class="card group">
          <summary class="flex cursor-pointer list-none items-center justify-between text-sm font-bold text-slate-700">
            Last git output <ChevronDownIcon class="h-4 w-4 transition group-open:rotate-180" />
          </summary>
          <pre class="terminal mt-4 max-h-64">{{ lastLog }}</pre>
        </details>
      </div>
    </div>

    <!-- ============================== AI ============================== -->
    <AiSettings v-if="tab === 'ai'" />

    <!-- ============================== DOCKER ============================== -->
    <div v-show="tab === 'docker'" class="space-y-6">
      <section v-if="docker?.runningInContainer" class="card empty">
        <span class="empty__icon"><CubeIcon class="h-8 w-8" /></span>
        <p class="max-w-md text-sm text-slate-600">{{ docker.error }}</p>
      </section>

      <template v-else>
        <!-- status strip -->
        <section class="card">
          <div class="flex flex-wrap items-start justify-between gap-4">
            <div>
              <p class="section-eyebrow">Local container</p>
              <h2 class="mt-1 flex items-center gap-2 text-2xl font-extrabold text-slate-900">
                Studio in Docker
                <Tip text="Builds this repo's Dockerfile (UI + API + local gateway in one image) and runs it on this machine's Docker engine. Bound to 127.0.0.1 only; nothing is pushed to a registry or Azure." />
              </h2>
            </div>
            <button type="button" class="icon-btn" title="Refresh" @click="loadDocker"><ArrowPathIcon class="h-[18px] w-[18px]" /></button>
          </div>

          <div v-if="docker && !docker.dockerAvailable" class="hint hint--warn mt-5 rounded-xl border border-amber-200 bg-amber-50 px-4 py-3">
            <ExclamationTriangleIcon class="h-5 w-5" /> {{ docker.error }}
          </div>

          <div v-if="docker" class="mt-6 grid gap-4 sm:grid-cols-2 2xl:grid-cols-4">
            <div class="stat">
              <p class="stat-label">Docker engine</p>
              <p class="stat-value">{{ docker.dockerVersion ?? '—' }}</p>
              <p class="stat-sub">{{ docker.dockerAvailable ? 'connected' : 'not available' }}</p>
            </div>
            <div class="stat">
              <p class="stat-label">Image</p>
              <p class="stat-value">{{ docker.imageExists ? docker.imageSize : 'Not built' }}</p>
              <p class="stat-sub truncate">{{ docker.imageCreated ? 'built ' + fmtDate(docker.imageCreated) : docker.settings.imageName }}</p>
            </div>
            <div class="stat">
              <p class="stat-label">Container</p>
              <p class="stat-value flex items-center gap-2.5 capitalize">
                <span class="status-dot" :class="docker.containerState === 'running' ? 'status-dot--on' : docker.containerExists ? 'status-dot--idle' : ''"></span>
                {{ docker.containerState ?? 'None' }}
              </p>
              <p class="stat-sub truncate">{{ docker.settings.containerName }}</p>
            </div>
            <div class="stat" :class="{ 'stat--link': docker.url }">
              <p class="stat-label">Open</p>
              <a v-if="docker.url" :href="docker.url + '/gateway'" target="_blank" rel="noopener" class="stat-value inline-flex items-center gap-1.5 text-blue-700 hover:underline">
                {{ docker.url.replace('http://', '') }} <ArrowTopRightOnSquareIcon class="h-4 w-4" />
              </a>
              <p v-else class="stat-value text-slate-300">—</p>
              <p class="stat-sub">127.0.0.1 only</p>
            </div>
          </div>
        </section>

        <div v-if="docker?.dockerAvailable" class="grid items-start gap-6 xl:grid-cols-2">
          <!-- image -->
          <section class="card flex h-full flex-col">
            <div class="step-head">
              <span class="step-num">1</span>
              <div>
                <h3 class="text-lg font-extrabold text-slate-900">Build the image</h3>
                <p class="text-sm text-slate-500">Vue UI + .NET API + local gateway, from this repo.</p>
              </div>
            </div>
            <dl class="kv mt-6">
              <dt>Context</dt><dd class="font-mono" :title="docker.contextPath">{{ docker.contextPath }}</dd>
              <dt>Tag</dt><dd class="font-mono">{{ docker.settings.imageName }}</dd>
              <dt>Dockerfile</dt>
              <dd :class="docker.dockerfileFound ? 'text-emerald-700' : 'text-rose-600'">{{ docker.dockerfileFound ? 'Found' : 'Missing' }}</dd>
            </dl>
            <div class="mt-auto flex justify-end pt-6">
              <button type="button" class="btn btn-primary min-w-[10rem] gap-2" :disabled="jobRunning || !docker.dockerfileFound" @click="build">
                <CubeIcon class="h-4 w-4" :class="{ 'animate-pulse': job?.kind === 'build' && jobRunning }" />
                {{ job?.kind === 'build' && jobRunning ? 'Building…' : docker.imageExists ? 'Rebuild image' : 'Build image' }}
              </button>
            </div>
          </section>

          <!-- run -->
          <section class="card flex h-full flex-col">
            <div class="step-head">
              <span class="step-num">2</span>
              <div>
                <h3 class="text-lg font-extrabold text-slate-900">Run the container</h3>
                <p class="text-sm text-slate-500">Recreates the container from the latest image.</p>
              </div>
            </div>

            <div class="mt-6 space-y-3">
              <label class="field max-w-[10rem]">
                <span class="field-label">Host port</span>
                <input v-model.number="runPort" class="input font-mono" type="number" min="1025" max="65535" />
              </label>
              <label class="option-row">
                <input v-model="copyWorkspace" type="checkbox" class="checkbox mt-0.5" />
                <span>
                  <span class="block font-bold text-slate-800">Start with the loaded gateway project</span>
                  <span class="block text-xs text-slate-500">Copies what the Local Gateway has loaded into the container on first start.</span>
                </span>
              </label>
              <label class="option-row" :class="{ 'option-row--disabled': !copyWorkspace, 'option-row--danger': includeOverrides && copyWorkspace }">
                <input v-model="includeOverrides" type="checkbox" class="checkbox mt-0.5" :disabled="!copyWorkspace" />
                <span>
                  <span class="block font-bold text-slate-800">Include local overrides</span>
                  <span class="block text-xs text-slate-500">Secret named values, backend URL overrides and test subscription keys. Off by default.</span>
                </span>
              </label>
            </div>

            <div class="mt-auto flex justify-end pt-6">
              <button type="button" class="btn btn-primary min-w-[10rem] gap-2" :disabled="jobRunning || !docker.imageExists" :title="docker.imageExists ? '' : 'Build the image first'" @click="run">
                <PlayIcon class="h-4 w-4" /> {{ job?.kind === 'run' && jobRunning ? 'Starting…' : docker.containerExists ? 'Recreate & run' : 'Run container' }}
              </button>
            </div>
          </section>
        </div>

        <!-- manage -->
        <section v-if="docker?.dockerAvailable && docker.containerExists" class="card">
          <div class="flex flex-wrap items-center justify-between gap-5">
            <div class="flex flex-wrap gap-3">
              <button v-if="docker.containerState !== 'running'" type="button" class="btn btn-secondary gap-2" :disabled="jobRunning || busy !== ''" @click="dockerAction('start')"><PlayIcon class="h-4 w-4" /> Start</button>
              <button v-else type="button" class="btn btn-secondary gap-2" :disabled="jobRunning || busy !== ''" @click="dockerAction('stop')"><StopIcon class="h-4 w-4" /> Stop</button>
              <button type="button" class="btn btn-secondary gap-2" :disabled="busy !== ''" @click="loadLogs"><DocumentTextIcon class="h-4 w-4" /> View logs</button>
              <button type="button" class="btn btn-secondary gap-2" :disabled="jobRunning || busy !== ''" @click="dockerAction('remove')"><TrashIcon class="h-4 w-4" /> Remove container</button>
            </div>
            <button type="button" class="btn btn-ghost-danger gap-2" :disabled="jobRunning || busy !== ''" title="Removes the container and its data volume (its own SQLite db and workspace)" @click="dockerAction('reset')">
              <ExclamationTriangleIcon class="h-4 w-4" /> Reset container data
            </button>
          </div>
        </section>

        <div v-if="docker?.dockerAvailable" class="note">
          <InformationCircleIcon class="h-5 w-5 flex-none text-blue-500" />
          <div class="space-y-1">
            <p>Inside the container <code class="code-inline">localhost</code> is the container itself — point backend overrides at <code class="code-inline">host.docker.internal</code> to reach APIs on this machine.</p>
            <p><code class="code-inline">az login</code> isn't available inside, so <code class="code-inline">authentication-managed-identity</code> policies fail there.</p>
          </div>
        </div>

        <section v-if="job" class="card">
          <div class="mb-4 flex flex-wrap items-center gap-3">
            <h3 class="text-lg font-extrabold text-slate-900">{{ job.kind === 'build' ? 'Build' : 'Run' }} log</h3>
            <span class="job-pill" :class="`job-pill--${job.status}`">{{ job.status }}{{ job.status === 'running' ? ' · ' + elapsed : '' }}</span>
            <span v-if="job.message" class="text-sm font-semibold text-slate-600">{{ job.message }}</span>
          </div>
          <pre ref="logBox" class="terminal max-h-[28rem]">{{ jobLines.join('\n') }}</pre>
        </section>

        <section v-if="containerLogs" class="card">
          <div class="mb-4 flex items-center justify-between">
            <h3 class="text-lg font-extrabold text-slate-900">Container logs</h3>
            <button type="button" class="icon-btn" title="Close" @click="containerLogs = ''"><XMarkIcon class="h-[18px] w-[18px]" /></button>
          </div>
          <pre class="terminal max-h-[28rem]">{{ containerLogs }}</pre>
        </section>
      </template>
    </div>
  </div>
</template>

<script setup lang="ts">
import PorterMark from '@/components/PorterMark.vue'
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import {
  ArrowDownTrayIcon, ArrowPathIcon, ArrowTopRightOnSquareIcon, ArrowsRightLeftIcon, CheckCircleIcon, ChevronDownIcon, CubeIcon,
  DocumentTextIcon, ExclamationTriangleIcon, FolderIcon, InformationCircleIcon, LockClosedIcon, PencilSquareIcon, PlayIcon, PlusIcon,
  ServerStackIcon, SignalIcon, SparklesIcon, StopIcon, TrashIcon, XMarkIcon, CodeBracketSquareIcon
} from '@heroicons/vue/24/outline'
import { settingsApi, errorText, type DockerJob, type DockerStatus, type GitConnection, type GitOperationResult, type GitStatus } from '@/services/settings'
import { gatewayApi } from '@/services/gateway'
import Tip from '@/components/Tip.vue'
import AiSettings from '@/components/AiSettings.vue'
import RunningJobs from '@/components/RunningJobs.vue'
import { checkJobs, usePageJobs, wasStopped } from '@/services/jobs'
import { activeAi, refreshAi } from '@/services/ai-assistant'

const route = useRoute()
const router = useRouter()

type TabId = 'git' | 'ai' | 'docker'
const tabOf = (q: unknown): TabId => (q === 'docker' || q === 'ai' ? q : 'git')
const tab = ref<TabId>(tabOf(route.query.tab))
watch(tab, t => { if (route.path === '/settings' && route.query.tab !== t) router.replace({ query: { ...route.query, tab: t } }) })
// Links such as Porter's "Set up in Settings" also work while this page is already open
watch(() => route.query.tab, q => { if (route.path === '/settings') tab.value = tabOf(q) })
refreshAi().catch(() => { /* the tab shows the reason */ })

const connections = ref<GitConnection[]>([])
const defaultCloneRoot = ref('')
const selectedId = ref<string | null>(localStorage.getItem('settings-git-selected'))
const status = ref<GitStatus | null>(null)
const busy = ref('')
const banner = ref<{ ok: boolean; text: string } | null>(null)
const lastLog = ref('')

const tabs = computed(() => [
  { id: 'git' as const, label: 'Git repositories', icon: CodeBracketSquareIcon, badge: connections.value.length ? String(connections.value.length) : '', badgeTone: 'segmented-badge--count' },
  { id: 'ai' as const, label: 'AI assistant', icon: SparklesIcon, badge: activeAi.value ? 'on' : '', badgeTone: 'segmented-badge--live' },
  { id: 'docker' as const, label: 'Docker', icon: CubeIcon, badge: docker.value?.containerState === 'running' ? 'running' : '', badgeTone: 'segmented-badge--live' }
])

const selected = computed(() => connections.value.find(c => c.id === selectedId.value) ?? null)

function notify(ok: boolean, text: string) {
  banner.value = { ok, text }
}

async function loadConnections() {
  const res = await settingsApi.connections()
  connections.value = res.connections
  defaultCloneRoot.value = res.defaultCloneRoot
  if (!selected.value && connections.value.length) selectedId.value = connections.value[0].id
}

async function refresh(fetch = false) {
  if (!selectedId.value) { status.value = null; return }
  try {
    status.value = await settingsApi.status(selectedId.value, fetch)
    switchTo.value = status.value.currentBranch ?? ''
    // keep ticks for files that are still changed; tick APIOps-folder files by default
    const still = new Set(status.value.changes.map(c => c.path))
    const next = new Set<string>()
    for (const c of status.value.changes) {
      if (picked.value.has(c.path) || (!pickedTouched.value && c.inApimFolder)) next.add(c.path)
    }
    picked.value = new Set([...next].filter(p => still.has(p)))
    if (activeDiff.value && !still.has(activeDiff.value)) { activeDiff.value = null; diffText.value = '' }
  } catch (e) {
    notify(false, errorText(e))
  }
}

function select(id: string) {
  editing.value = false
  if (selectedId.value !== id) {
    selectedId.value = id
    picked.value = new Set()
    pickedTouched.value = false
    activeDiff.value = null
    diffText.value = ''
    lastLog.value = ''
  }
}
watch(selectedId, id => {
  if (id) localStorage.setItem('settings-git-selected', id)
  status.value = null
  refresh()
})

// ---------------------------------------------------------------- edit
const editing = ref(false)
const form = reactive({ id: '', name: '', repoUrl: '', branch: 'main', localPath: '', apimFolder: '', configFile: '', authorName: '', authorEmail: '' })
const tokenInput = ref('')
const replaceToken = ref(false)
const removeToken = ref(false)
const editingHasToken = ref(false)
const editingTokenSetAt = ref<string | null>(null)

function startNew() {
  Object.assign(form, { id: '', name: '', repoUrl: '', branch: 'main', localPath: '', apimFolder: 'Global', configFile: '', authorName: '', authorEmail: '' })
  resetTokenFields(false, null)
  editing.value = true
  banner.value = null
}

function edit(c: GitConnection) {
  Object.assign(form, { id: c.id, name: c.name, repoUrl: c.repoUrl, branch: c.branch, localPath: c.localPath, apimFolder: c.apimFolder, configFile: c.configFile, authorName: c.authorName, authorEmail: c.authorEmail })
  resetTokenFields(c.hasToken, c.tokenSetAt)
  editing.value = true
  banner.value = null
}

function resetTokenFields(has: boolean, setAt: string | null) {
  tokenInput.value = ''
  replaceToken.value = false
  removeToken.value = false
  editingHasToken.value = has
  editingTokenSetAt.value = setAt
}

function cancelEdit() {
  editing.value = false
  tokenInput.value = ''
}

async function save() {
  busy.value = 'save'
  try {
    const input = {
      name: form.name, repoUrl: form.repoUrl, branch: form.branch || 'main', localPath: form.localPath,
      apimFolder: form.apimFolder, configFile: form.configFile, authorName: form.authorName, authorEmail: form.authorEmail,
      token: removeToken.value ? '' : tokenInput.value.trim() ? tokenInput.value.trim() : undefined
    }
    const saved = form.id ? await settingsApi.update(form.id, input) : await settingsApi.create(input)
    tokenInput.value = ''
    await loadConnections()
    editing.value = false
    selectedId.value = saved.id
    await refresh()
    notify(true, `Saved ${saved.name}.`)
  } catch (e) {
    notify(false, errorText(e))
  } finally {
    busy.value = ''
  }
}

async function removeConnection() {
  if (!form.id || !confirm(`Forget ${form.name}? The token is deleted; files on disk are kept.`)) return
  busy.value = 'save'
  try {
    await settingsApi.remove(form.id)
    if (selectedId.value === form.id) selectedId.value = null
    editing.value = false
    await loadConnections()
    notify(true, 'Connection removed.')
  } catch (e) {
    notify(false, errorText(e))
  } finally {
    busy.value = ''
  }
}

// ---------------------------------------------------------------- git actions
async function op(name: string, action: () => Promise<GitOperationResult>, earlier = false) {
  busy.value = name
  try {
    const res = await action()
    notify(res.ok, res.message)
    lastLog.value = res.log?.trim() ?? ''
    if (res.status && !earlier) status.value = res.status // an earlier one may be about another repository
    await refresh()
    return res
  } catch (e) {
    if (!wasStopped(e)) notify(false, errorText(e))
  } finally {
    busy.value = ''
  }
}

// Started before this page was left
usePageJobs(['git-test', 'git-sync', 'git-checkout', 'git-commit'], (job, result) => { op(job.kind.slice(4), () => result<GitOperationResult>(), true) })
usePageJobs(['load-gateway'])

const testConnection = () => op('test', () => settingsApi.test(selectedId.value!))

async function fetchRemote() {
  busy.value = 'fetch'
  try {
    await refresh(true)
    notify(true, 'Fetched from origin.')
  } finally {
    busy.value = ''
  }
}
const sync = () => op('sync', () => settingsApi.sync(selectedId.value!))

const switchTo = ref('')
const newBranch = ref('')
async function checkout(branch: string, create: boolean) {
  const res = await op('checkout', () => settingsApi.checkout(selectedId.value!, branch, create))
  if (res?.ok && create) newBranch.value = ''
}

async function loadIntoGateway() {
  if (!status.value?.apimFolderPath) return
  busy.value = 'load'
  try {
    const cfg = status.value.configFileExists ? status.value.configFilePath ?? undefined : undefined
    localStorage.setItem('gw-folder', status.value.apimFolderPath)
    localStorage.setItem('gw-config', cfg ?? '')
    await gatewayApi.loadFolder(status.value.apimFolderPath, cfg)
    router.push('/gateway')
  } catch (e) {
    notify(false, errorText(e))
  } finally {
    busy.value = ''
  }
}

function writeFromStudio() {
  if (!status.value?.apimFolderPath) return
  localStorage.setItem('repo-target', status.value.apimFolderPath)
  router.push('/repo')
}

// ---------------------------------------------------------------- changes
const showOutside = ref(false)
const picked = ref(new Set<string>())
const pickedTouched = ref(false)
const activeDiff = ref<string | null>(null)
const diffText = ref('')
const commitMessage = ref('')

const apimChanges = computed(() => (status.value?.changes ?? []).filter(c => c.inApimFolder))
const visibleChanges = computed(() => (status.value?.changes ?? []).filter(c => showOutside.value || c.inApimFolder || picked.value.has(c.path)))
const diffLines = computed(() => diffText.value.split('\n'))

const allPicked = computed(() => visibleChanges.value.length > 0 && visibleChanges.value.every(f => picked.value.has(f.path)))
const somePicked = computed(() => !allPicked.value && visibleChanges.value.some(f => picked.value.has(f.path)))

function toggleAll() {
  pickedTouched.value = true
  picked.value = allPicked.value ? new Set() : new Set(visibleChanges.value.map(f => f.path))
}

function fileName(path: string) {
  return path.split('/').pop() ?? path
}

function fileDir(path: string) {
  const i = path.lastIndexOf('/')
  return i > 0 ? path.slice(0, i) + '/' : '/'
}

function statusShort(s: string) {
  return ({ modified: 'M', untracked: 'U', added: 'A', deleted: 'D', renamed: 'R', conflict: '!' } as Record<string, string>)[s] ?? '?'
}

function togglePick(path: string) {
  pickedTouched.value = true
  const next = new Set(picked.value)
  next.has(path) ? next.delete(path) : next.add(path)
  picked.value = next
}

async function showDiff(path: string) {
  activeDiff.value = path
  diffText.value = 'Loading…'
  try {
    diffText.value = (await settingsApi.diff(selectedId.value!, path)) || '(no textual diff)'
  } catch (e) {
    diffText.value = errorText(e)
  }
}

async function commit() {
  const res = await op('commit', () => settingsApi.commit(selectedId.value!, commitMessage.value, [...picked.value]))
  if (res?.ok) {
    commitMessage.value = ''
    picked.value = new Set()
    pickedTouched.value = false
    activeDiff.value = null
    diffText.value = ''
  }
}

function statusTone(s: string) {
  return ({
    untracked: 'status-tag--add', added: 'status-tag--add', deleted: 'status-tag--del',
    conflict: 'status-tag--del', renamed: 'status-tag--ren'
  } as Record<string, string>)[s] ?? 'status-tag--mod'
}

function diffTone(line: string) {
  if (line.startsWith('+++') || line.startsWith('---') || line.startsWith('diff ') || line.startsWith('index ')) return 'text-slate-500'
  if (line.startsWith('+')) return 'diff-add'
  if (line.startsWith('-')) return 'diff-del'
  if (line.startsWith('@@')) return 'text-sky-300'
  return ''
}

// ---------------------------------------------------------------- docker
const docker = ref<DockerStatus | null>(null)
const job = ref<DockerJob | null>(null)
const jobLines = ref<string[]>([])
const logBox = ref<HTMLElement | null>(null)
const containerLogs = ref('')
const runPort = ref(8090)
const copyWorkspace = ref(true)
const includeOverrides = ref(false)
const now = ref(Date.now())
let poll: ReturnType<typeof setTimeout> | null = null
let clock: ReturnType<typeof setInterval> | null = null

const jobRunning = computed(() => job.value?.status === 'running')
const elapsed = computed(() => {
  if (!job.value) return ''
  const s = Math.max(0, Math.round((now.value - new Date(job.value.startedAt).getTime()) / 1000))
  return s >= 60 ? `${Math.floor(s / 60)}m ${s % 60}s` : `${s}s`
})

async function loadDocker() {
  try {
    docker.value = await settingsApi.docker()
    runPort.value = docker.value.settings.hostPort
    if (docker.value.activeJob && (!job.value || job.value.id !== docker.value.activeJob.id)) {
      job.value = docker.value.activeJob
      jobLines.value = [...docker.value.activeJob.lines]
      if (job.value.status === 'running') pollJob()
    }
  } catch (e) {
    notify(false, errorText(e))
  }
}

function pollJob() {
  if (poll) clearTimeout(poll)
  poll = setTimeout(async () => {
    if (!job.value) return
    try {
      const next = await settingsApi.job(job.value.id, jobLines.value.length)
      jobLines.value.push(...next.lines)
      job.value = next
      await nextTick()
      if (logBox.value) logBox.value.scrollTop = logBox.value.scrollHeight
      if (next.status === 'running') pollJob()
      else {
        notify(next.status === 'succeeded', next.message ?? next.status)
        await loadDocker()
      }
    } catch {
      pollJob()
    }
  }, 1000)
}

async function startJob(start: () => Promise<DockerJob>) {
  try {
    containerLogs.value = ''
    banner.value = null
    job.value = await start()
    jobLines.value = [...job.value.lines]
    pollJob()
    checkJobs()
  } catch (e) {
    notify(false, errorText(e))
  }
}

const build = () => startJob(() => settingsApi.build())
const run = () => startJob(() => settingsApi.run({ copyWorkspace: copyWorkspace.value, includeLocalOverrides: copyWorkspace.value && includeOverrides.value, hostPort: runPort.value }))

usePageJobs(['docker-build', 'docker-run'], undefined, { shown: () => tab.value === 'docker' })
usePageJobs(['docker'], async (_job, result) => {
  busy.value = 'docker'
  try { notify(true, (await result<{ message: string }>()).message) } catch (e) { notify(false, errorText(e)) }
  busy.value = ''
  await loadDocker()
})

async function dockerAction(kind: 'start' | 'stop' | 'remove' | 'reset') {
  if (kind === 'reset' && !confirm('Remove the container and its data volume? Its own library and workspace are deleted; nothing on this machine is touched.')) return
  busy.value = kind
  try {
    const msg = kind === 'start' ? await settingsApi.start()
      : kind === 'stop' ? await settingsApi.stop(false)
      : kind === 'remove' ? await settingsApi.stop(true)
      : await settingsApi.resetData()
    notify(true, msg)
  } catch (e) {
    notify(false, errorText(e))
  } finally {
    busy.value = ''
    await loadDocker()
  }
}

async function loadLogs() {
  busy.value = 'logs'
  try {
    containerLogs.value = (await settingsApi.logs(200)) || '(no output)'
  } catch (e) {
    notify(false, errorText(e))
  } finally {
    busy.value = ''
  }
}

function fmtDate(v: string) {
  const d = new Date(v)
  return isNaN(d.getTime()) ? v : d.toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' })
}

onMounted(async () => {
  clock = setInterval(() => (now.value = Date.now()), 1000)
  try {
    await loadConnections()
    await refresh()
  } catch (e) {
    notify(false, errorText(e))
  }
  loadDocker()
})

onBeforeUnmount(() => {
  if (poll) clearTimeout(poll)
  if (clock) clearInterval(clock)
})
</script>

<style scoped src="../settings.css"></style>
