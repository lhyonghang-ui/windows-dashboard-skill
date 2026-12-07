import { useEffect, useState, type CSSProperties, type PointerEvent } from 'react'
import { HugeiconsIcon } from '@hugeicons/react'
import { Cancel01Icon, MoreHorizontalIcon, PencilEdit02Icon } from '@hugeicons/core-free-icons'

import { GlassButton, GlassCard } from '@/components/liquid-glass'
import { GlassMenu, GlassMenuCheckboxItem, GlassMenuContent, GlassMenuItem, GlassMenuSeparator, GlassMenuTrigger } from '@/components/liquid-glass/glass-menu'

import { inHost, onHost, send, useHost } from './bridge'
import { pct, rate, rpm, temp, tokens, watt } from './format'
import { ACCENT, Bar, Dial, DriveRows, Metric, QuotaCard, SmallRing, Sparkline, TokenBars, Widget } from './parts'
import { PROVIDERS, QuotaDialog } from './QuotaDialog'

/** Presses on these do their own thing; a press anywhere else moves the window. */
const INTERACTIVE = 'button, input, label, a, select, textarea, [role="menu"], [role="menuitem"], [role="dialog"], [data-no-drag]'

// The Card demo of liquidglass.onemorethink.dev: two rows of colour slide behind the glass and the
// rims bend them as they pass. Here only one band, under the AI quota cards (which are `live`).
const colours = ['#0a84ff', '#ff6b3d', '#30d158', '#ff375f', '#ffd60a', '#bf5af2']

function Row({ shift, seconds, reverse = false, paused }: { shift: number; seconds: number; reverse?: boolean; paused: boolean }) {
  const pills = [...colours, ...colours].map((_, i) => colours[(i + shift) % colours.length])
  return (
    // Two identical halves slide by exactly one half, on the kit's own marquee (it stops under reduced motion).
    <div
      data-glass-marquee
      className="flex w-max"
      style={
        {
          '--glass-marquee-duration': `${seconds}s`,
          animationDirection: reverse ? 'reverse' : undefined,
          animationPlayState: paused ? 'paused' : undefined,
        } as CSSProperties
      }
    >
      {[0, 1].map((half) => (
        <div key={half} className="flex gap-3 pr-3">
          {pills.map((colour, i) => (
            <span key={i} className="h-12 w-24 shrink-0 rounded-full" style={{ background: colour }} />
          ))}
        </div>
      ))}
    </div>
  )
}

// The rows fade in at both sides through a mask: clear at the edges, solid from 10% in.
const FADE = `url("data:image/svg+xml,${encodeURIComponent(
  '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 1" preserveAspectRatio="none"><linearGradient id="f"><stop offset="0" stop-opacity="0"/><stop offset=".1"/><stop offset=".9"/><stop offset="1" stop-opacity="0"/></linearGradient><rect width="100" height="1" fill="url(#f)"/></svg>',
)}")`
const fade: CSSProperties = { maskImage: FADE, WebkitMaskImage: FADE, maskSize: '100% 100%', WebkitMaskSize: '100% 100%', maskRepeat: 'no-repeat', WebkitMaskRepeat: 'no-repeat' }

function Backdrop({ paused }: { paused: boolean }) {
  return (
    <div aria-hidden className="pointer-events-none absolute inset-0 overflow-hidden bg-[#ececf0]">
      {/* Centred on the quota row (top 408, 128 tall). */}
      <div className="absolute inset-x-0 top-[418px] flex flex-col gap-3 overflow-hidden" style={fade}>
        <Row shift={0} seconds={40} paused={paused} />
        <Row shift={3} seconds={48} reverse paused={paused} />
      </div>
    </div>
  )
}

/**
 * Whether the colour band should move: only while the pointer is over the window and the page is
 * shown. Still, the cards stop redrawing every frame, so an idle dashboard costs (almost) no GPU.
 */
function useMotion() {
  const [hovered, setHovered] = useState(false)
  const [shown, setShown] = useState(() => document.visibilityState === 'visible')
  useEffect(() => {
    const over = () => setHovered(true)
    const out = (event: MouseEvent) => {
      if (!event.relatedTarget) setHovered(false) // left the window, not just one element
    }
    const visibility = () => setShown(document.visibilityState === 'visible')
    document.addEventListener('mouseover', over)
    document.addEventListener('mouseout', out)
    document.addEventListener('visibilitychange', visibility)
    return () => {
      document.removeEventListener('mouseover', over)
      document.removeEventListener('mouseout', out)
      document.removeEventListener('visibilitychange', visibility)
    }
  }, [])
  return hovered && shown
}

export default function App() {
  const snap = useHost('snapshot')
  const settings = useHost('settings')
  const [now, setNow] = useState(() => Date.now())
  const [editing, setEditing] = useState(false)
  const [menuOpen, setMenuOpen] = useState(false)
  const motion = useMotion()

  // Once the first real readings are rendered, the host may show the window (it stays hidden until then).
  const loaded = snap !== null && snap.status !== '正在读取'
  const [painted, setPainted] = useState(false)
  useEffect(() => {
    if (!loaded || painted) return
    setPainted(true)
    // After this render is committed, not before.
    setTimeout(() => send({ type: 'painted' }), 0)
  }, [loaded, painted])

  useEffect(() => {
    send({ type: 'ready' })
    const id = setInterval(() => setNow(Date.now()), 1000)
    const off = onHost((m) => {
      if (m.type === 'openQuotaEditor') setEditing(true)
    })
    return () => {
      clearInterval(id)
      off()
    }
  }, [])

  // While a dialog or menu is open the host must not fold the window away.
  useEffect(() => send({ type: 'busy', busy: editing || menuOpen }), [editing, menuOpen])

  function startDrag(event: PointerEvent) {
    if (event.button !== 0 || (event.target as Element).closest(INTERACTIVE)) return
    send({ type: 'dragStart' })
  }

  const hw = snap?.hardware
  const act = snap?.activity
  const clock = snap ? new Date(snap.clock) : new Date(now)
  const memText = hw?.memoryUsed != null && hw.memoryTotal != null ? `${hw.memoryUsed.toFixed(1)} / ${hw.memoryTotal.toFixed(1)} GB` : '—'
  const fan = hw?.fans[0]
  // CPU temperature and power need administrator rights; offer them only when that is what is missing.
  const needsAdmin = settings?.elevated === false && hw?.cpuTemp == null && hw?.cpuPower == null

  return (
    <div className="relative size-full overflow-hidden" onPointerDown={startDrag}>
      <Backdrop paused={!motion} />
      <main className="relative flex size-full flex-col gap-3 p-6">
        {/* Header: one 48 px row. */}
        <header className="flex h-12 shrink-0 items-center gap-3">
          <GlassCard className="flex h-12 items-center gap-2.5 rounded-full px-5">
            <span className="size-2.5 rounded-full" style={{ background: ACCENT.lime }} />
            <h1 className="text-[17px] font-semibold tracking-[-0.01em]">桌面仪表盘</h1>
          </GlassCard>
          <GlassCard className="flex h-12 items-center gap-3 rounded-full px-5">
            <span className="num text-[17px] font-semibold tracking-[-0.01em]">{clock.toLocaleTimeString('zh-CN', { hour12: false })}</span>
            <span className="text-[13px] opacity-65">
              {clock.toLocaleDateString('zh-CN', { month: 'long', day: 'numeric', weekday: 'short' })} · {snap?.status ?? '正在读取'}
            </span>
          </GlassCard>
          <div className="flex-1" />
          <GlassButton size="lg" icon={<HugeiconsIcon icon={PencilEdit02Icon} />} onClick={() => setEditing(true)}>
            录入额度
          </GlassButton>
          <GlassMenu onOpenChange={(open: boolean) => setMenuOpen(open)}>
            <GlassMenuTrigger aria-label="窗口设置" className="w-12 px-0">
              <HugeiconsIcon icon={MoreHorizontalIcon} />
            </GlassMenuTrigger>
            <GlassMenuContent side="bottom" align="end">
              <GlassMenuCheckboxItem value="topMost" checked={settings?.topMost ?? false} onCheckedChange={(v: boolean) => send({ type: 'setting', key: 'topMost', value: v })}>
                始终置顶
              </GlassMenuCheckboxItem>
              <GlassMenuCheckboxItem
                value="clickThrough"                checked={settings?.clickThrough ?? false}
                disabled={!settings?.clickThroughAvailable}
                onCheckedChange={(v: boolean) => send({ type: 'setting', key: 'clickThrough', value: v })}
              >
                鼠标穿透（Ctrl+Alt+M 切换）
              </GlassMenuCheckboxItem>
              <GlassMenuCheckboxItem value="autoStart" checked={settings?.autoStart ?? false} onCheckedChange={(v: boolean) => send({ type: 'setting', key: 'autoStart', value: v })}>
                开机启动（以管理员权限）
              </GlassMenuCheckboxItem>
              {settings?.elevated === false && (
                <GlassMenuItem onClick={() => send({ type: 'restartElevated' })}>以管理员身份重启</GlassMenuItem>
              )}
              <GlassMenuSeparator />
              <GlassMenuItem onClick={() => send({ type: 'dockRight' })}>吸附到右上方</GlassMenuItem>
              <GlassMenuItem onClick={() => setEditing(true)}>录入 AI 额度</GlassMenuItem>
              <GlassMenuSeparator />
              <GlassMenuItem destructive onClick={() => send({ type: 'close' })}>
                退出
              </GlassMenuItem>
            </GlassMenuContent>
          </GlassMenu>
          <GlassButton size="lg" aria-label="退出" className="w-12 px-0" icon={<HugeiconsIcon icon={Cancel01Icon} />} onClick={() => send({ type: 'close' })} />
        </header>

        {/* Hardware: the CPU across two rows, four panels beside it. */}
        <section className="grid shrink-0 grid-cols-[400px_1fr_1fr] grid-rows-[150px_150px] gap-3">
          <Widget title="CPU" className="row-span-2" aside={<span className="text-[12px] opacity-60">处理器</span>}>
            <div className="relative mx-auto -mt-1">
              <Dial value={hw?.cpuLoad ?? null} />
              <div className="absolute inset-0 flex flex-col items-center justify-center">
                <span className="num text-[52px] leading-none font-light tracking-[-0.04em]">{pct(hw?.cpuLoad)}</span>
                <span className="mt-1 text-[12px] opacity-60">占用</span>
              </div>
            </div>
            <div className="mt-auto flex items-end justify-between gap-4">
              <div className="flex flex-col gap-1">
                <span className="text-[11px] opacity-55">最近 1 分钟</span>
                <Sparkline values={snap?.cpuHistory ?? []} width={150} />
              </div>
              {needsAdmin ? (
                <GlassButton size="sm" title="温度和功耗需要管理员权限，Windows 会先询问一次" onClick={() => send({ type: 'restartElevated' })}>
                  显示温度和功耗
                </GlassButton>
              ) : (
                <div className="flex gap-5">
                  <div className="flex flex-col items-end">
                    <span className="text-[11px] opacity-55">温度</span>
                    <span className="num text-[17px] font-medium">{temp(hw?.cpuTemp)}</span>
                  </div>
                  <div className="flex flex-col items-end">
                    <span className="text-[11px] opacity-55">功耗</span>
                    <span className="num text-[17px] font-medium">{watt(hw?.cpuPower)}</span>
                  </div>
                </div>
              )}
            </div>
          </Widget>

          <Widget title="显卡" aside={<span className="num text-[24px] font-light tracking-[-0.03em]">{pct(hw?.gpuLoad)}</span>}>
            <div className="mt-auto flex items-center gap-4">
              <SmallRing value={hw?.gpuLoad ?? null} color={ACCENT.blue} />
              <div className="flex flex-1 flex-col gap-1">
                <Metric label="温度" value={temp(hw?.gpuTemp)} />
                <Metric label="显存" value={pct(hw?.gpuMemory)} />
                <Metric label="风扇" value={rpm(hw?.gpuFan)} />
              </div>
            </div>
          </Widget>

          <Widget title="内存" aside={<span className="num text-[24px] font-light tracking-[-0.03em]">{pct(hw?.memoryLoad)}</span>}>
            <div className="mt-auto flex flex-col gap-2.5">
              <Bar value={hw?.memoryLoad} color={ACCENT.lime} className="h-2" />
              <Metric label="已用" value={memText} />
              <Metric label={fan ? fan.name : '风扇'} value={rpm(fan?.rpm)} />
            </div>
          </Widget>

          <Widget title="磁盘读写" aside={<span className="num text-[24px] font-light tracking-[-0.03em]">{pct(hw?.diskLoad)}</span>}>
            <div className="mt-auto flex flex-col gap-2.5">
              <Bar value={hw?.diskLoad} color={ACCENT.blue} className="h-2" />
              <Metric label="读取" value={rate(hw?.diskRead)} />
              <Metric label="写入" value={rate(hw?.diskWrite)} />
            </div>
          </Widget>

          <Widget title="网络" aside={<span className="truncate text-[12px] opacity-60">{act?.network || '—'}</span>}>
            <div className="mt-auto grid grid-cols-2 gap-4">
              <div className="flex flex-col gap-1">
                <span className="text-[12px] opacity-60">↓ 下载</span>
                <span className="num text-[26px] leading-none font-light tracking-[-0.03em]">{rate(act?.down)}</span>
              </div>
              <div className="flex flex-col gap-1">
                <span className="text-[12px] opacity-60">↑ 上传</span>
                <span className="num text-[26px] leading-none font-light tracking-[-0.03em]">{rate(act?.up)}</span>
              </div>
            </div>
          </Widget>
        </section>

        {/* AI quotas. */}
        <section aria-label="AI 额度" className="grid shrink-0 grid-cols-4 gap-3">
          {PROVIDERS.map((name) => (
            <QuotaCard key={name} name={name} quota={snap?.quotas.find((q) => q.name === name)} now={now} live={motion} />
          ))}
        </section>

        {/* Codex tokens and the drives fill what is left. */}
        <section className="grid min-h-0 flex-1 grid-cols-[1fr_1fr] gap-3">
          <Widget
            title="Codex 近 7 天 Token"
            aside={
              snap?.codex.available ? (
                <span className="text-[12px] opacity-65">
                  今天 <span className="num font-medium opacity-100">{tokens(snap.codex.todayTotal)}</span> · 当前会话{' '}
                  <span className="num font-medium">{tokens(snap.codex.currentTotal)}</span>
                </span>
              ) : null
            }
          >
            {snap?.codex.available ? <TokenBars days={snap.codex.sevenDays} /> : <p className="m-auto text-[14px] opacity-60">没有找到 Codex 本机记录</p>}
          </Widget>
          <Widget
            title="磁盘容量"
            aside={
              act ? (
                <span className="num text-[12px] opacity-65">
                  {pct(act.diskTotal > 0 ? (100 * act.diskUsed) / act.diskTotal : null)} 已用
                </span>
              ) : null
            }
          >
            <DriveRows drives={act?.drives ?? []} />
          </Widget>
        </section>
      </main>

      <QuotaDialog open={editing} onOpenChange={setEditing} manual={snap?.manual ?? {}} />
      {!inHost && <span className="pointer-events-none absolute right-3 bottom-1.5 text-[10px] opacity-35">预览模式 · 示例数据</span>}
    </div>
  )
}
