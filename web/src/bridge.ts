// The link between the page and WindowsDashboard.exe (WebView2).
// The host posts JSON messages to the page; the page posts small commands back.
// Opened in a normal browser (npm run dev), a mock host feeds sample data instead.
import { useEffect, useState } from 'react'

export type QuotaWindow = { usedPercent: number; resetAt: string | null }
export type Quota = { name: string; short: QuotaWindow | null; week: QuotaWindow | null; source: string }
export type ManualEntry = { short: QuotaWindow | null; week: QuotaWindow | null }
export type Drive = { name: string; total: number; used: number; kind: 'SSD' | 'HDD' | '' }

export type Snapshot = {
  clock: string
  status: string
  hardware: {
    cpuLoad: number | null
    cpuTemp: number | null
    cpuPower: number | null
    gpuLoad: number | null
    gpuTemp: number | null
    gpuFan: number | null
    gpuMemory: number | null
    memoryLoad: number | null
    memoryUsed: number | null
    memoryTotal: number | null
    diskLoad: number | null
    diskRead: number | null
    diskWrite: number | null
    fans: { name: string; rpm: number }[]
  }
  cpuHistory: (number | null)[]
  activity: {
    down: number
    up: number
    diskTotal: number
    diskUsed: number
    network: string
    drives: Drive[]
  } | null
  codex: { available: boolean; currentTotal: number; todayTotal: number; sevenDays: { label: string; total: number }[] }
  quotas: Quota[]
  manual: Record<string, ManualEntry>
}

/** `elevated`: the app runs with administrator rights, which the CPU temperature and power need. */
export type Settings = { topMost: boolean; clickThrough: boolean; clickThroughAvailable: boolean; autoStart: boolean; elevated: boolean }

type HostMessage =
  | ({ type: 'snapshot' } & Snapshot)
  | ({ type: 'settings' } & Settings)
  | { type: 'openQuotaEditor' }
  | { type: 'saveResult'; ok: boolean; message?: string }

export type PageMessage =
  | { type: 'ready' }
  /** The first real readings are on screen: the host shows the window only now, so it never flashes empty. */
  | { type: 'painted' }
  /** Start again with administrator rights (Windows asks first). */
  | { type: 'restartElevated' }
  | { type: 'dragStart' }
  | { type: 'busy'; busy: boolean }
  | { type: 'saveQuotas'; entries: Record<string, ManualEntry> }
  | { type: 'setting'; key: 'topMost' | 'clickThrough' | 'autoStart'; value: boolean }
  | { type: 'dockRight' }
  | { type: 'close' }

type WebView = {
  postMessage(message: unknown): void
  addEventListener(type: 'message', listener: (event: { data: HostMessage }) => void): void
  removeEventListener(type: 'message', listener: (event: { data: HostMessage }) => void): void
}
const webview: WebView | undefined = (window as unknown as { chrome?: { webview?: WebView } }).chrome?.webview
export const inHost = webview !== undefined

const listeners = new Set<(message: HostMessage) => void>()
function dispatch(message: HostMessage) {
  for (const listener of listeners) listener(message)
}

export function send(message: PageMessage) {
  if (webview) webview.postMessage(message)
  else mockHost(message)
}

export function onHost(listener: (message: HostMessage) => void) {
  listeners.add(listener)
  return () => void listeners.delete(listener)
}

if (webview) webview.addEventListener('message', (event) => dispatch(event.data))

/** The latest value of one kind of host message. */
export function useHost<K extends HostMessage['type']>(type: K) {
  const [value, setValue] = useState<Extract<HostMessage, { type: K }> | null>(null)
  useEffect(
    () =>
      onHost((message) => {
        if (message.type === type) setValue(message as Extract<HostMessage, { type: K }>)
      }),
    [type],
  )
  return value
}

/* ---------------- mock host for the browser ---------------- */

let mockStarted = false
// Starts without administrator rights, as most launches do: no CPU temperature or power until "restartElevated".
let mockSettings: Settings = { topMost: true, clickThrough: false, clickThroughAvailable: true, autoStart: false, elevated: false }
let mockManual: Record<string, ManualEntry> = {}
const mockHistory: (number | null)[] = []

function mockHost(message: PageMessage) {
  if (message.type === 'ready' && !mockStarted) {
    mockStarted = true
    const tick = () => dispatch({ type: 'snapshot', ...mockSnapshot() })
    tick()
    setInterval(tick, 1200)
    dispatch({ type: 'settings', ...mockSettings })
  }
  if (message.type === 'restartElevated') {
    mockSettings = { ...mockSettings, elevated: true }
    dispatch({ type: 'settings', ...mockSettings })
  }
  if (message.type === 'setting') {
    mockSettings = { ...mockSettings, [message.key]: message.value }
    dispatch({ type: 'settings', ...mockSettings })
  }
  if (message.type === 'saveQuotas') {
    mockManual = message.entries
    dispatch({ type: 'saveResult', ok: true })
  }
  if (message.type !== 'ready') console.info('[host]', message)
}

function mockSnapshot(): Snapshot {
  const t = Date.now() / 1000
  const cpu = 18 + 14 * Math.sin(t / 7) + 6 * Math.random()
  mockHistory.push(cpu)
  if (mockHistory.length > 50) mockHistory.shift()
  const hour = 3600 * 1000
  const iso = (ms: number) => new Date(Date.now() + ms).toISOString()
  const quotas: Quota[] = [
    { name: 'Antigravity', short: null, week: null, source: '暂无数据' },
    {
      name: 'ChatGPT / Codex',
      short: { usedPercent: 29, resetAt: iso(1.4 * hour) },
      week: { usedPercent: 25, resetAt: iso(150 * hour) },
      source: '本机记录 · 12/7 12:05',
    },
    { name: 'Gemini', short: null, week: null, source: '暂无数据' },
    {
      name: 'Claude',
      short: { usedPercent: 62, resetAt: iso(2.2 * hour) },
      week: { usedPercent: 41, resetAt: iso(90 * hour) },
      source: '本机记录 · 12/7 12:01',
    },
  ]
  for (const [name, entry] of Object.entries(mockManual)) {
    const quota = quotas.find((q) => q.name === name)
    if (quota && (entry.short || entry.week)) Object.assign(quota, { ...entry, source: '手动录入' })
  }
  return {
    clock: new Date().toISOString(),
    status: '实时更新',
    hardware: {
      cpuLoad: cpu,
      cpuTemp: mockSettings.elevated ? 52 : null,
      cpuPower: mockSettings.elevated ? 38 : null,
      gpuLoad: 12 + 8 * Math.random(),
      gpuTemp: 41,
      gpuFan: 1181,
      gpuMemory: 14,
      memoryLoad: 59,
      memoryUsed: 9.4,
      memoryTotal: 15.9,
      diskLoad: 6,
      diskRead: 1.2 * 1048576 * Math.random(),
      diskWrite: 0.4 * 1048576 * Math.random(),
      fans: [{ name: 'Fan #1', rpm: 820 }],
    },
    cpuHistory: [...mockHistory],
    activity: {
      down: 2.4 * 1048576 * Math.random(),
      up: 180 * 1024 * Math.random(),
      diskTotal: 2.75 * 1099511627776,
      diskUsed: 1.47 * 1099511627776,
      network: 'Wi-Fi',
      drives: [
        { name: 'C:', total: 930 * 1073741824, used: 293 * 1073741824, kind: 'SSD' },
        { name: 'D:', total: 1.82 * 1099511627776, used: 1.18 * 1099511627776, kind: 'HDD' },
      ],
    },
    codex: {
      available: true,
      currentTotal: 2_080_000,
      todayTotal: 13_640_000,
      sevenDays: [
        { label: '12/1', total: 8_980_000 },
        { label: '12/2', total: 612_700 },
        { label: '12/3', total: 89_150_000 },
        { label: '12/4', total: 12_780_000 },
        { label: '12/5', total: 20_000_000 },
        { label: '12/6', total: 18_860_000 },
        { label: '今天', total: 13_640_000 },
      ],
    },
    quotas,
    manual: mockManual,
  }
}
