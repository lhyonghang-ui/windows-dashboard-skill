import type { QuotaWindow } from './bridge'

export const pct = (v: number | null | undefined) => (v == null || !Number.isFinite(v) ? '—' : `${Math.round(v)}%`)
export const temp = (v: number | null | undefined) => (v == null ? '—' : `${Math.round(v)} °C`)
export const rpm = (v: number | null | undefined) => (v == null ? '—' : `${Math.round(v)} RPM`)
export const watt = (v: number | null | undefined) => (v == null ? '—' : `${Math.round(v)} W`)

export function rate(v: number | null | undefined) {
  if (v == null || !Number.isFinite(v) || v < 0) return '—'
  if (v >= 1073741824) return `${(v / 1073741824).toFixed(1)} GB/s`
  if (v >= 1048576) return `${(v / 1048576).toFixed(1)} MB/s`
  if (v >= 1024) return `${(v / 1024).toFixed(1)} KB/s`
  return `${Math.round(v)} B/s`
}

export function tokens(n: number) {
  if (n >= 1_000_000) return `${+(n / 1_000_000).toFixed(2)}M`
  if (n >= 1000) return `${+(n / 1000).toFixed(1)}K`
  return n.toLocaleString()
}

export const size = (v: number) => (v >= 1099511627776 ? `${(v / 1099511627776).toFixed(2)} TB` : `${Math.round(v / 1073741824)} GB`)

/** "29% · 1小时24分", as the old dashboard showed it: used share and time until reset. */
export function quotaParts(q: QuotaWindow | null, now: number): { value: string; used: number | null; left: string | null } {
  if (!q || !Number.isFinite(q.usedPercent) || q.usedPercent < 0 || q.usedPercent > 100) return { value: '—', used: null, left: null }
  const value = `${+q.usedPercent.toFixed(1)}%`
  if (!q.resetAt) return { value, used: q.usedPercent, left: null }
  const ms = new Date(q.resetAt).getTime() - now
  if (ms <= 0) return { value: '待更新', used: null, left: null }
  const minutes = ms / 60000
  const left =
    minutes >= 1440
      ? `${Math.floor(minutes / 1440)}天${Math.floor((minutes % 1440) / 60)}小时`
      : minutes >= 60
        ? `${Math.floor(minutes / 60)}小时${Math.floor(minutes % 60)}分`
        : `${Math.max(1, Math.ceil(minutes))}分`
  return { value, used: q.usedPercent, left }
}
