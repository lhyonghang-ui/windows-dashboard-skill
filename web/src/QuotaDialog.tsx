import { useEffect, useState, type FormEvent } from 'react'

import { GlassDialog, GlassDialogClose, GlassDialogContent, GlassDialogDescription, GlassDialogFooter, GlassDialogTitle } from '@/components/liquid-glass/glass-dialog'
import { GlassInput } from '@/components/liquid-glass/glass-input'

import { onHost, send, type ManualEntry, type QuotaWindow } from './bridge'
import { PROVIDER_COLOR } from './parts'

export const PROVIDERS = ['Antigravity', 'ChatGPT / Codex', 'Gemini', 'Claude'] as const

type Row = { percent: string; reset: string }
type Draft = Record<string, { short: Row; week: Row }>

const pad = (n: number) => String(n).padStart(2, '0')
/** ISO time → the value of a datetime-local input, in this computer's time zone. */
function toLocal(iso: string | null) {
  if (!iso) return ''
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return ''
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

function toRow(q: QuotaWindow | null | undefined): Row {
  return { percent: q ? String(+q.usedPercent.toFixed(1)) : '', reset: toLocal(q?.resetAt ?? null) }
}

function draftFrom(manual: Record<string, ManualEntry>): Draft {
  return Object.fromEntries(PROVIDERS.map((p) => [p, { short: toRow(manual[p]?.short), week: toRow(manual[p]?.week) }]))
}

/** A row back to a window; a string is the reason it cannot be saved. */
function parseRow(row: Row, where: string): QuotaWindow | null | string {
  const text = row.percent.trim()
  if (text === '') return null
  const value = Number(text)
  if (!Number.isFinite(value) || value < 0 || value > 100) return `${where}的百分比要在 0 到 100 之间。`
  if (row.reset === '') return { usedPercent: value, resetAt: null }
  const at = new Date(row.reset)
  if (Number.isNaN(at.getTime())) return `${where}的重置时间看不懂。`
  return { usedPercent: value, resetAt: at.toISOString() }
}

export function QuotaDialog({ open, onOpenChange, manual }: { open: boolean; onOpenChange: (open: boolean) => void; manual: Record<string, ManualEntry> }) {
  const [draft, setDraft] = useState<Draft>(() => draftFrom(manual))
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)

  // Each time it opens, it starts from what is saved.
  useEffect(() => {
    if (open) {
      setDraft(draftFrom(manual))
      setError(null)
      setSaving(false)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open])

  useEffect(
    () =>
      onHost((message) => {
        if (message.type !== 'saveResult') return
        setSaving(false)
        if (message.ok) onOpenChange(false)
        else setError(message.message ?? '保存失败。')
      }),
    [onOpenChange],
  )

  const edit = (provider: string, side: 'short' | 'week', key: keyof Row, value: string) =>
    setDraft((d) => ({ ...d, [provider]: { ...d[provider], [side]: { ...d[provider][side], [key]: value } } }))

  function submit(event: FormEvent) {
    event.preventDefault()
    const entries: Record<string, ManualEntry> = {}
    for (const p of PROVIDERS) {
      const short = parseRow(draft[p].short, `${p} ${p === 'Gemini' ? '当前周期' : '5 小时'}`)
      const week = parseRow(draft[p].week, `${p} 周用量`)
      for (const r of [short, week])
        if (typeof r === 'string') {
          setError(r)
          return
        }
      entries[p] = { short: short as QuotaWindow | null, week: week as QuotaWindow | null }
    }
    setError(null)
    setSaving(true)
    send({ type: 'saveQuotas', entries })
  }

  return (
    <GlassDialog open={open} onOpenChange={(next) => onOpenChange(next)}>
      <GlassDialogContent className="w-[min(50rem,calc(100%-2rem))]">
        <GlassDialogTitle>录入 AI 额度</GlassDialogTitle>
        <GlassDialogDescription>填写官方用量页显示的已用百分比，留空表示没有数据。重置时间可选，按这台电脑的本地时间填写。</GlassDialogDescription>
        {/* One row per product: the short window, then the week; each a share and an optional reset time. */}
        <form id="quota-form" onSubmit={submit} className="grid grid-cols-[136px_72px_minmax(0,1fr)_76px_minmax(0,1fr)] items-center gap-x-2.5 gap-y-3">
          <span />
          <span className="col-span-2 text-[12px] opacity-60">5 小时 · 已用 % / 重置时间</span>
          <span className="col-span-2 text-[12px] opacity-60">周用量 · 已用 % / 重置时间</span>
          {PROVIDERS.map((p) => {
            const shortLabel = p === 'Gemini' ? '当前周期' : '5 小时'
            return (
              <div key={p} role="group" aria-label={p} className="contents">
                <span className="flex min-w-0 flex-col">
                  <span className="flex items-center gap-2 text-[14px] font-semibold">
                    <span className="size-2 shrink-0 rounded-full" style={{ background: PROVIDER_COLOR[p] }} />
                    <span className="truncate">{p}</span>
                  </span>
                  {p === 'Gemini' && <span className="pl-4 text-[11px] opacity-55">左侧为当前周期</span>}
                </span>
                {(['short', 'week'] as const).map((side) => {
                  const label = side === 'week' ? '周用量' : shortLabel
                  return [
                    <GlassInput
                      key={`${side}-p`}
                      aria-label={`${p} ${label} 已用百分比`}
                      size="sm"
                      className="w-full"
                      inputMode="decimal"
                      placeholder="%"
                      clearable={false}
                      value={draft[p][side].percent}
                      onValueChange={(value: string) => edit(p, side, 'percent', value)}
                    />,
                    <GlassInput
                      key={`${side}-r`}
                      aria-label={`${p} ${label} 重置时间`}
                      size="sm"
                      type="datetime-local"
                      className="w-full"
                      clearable={false}
                      value={draft[p][side].reset}
                      onValueChange={(value: string) => edit(p, side, 'reset', value)}
                    />,
                  ]
                })}
              </div>
            )
          })}
        </form>
        {error && (
          <p role="alert" className="-mb-1 text-[13px] text-[#e5262a]">
            {error}
          </p>
        )}
        <GlassDialogFooter>
          <GlassDialogClose>取消</GlassDialogClose>
          <button form="quota-form" type="submit" disabled={saving} className="inline-flex h-12 cursor-pointer items-center justify-center rounded-full bg-[#0091ff] px-5 text-[15px] font-semibold text-white transition-[filter,scale] hover:brightness-110 active:scale-[0.97] disabled:opacity-50">
            {saving ? '正在保存…' : '保存'}
          </button>
        </GlassDialogFooter>
      </GlassDialogContent>
    </GlassDialog>
  )
}
