import type { ReactNode } from 'react'

import { GlassCard } from '@/components/liquid-glass'

import type { Drive, Quota } from './bridge'
import { quotaParts, size, tokens } from './format'

/** Saturated system colours on a light grey page. */
export const ACCENT = {
  blue: '#0a84ff',
  lime: '#ff6b3d',
  orange: '#ff6b3d',
  green: '#30d158',
  purple: '#bf5af2',
}

export const PROVIDER_COLOR: Record<string, string> = {
  Antigravity: '#0a84ff',
  'ChatGPT / Codex': '#30d158',
  Gemini: '#bf5af2',
  Claude: '#ff6b3d',
}

/** One widget: a card of clear glass over the wallpaper. */
export function Widget({ title, aside, children, className = '' }: { title: string; aside?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <GlassCard role="group" aria-label={title} className={`flex min-h-0 flex-col rounded-[26px] p-5 ${className}`}>
      <div className="flex items-center justify-between gap-3">
        <h2 className="text-[17px] font-semibold tracking-[-0.01em]">{title}</h2>
        {aside}
      </div>
      {children}
    </GlassCard>
  )
}

export function Bar({ value, color, className = 'h-1.5' }: { value: number | null | undefined; color: string; className?: string }) {
  const width = value == null || !Number.isFinite(value) ? 0 : Math.max(0, Math.min(100, value))
  return (
    <span className={`block overflow-hidden rounded-full bg-current/15 ${className}`}>
      <span className="block h-full rounded-full transition-[width] duration-700 ease-out" style={{ width: `${width}%`, background: color }} />
    </span>
  )
}

/** Label on the leading edge, value on the trailing one. */
export function Metric({ label, value }: { label: string; value: string }) {
  return (
    <div className="flex items-baseline justify-between gap-3 text-[13px]">
      <span className="opacity-60">{label}</span>
      <span className="num text-[15px] font-medium">{value}</span>
    </div>
  )
}

function arc(cx: number, cy: number, r: number, from: number, sweep: number) {
  const rad = (d: number) => (d * Math.PI) / 180
  const x1 = cx + r * Math.cos(rad(from))
  const y1 = cy + r * Math.sin(rad(from))
  const x2 = cx + r * Math.cos(rad(from + sweep))
  const y2 = cy + r * Math.sin(rad(from + sweep))
  return `M ${x1} ${y1} A ${r} ${r} 0 ${sweep > 180 ? 1 : 0} 1 ${x2} ${y2}`
}

/** The CPU dial: 260 degrees from the lower left, ticks every 10%. */
export function Dial({ value, sizePx = 214 }: { value: number | null; sizePx?: number }) {
  const c = sizePx / 2
  const r = c - 22
  const used = value == null ? 0 : Math.max(0, Math.min(100, value))
  return (
    <svg width={sizePx} height={sizePx} viewBox={`0 0 ${sizePx} ${sizePx}`} aria-hidden>
      {Array.from({ length: 31 }, (_, i) => {
        const a = ((140 + (260 * i) / 30) * Math.PI) / 180
        const inner = r + (i % 5 === 0 ? 10 : 13)
        const outer = r + 18
        return (
          <line
            key={i}
            x1={c + inner * Math.cos(a)}
            y1={c + inner * Math.sin(a)}
            x2={c + outer * Math.cos(a)}
            y2={c + outer * Math.sin(a)}
            stroke="currentColor"
            strokeOpacity={i % 5 === 0 ? 0.55 : 0.28}
            strokeWidth={1.4}
            strokeLinecap="round"
          />
        )
      })}
      <path d={arc(c, c, r, 140, 260)} stroke="currentColor" strokeOpacity={0.16} strokeWidth={8} fill="none" strokeLinecap="round" />
      {used > 0 && <path d={arc(c, c, r, 140, Math.max(0.5, (260 * used) / 100))} stroke={ACCENT.lime} strokeWidth={8} fill="none" strokeLinecap="round" />}
    </svg>
  )
}

export function SmallRing({ value, color }: { value: number | null; color: string }) {
  const used = value == null ? 0 : Math.max(0, Math.min(100, value))
  return (
    <svg width={58} height={58} viewBox="0 0 58 58" aria-hidden>
      <path d={arc(29, 29, 24, 140, 260)} stroke="currentColor" strokeOpacity={0.16} strokeWidth={5} fill="none" strokeLinecap="round" />
      {used > 0 && <path d={arc(29, 29, 24, 140, Math.max(0.5, (260 * used) / 100))} stroke={color} strokeWidth={5} fill="none" strokeLinecap="round" />}
    </svg>
  )
}

export function Sparkline({ values, width = 140, height = 22 }: { values: (number | null)[]; width?: number; height?: number }) {
  const n = 50
  const points: string[] = []
  values.slice(-n).forEach((v, i, list) => {
    if (v == null) return
    const x = width - (list.length - 1 - i) * (width / (n - 1))
    const y = height - (height * Math.max(0, Math.min(100, v))) / 100
    points.push(`${x.toFixed(1)},${y.toFixed(1)}`)
  })
  return (
    <svg width={width} height={height} aria-hidden>
      <line x1={0} x2={width} y1={height - 0.5} y2={height - 0.5} stroke="currentColor" strokeOpacity={0.2} />
      {points.length > 1 && <polyline points={points.join(' ')} fill="none" stroke={ACCENT.lime} strokeWidth={1.6} strokeLinejoin="round" />}
    </svg>
  )
}

function QuotaSide({ label, window: q, now, color }: { label: string; window: Quota['short']; now: number; color: string }) {
  const { value, used, left } = quotaParts(q, now)
  return (
    <div className="flex min-w-0 flex-1 flex-col gap-1.5">
      <span className="text-[12px] opacity-60">{label}</span>
      <div className="flex items-baseline justify-between gap-2">
        <span className={`num ${used != null ? 'text-[28px] font-light tracking-[-0.04em]' : 'text-[17px] opacity-70'} leading-none`}>{value}</span>
        {left && <span className="truncate text-[11px] opacity-60">{left}</span>}
      </div>
      <Bar value={used} color={color} className="h-1" />
    </div>
  )
}

export function QuotaCard({ quota, name, now, live }: { quota: Quota | undefined; name: string; now: number; live: boolean }) {
  const color = PROVIDER_COLOR[name] ?? ACCENT.blue
  return (
    // `live`: while colour slides behind these cards they repaint it every frame; still, they don't.
    <GlassCard live={live} role="group" aria-label={`${name} 额度`} className="flex flex-col gap-3 rounded-[24px] px-4 pt-3.5 pb-3">
      <div className="flex items-center gap-2">
        <span className="size-2 shrink-0 rounded-full" style={{ background: color }} />
        <span className="truncate text-[16px] font-semibold">{name}</span>
      </div>
      <div className="flex gap-4">
        <QuotaSide label={name === 'Gemini' ? '当前周期' : '5 小时'} window={quota?.short ?? null} now={now} color={color} />
        <span className="w-px self-stretch bg-current/15" />
        <QuotaSide label="周用量" window={quota?.week ?? null} now={now} color={color} />
      </div>
      <span className="truncate text-[11px] opacity-55">{quota?.source ?? '暂无数据'}</span>
    </GlassCard>
  )
}

export function TokenBars({ days }: { days: { label: string; total: number }[] }) {
  const list = days.slice(-7)
  const max = Math.max(1, ...list.map((d) => d.total))
  return (
    <div className="flex min-h-0 flex-1 items-end justify-between gap-3 pt-2">
      {list.map((d, i) => {
        const last = i === list.length - 1
        const h = d.total <= 0 ? 2 : Math.max(4, (d.total / max) * 100)
        return (
          <div key={d.label} className="flex h-full min-w-0 flex-1 flex-col items-center gap-1.5">
            {/* The bar grows from the floor; its value sits just above it. */}
            <span className="relative mt-5 w-full flex-1">
              <span
                className="absolute bottom-0 left-1/2 block w-7 -translate-x-1/2 rounded-md transition-[height] duration-700 ease-out"
                style={{ height: `${h}%`, background: last ? ACCENT.orange : ACCENT.blue }}
              />
              {d.total > 0 && (
                <span className="num absolute left-1/2 -translate-x-1/2 text-[11px] whitespace-nowrap opacity-75" style={{ bottom: `calc(${h}% + 4px)` }}>
                  {tokens(d.total)}
                </span>
              )}
            </span>
            <span className={`text-[11px] ${last ? 'font-semibold' : 'opacity-60'}`}>{d.label}</span>
          </div>
        )
      })}
    </div>
  )
}

export function DriveRows({ drives }: { drives: Drive[] }) {
  if (drives.length === 0) return <p className="m-auto text-[14px] opacity-60">暂无磁盘数据</p>
  return (
    <div className="mt-3 flex min-h-0 flex-col gap-3 overflow-y-auto">
      {drives.map((d) => (
        <div key={d.name} className="grid grid-cols-[40px_40px_minmax(0,1fr)_auto] items-center gap-3">
          <span className="num text-[15px] font-semibold">{d.name}</span>
          <span className="text-[11px] opacity-60">{d.kind || '—'}</span>
          <Bar value={d.total > 0 ? (100 * d.used) / d.total : null} color={ACCENT.blue} />
          <span className="num text-[13px]">
            {size(d.used)} <span className="opacity-55">/ {size(d.total)}</span>
          </span>
        </div>
      ))}
    </div>
  )
}
