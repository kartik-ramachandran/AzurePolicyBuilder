import axios from 'axios'
import { jobPost } from '@/services/jobs'

// Settings → Git repositories and the local Docker container (SettingsController).
const api = axios.create({ baseURL: '/api/settings', headers: { 'Content-Type': 'application/json' } })

export interface GitConnection {
  id: string
  name: string
  repoUrl: string
  branch: string
  localPath: string
  apimFolder: string
  configFile: string
  authorName: string
  authorEmail: string
  /** The token itself is never returned */
  hasToken: boolean
  tokenSetAt: string | null
  createdAt: string
  updatedAt: string
}

export interface GitConnectionInput {
  name?: string
  repoUrl?: string
  branch?: string
  localPath?: string
  apimFolder?: string
  configFile?: string
  authorName?: string
  authorEmail?: string
  /** undefined = keep, '' = remove, value = replace */
  token?: string
}

export interface GitFileStatus { path: string; status: string; inApimFolder: boolean }

export interface GitStatus {
  cloned: boolean
  currentBranch: string | null
  ahead: number
  behind: number
  upstream: string | null
  lastCommit: string | null
  changes: GitFileStatus[]
  apimFolderPath: string | null
  apimFolderExists: boolean
  configFilePath: string | null
  configFileExists: boolean
  localBranches: string[]
}

export interface GitOperationResult { ok: boolean; message: string; log: string; status: GitStatus | null }

export interface DockerJob {
  id: string
  kind: 'build' | 'run'
  status: 'running' | 'succeeded' | 'failed'
  startedAt: string
  finishedAt: string | null
  exitCode: number | null
  message: string | null
  totalLines: number
  lines: string[]
}

export interface DockerStatus {
  dockerAvailable: boolean
  dockerVersion: string | null
  error: string | null
  runningInContainer: boolean
  contextPath: string
  dockerfileFound: boolean
  imageExists: boolean
  imageCreated: string | null
  imageSize: string | null
  containerExists: boolean
  containerState: string | null
  containerStartedAt: string | null
  url: string | null
  settings: { imageName: string; containerName: string; hostPort: number; contextPath: string | null }
  activeJob: DockerJob | null
}

export const settingsApi = {
  async connections(): Promise<{ connections: GitConnection[]; defaultCloneRoot: string }> {
    return (await api.get('/git')).data
  },
  async create(input: GitConnectionInput): Promise<GitConnection> {
    return (await api.post<GitConnection>('/git', input)).data
  },
  async update(id: string, input: GitConnectionInput): Promise<GitConnection> {
    return (await api.put<GitConnection>(`/git/${id}`, input)).data
  },
  async remove(id: string): Promise<void> {
    await api.delete(`/git/${id}`)
  },
  async test(id: string): Promise<GitOperationResult> {
    return jobPost<GitOperationResult>(api, `/git/${id}/test`)
  },
  async status(id: string, fetch = false): Promise<GitStatus> {
    return (await api.get<GitStatus>(`/git/${id}/status`, { params: { fetch } })).data
  },
  /** Clones if needed, otherwise fetch + pull --ff-only */
  async sync(id: string): Promise<GitOperationResult> {
    return jobPost<GitOperationResult>(api, `/git/${id}/sync`)
  },
  async checkout(id: string, branch: string, create: boolean): Promise<GitOperationResult> {
    return jobPost<GitOperationResult>(api, `/git/${id}/checkout`, { branch, create })
  },
  async diff(id: string, path: string): Promise<string> {
    return (await api.get<{ diff: string }>(`/git/${id}/diff`, { params: { path } })).data.diff
  },
  /** Stages only these paths and commits. Never pushes. */
  async commit(id: string, message: string, paths: string[]): Promise<GitOperationResult> {
    return jobPost<GitOperationResult>(api, `/git/${id}/commit`, { message, paths })
  },

  async docker(): Promise<DockerStatus> {
    return (await api.get<DockerStatus>('/docker')).data
  },
  async build(): Promise<DockerJob> {
    return (await api.post<DockerJob>('/docker/build')).data
  },
  async run(options: { copyWorkspace: boolean; includeLocalOverrides: boolean; hostPort?: number }): Promise<DockerJob> {
    return (await api.post<DockerJob>('/docker/run', options)).data
  },
  async job(id: string, from = 0): Promise<DockerJob> {
    return (await api.get<DockerJob>(`/docker/jobs/${id}`, { params: { from } })).data
  },
  async start(): Promise<string> {
    return (await jobPost<{ message: string }>(api, '/docker/start')).message
  },
  async stop(remove = false): Promise<string> {
    return (await jobPost<{ message: string }>(api, '/docker/stop', null, { params: { remove } })).message
  },
  async resetData(): Promise<string> {
    return (await jobPost<{ message: string }>(api, '/docker/reset-data')).message
  },
  async logs(tail = 200): Promise<string> {
    return (await api.get<{ logs: string }>('/docker/logs', { params: { tail } })).data.logs
  }
}

export function errorText(e: unknown): string {
  const anyErr = e as { response?: { data?: { error?: string; title?: string } | string }; message?: string }
  const d = anyErr?.response?.data
  if (typeof d === 'string' && d) return d
  if (d && typeof d === 'object') return d.error ?? d.title ?? 'Request failed'
  return anyErr?.message ?? 'Request failed'
}
