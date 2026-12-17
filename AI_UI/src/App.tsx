import { useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react'

const paths = {
  brand: <><path d="M3 12h2l2.5-6 3 12 3-9 2.5 6 2-3H21" /></>,
  bluetooth: <path d="m7 7 10 10-5 4V3l5 4L7 17" />,
  gear: <><path d="m10 3-.6 2.3-2 .9-2.1-.9-2 3.4 1.7 1.5v3.6l-1.7 1.5 2 3.4 2.1-.9 2 .9.6 2.3h4l.6-2.3 2-.9 2.1.9 2-3.4-1.7-1.5v-3.6l1.7-1.5-2-3.4-2.1.9-2-.9L14 3z" /><circle cx="12" cy="12" r="3" /></>,
  close: <path d="m6 6 12 12M18 6 6 18" />,
  phone: <><rect x="7" y="2.5" width="10" height="19" rx="2.5" /><path d="M11 18h2" /></>,
  speaker: <><path d="M11 5 6 9H3v6h3l5 4zM15 9a4 4 0 0 1 0 6m2.8-8.8a8 8 0 0 1 0 11.6" /></>,
  chevron: <path d="m6 9 6 6 6-6" />,
  dots: <><circle cx="5" cy="12" r="1" /><circle cx="12" cy="12" r="1" /><circle cx="19" cy="12" r="1" /></>,
  check: <path d="m5 12 4 4L19 6" />,
  sun: <><circle cx="12" cy="12" r="4" /><path d="M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.5 1.5m11 11L19 19m0-14-1.5 1.5m-11 11L5 19" /></>,
  moon: <path d="M20.8 14A9 9 0 0 1 10 3.2 9 9 0 1 0 20.8 14z" />,
  screen: <><rect x="3" y="4" width="18" height="13" rx="2" /><path d="M8 21h8m-4-4v4" /></>,
  arrow: <path d="M7 17 17 7M7 7h10v10" />,
}

type IconName = keyof typeof paths
type Theme = 'System' | 'Light' | 'Dark'
type Popup = 'device' | 'output' | 'actions' | 'theme'

function Icon({ name, size = 20 }: { name: IconName; size?: number }) {
  return <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{paths[name]}</svg>
}

function Logo({ large = false }: { large?: boolean }) {
  return <span className={`${large ? 'size-11 rounded-[14px]' : 'size-8 rounded-[10px]'} grid shrink-0 place-items-center bg-[#6545d9] text-white shadow-[inset_0_1px_0_#ffffff45,0_3px_7px_#42249a28]`}><Icon name="brand" size={large ? 25 : 20} /></span>
}

const iconControl = 'grid size-11 shrink-0 cursor-pointer place-items-center rounded-xl text-muted transition-colors hover:bg-tint hover:text-accent disabled:cursor-not-allowed disabled:text-muted disabled:hover:bg-transparent'
const field = 'flex min-h-12 w-full cursor-pointer items-center gap-3 rounded-xl border border-line bg-panel px-3 text-left text-sm font-semibold text-ink transition-colors hover:border-accent'
const label = 'text-sm font-semibold tracking-[.035em] text-muted'
const phones = ['Redmi Note 8 Pro', 'Pixel 8']
const outputs = ['System default', 'Speakers (Realtek Audio)', 'Headphones (USB Audio)']
const themes: { name: Theme; icon: IconName }[] = [{ name: 'System', icon: 'screen' }, { name: 'Light', icon: 'sun' }, { name: 'Dark', icon: 'moon' }]

function PopupPanel({ id, children, right = false, above = false }: { id: Popup; children: ReactNode; right?: boolean; above?: boolean }) {
  return <div id={`popup-${id}`} role="group" aria-label={`${id} options`} className={`absolute z-30 max-h-56 min-w-42 overflow-auto rounded-xl border border-line bg-panel p-1.5 shadow-[0_12px_28px_#20144030] ${above ? 'bottom-[calc(100%+6px)]' : 'top-[calc(100%+6px)]'} ${right ? 'right-0' : 'inset-x-0'}`}>{children}</div>
}

function Option({ children, selected, onClick }: { children: ReactNode; selected?: boolean; onClick: () => void }) {
  return <button type="button" aria-pressed={selected} onClick={onClick} className="flex min-h-11 w-full cursor-pointer items-center gap-2 rounded-lg px-2.5 text-left text-sm font-medium text-ink hover:bg-tint">
    <span className="flex min-w-0 flex-1 items-center gap-2">{children}</span>{selected && <span className="shrink-0 text-accent"><Icon name="check" size={17} /></span>}
  </button>
}

function SignalArt({ connected, enabled }: { connected: boolean; enabled: boolean }) {
  const heights = [4, 7, 5, 13, 9, 20, 32, 15, 26, 47, 32, 18, 37, 53, 31, 22, 40, 27, 13, 22, 11, 8, 12, 5, 6, 4, 3]
  return <div className="relative isolate flex min-h-39 flex-col items-center justify-center overflow-hidden rounded-[18px] border border-line/80 bg-tint px-3 py-4 sm:px-6">
    <div aria-hidden="true" className="pointer-events-none absolute inset-0 -z-10 bg-[radial-gradient(ellipse_at_50%_18%,var(--art-glow),transparent_72%),radial-gradient(circle,var(--art-dot)_1px,transparent_1px)] bg-[size:100%_100%,12px_12px] [mask-image:linear-gradient(black,transparent_115%)]" />
    <div className="flex w-full max-w-[370px] items-center justify-center">
      {[{ name: 'Phone', icon: 'phone' }, { name: 'This PC', icon: 'screen' }].map(({ name, icon }, index) => (
        <div key={name} className={`flex w-[63px] shrink-0 flex-col items-center gap-2 sm:w-[78px] ${index ? 'order-3' : 'order-1'}`}>
          <span className="grid size-12 place-items-center rounded-[14px] border border-line bg-panel text-accent shadow-[0_3px_8px_#5034a112] sm:size-14"><Icon name={icon as IconName} size={24} /></span>
          <span className="text-sm font-medium text-ink">{name}</span>
        </div>
      ))}
      <svg aria-hidden="true" className={`order-2 -mt-7 h-14 min-w-0 flex-1 ${connected ? 'text-accent' : 'text-muted'}`} viewBox="0 0 220 56" fill="none">
        <path d="M0 28h220" stroke="currentColor" strokeOpacity=".36" strokeDasharray="2 4" />
        {heights.map((height, i) => { const h = connected ? height : 3; return <path key={i} d={`M${12 + i * 7.5} ${28 - h / 2}v${h}`} stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" opacity={.48 + .52 * (1 - Math.abs(i - 13) / 13)} /> })}
      </svg>
    </div>
    <span className={`mt-3 inline-flex items-center gap-2 rounded-full border px-2.5 py-1 text-xs font-semibold ${connected ? 'border-good/25 bg-good-bg text-good' : 'border-line bg-panel text-muted'}`}>
      <span className="size-1.5 rounded-full bg-current" />{connected ? 'Bridge connected' : enabled ? 'Ready to connect' : 'Bridge disabled'}
    </span>
  </div>
}

export default function App() {
  const [theme, setTheme] = useState<Theme>('System')
  const [systemDark, setSystemDark] = useState(() => window.matchMedia('(prefers-color-scheme: dark)').matches)
  const [enabled, setEnabled] = useState(true)
  const [connected, setConnected] = useState(true)
  const [paired, setPaired] = useState(phones)
  const [device, setDevice] = useState<string | null>(phones[0])
  const [output, setOutput] = useState(outputs[0])
  const [volume, setVolume] = useState(72)
  const [settings, setSettings] = useState(false)
  const [minimized, setMinimized] = useState(false)
  const [popup, setPopup] = useState<Popup | null>(null)
  const [notice, setNotice] = useState('')
  const [clip, setClip] = useState('inset(0 round 24px)')
  const card = useRef<HTMLElement>(null)
  const gear = useRef<HTMLButtonElement>(null)
  const returnGear = useRef<HTMLButtonElement>(null)
  const restore = useRef<HTMLButtonElement>(null)
  const bt = useRef<HTMLButtonElement>(null)
  const popupTrigger = useRef<HTMLElement | null>(null)
  const lockUntil = useRef(0)
  const dark = theme === 'Dark' || (theme === 'System' && systemDark)
  const btLabel = !enabled ? 'Bluetooth bridge disabled' : connected ? `Bluetooth bridge connected to ${device}` : 'Bluetooth bridge enabled'

  useEffect(() => {
    const query = window.matchMedia('(prefers-color-scheme: dark)')
    const update = () => setSystemDark(query.matches)
    query.addEventListener('change', update)
    return () => query.removeEventListener('change', update)
  }, [])

  useLayoutEffect(() => {
    if (minimized || !card.current || !gear.current) return
    const updateOrigin = () => {
      if (!card.current || !gear.current) return
      const bounds = card.current.getBoundingClientRect()
      const anchor = gear.current.getBoundingClientRect()
      setClip(`inset(${anchor.top - bounds.top - 1}px ${bounds.right - anchor.right - 1}px ${bounds.bottom - anchor.bottom - 1}px ${anchor.left - bounds.left - 1}px round 12px)`)
    }
    updateOrigin()
    const observer = new ResizeObserver(updateOrigin)
    observer.observe(card.current)
    return () => observer.disconnect()
  }, [minimized])

  useEffect(() => {
    if (!popup) return
    const panel = document.getElementById(`popup-${popup}`)
    panel?.querySelector<HTMLElement>('button, [tabindex]')?.focus()
    const dismiss = (event: PointerEvent) => {
      if (event.target instanceof Node && !panel?.contains(event.target) && !popupTrigger.current?.contains(event.target)) setPopup(null)
    }
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        event.stopPropagation()
        setPopup(null)
        popupTrigger.current?.focus()
      }
      if (!['ArrowUp', 'ArrowDown', 'Home', 'End'].includes(event.key)) return
      const options = Array.from(panel?.querySelectorAll<HTMLButtonElement>('button') ?? [])
      if (!options.length || !panel?.contains(document.activeElement)) return
      const current = options.findIndex(option => option === document.activeElement)
      const next = event.key === 'Home' ? 0 : event.key === 'End' ? options.length - 1 : (current + (event.key === 'ArrowDown' ? 1 : -1) + options.length) % options.length
      event.preventDefault()
      options[next]?.focus()
    }
    document.addEventListener('pointerdown', dismiss)
    document.addEventListener('keydown', onKey)
    return () => {
      document.removeEventListener('pointerdown', dismiss)
      document.removeEventListener('keydown', onKey)
    }
  }, [popup])

  function togglePopup(type: Popup, trigger: HTMLElement) {
    popupTrigger.current = trigger
    setPopup(current => current === type ? null : type)
  }

  function choose(action: () => void) {
    action()
    setPopup(null)
    popupTrigger.current?.focus()
  }

  function toggleSettings() {
    if (performance.now() < lockUntil.current || !gear.current || !card.current) return
    const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches
    lockUntil.current = performance.now() + (reduce ? 0 : 300)
    setPopup(null)
    setSettings(!settings)
    requestAnimationFrame(() => (settings ? gear.current : returnGear.current)?.focus())
  }

  function connect(phone: string) {
    setDevice(phone)
    setEnabled(true)
    setConnected(true)
    setNotice('')
  }

  function forget() {
    if (!device) { setNotice('No phone is selected.'); return }
    setPaired(paired.filter(phone => phone !== device))
    setNotice(`${device} was removed from this preview.`)
    setDevice(null)
    setConnected(false)
  }

  function reset() {
    setOutput(outputs[0])
    setVolume(72)
    setTheme('System')
    setNotice('Preview settings reset.')
  }

  async function copyDiagnostics() {
    try {
      await navigator.clipboard.writeText(`AudioBridge design preview\nBridge: ${enabled ? 'enabled' : 'disabled'}\nConnected: ${connected ? device : 'no'}\nOutput: ${output}\nPhone volume: ${volume}%`)
      setNotice('Preview diagnostics copied.')
    } catch {
      setNotice('Clipboard unavailable in this preview.')
    }
  }

  function minimize() {
    setPopup(null)
    setMinimized(true)
    requestAnimationFrame(() => restore.current?.focus())
  }

  const tool = (title: string) => ({ title, 'aria-label': title })
  const popupState = (id: Popup) => ({ 'aria-expanded': popup === id, 'aria-controls': popup === id ? `popup-${id}` : undefined })

  return (
    <div data-theme={dark ? 'dark' : 'light'} className="relative isolate flex min-h-dvh flex-col overflow-x-clip bg-canvas font-sans text-ink">
      <div aria-hidden="true" className="pointer-events-none absolute inset-0 -z-10 bg-[radial-gradient(ellipse_at_50%_47%,var(--canvas-glow),transparent_66%)]" />
      <div aria-hidden="true" className="pointer-events-none absolute inset-0 -z-10 bg-[linear-gradient(to_right,var(--grid)_1px,transparent_1px),linear-gradient(to_bottom,var(--grid)_1px,transparent_1px)] bg-[size:48px_48px] bg-center [mask-image:radial-gradient(ellipse_at_center,black_12%,transparent_72%)]" />

      <header className="flex min-h-18 flex-wrap items-center justify-between gap-2 border-b border-line/70 px-4 py-2 sm:px-10 lg:px-13">
        <div className="flex items-center gap-2.5"><Logo /><span className="text-[15px] font-bold tracking-[-.02em]">AudioBridge</span><span aria-hidden="true" className="mx-1 hidden h-4 w-px bg-line sm:block" /><span className="hidden text-sm font-medium text-muted sm:block">Design preview</span></div>
        <div className="relative z-40">
          <button type="button" {...tool(`Appearance: ${theme}`)} {...popupState('theme')} onClick={event => togglePopup('theme', event.currentTarget)} className="flex min-h-11 cursor-pointer items-center gap-2 rounded-xl border border-line bg-panel px-3 text-sm font-medium text-muted hover:text-accent"><Icon name={themes.find(item => item.name === theme)!.icon} size={16} />{theme}<Icon name="chevron" size={14} /></button>
          {popup === 'theme' && <PopupPanel id="theme" right>{themes.map(({ name, icon }) => <Option key={name} selected={name === theme} onClick={() => choose(() => setTheme(name))}><Icon name={icon} size={16} />{name}</Option>)}</PopupPanel>}
        </div>
      </header>

      <main className="flex flex-1 flex-col items-center justify-center px-4 py-10 sm:py-14">
        <div className="mb-5 flex items-center gap-3 text-center text-xs font-bold tracking-[.18em] text-accent uppercase"><span className="h-px w-5 bg-accent/40" /> Windows desktop utility <span className="h-px w-5 bg-accent/40" /></div>
        {minimized ? <section className="grid min-h-[415px] w-full max-w-[500px] place-items-center rounded-3xl border border-line bg-panel p-6 text-center shadow-[0_24px_75px_var(--card-shadow)]">
          <div className="flex flex-col items-center gap-3"><Logo large /><h1 className="text-2xl font-bold tracking-tight">AudioBridge is in the tray</h1><p className="text-sm text-muted">{connected ? 'Your simulated bridge stays connected.' : 'Your bridge state is unchanged.'}</p><button ref={restore} type="button" title="Restore the preview window" className="mt-2 flex min-h-11 cursor-pointer items-center gap-2 rounded-xl bg-accent px-4 text-sm font-semibold text-accent-on" onClick={() => { setMinimized(false); requestAnimationFrame(() => (settings ? returnGear.current : bt.current)?.focus()) }}>Open AudioBridge <Icon name="arrow" size={16} /></button></div>
        </section> : <section ref={card} aria-label="AudioBridge window" onKeyDown={event => { if (event.key === 'Escape' && settings && !popup) toggleSettings() }} className="relative w-full max-w-[500px] rounded-[24px] border border-line bg-panel shadow-[inset_0_1px_0_var(--glass),0_24px_75px_var(--card-shadow),0_3px_10px_#33245710]">
          <div inert={settings} className={`transition-opacity duration-200 ${settings ? 'opacity-0' : 'opacity-100'}`}>
            <div className="flex min-h-[82px] items-center justify-between gap-1 px-3 py-4 sm:px-5">
              <div className="flex min-w-0 items-center gap-2.5 sm:gap-3"><span className="hidden min-[365px]:block"><Logo large /></span><div className="min-w-0"><h1 className="text-[19px] leading-tight font-bold tracking-[-.035em] sm:text-[22px]">AudioBridge</h1><p className="hidden text-sm font-medium text-muted min-[440px]:block">Bluetooth audio receiver</p></div></div>
              <div className="flex shrink-0 items-center gap-0.5 sm:gap-1">
                <button ref={bt} type="button" {...tool(btLabel)} aria-pressed={enabled} className={`${iconControl} ${enabled ? 'bg-tint !text-accent' : ''}`} onClick={() => { setEnabled(!enabled); if (enabled) setConnected(false); setNotice('') }}><Icon name="bluetooth" /></button>
                <button ref={gear} type="button" {...tool('Open settings')} aria-expanded={settings} className={iconControl} onClick={toggleSettings}><Icon name="gear" /></button>
                <button type="button" {...tool('Minimize to tray')} className={iconControl} onClick={minimize}><Icon name="close" size={19} /></button>
              </div>
            </div>

            <div className="px-3 pb-5 sm:px-5">
              <SignalArt connected={connected} enabled={enabled} />
              <div className="mt-3 flex items-center justify-between">
                <span className={label}>Paired device</span>
                <div className="relative">
                  <button id="device-actions" type="button" {...tool('Device actions')} {...popupState('actions')} className={iconControl} onClick={event => togglePopup('actions', event.currentTarget)}><Icon name="dots" size={18} /></button>
                  {popup === 'actions' && <PopupPanel id="actions" right>{[{ name: 'Forget device', action: forget }, { name: 'Copy diagnostics', action: copyDiagnostics }, { name: 'Reset settings', action: reset }].map(item => <Option key={item.name} onClick={() => choose(item.action)}>{item.name}</Option>)}</PopupPanel>}
                </div>
              </div>
              <div className="flex items-center gap-2">
                <div className="relative min-w-0 flex-1">
                  <button type="button" {...tool(device ? `Paired device: ${device}` : 'Select a paired device')} {...popupState('device')} className={field} onClick={event => togglePopup('device', event.currentTarget)} onContextMenu={event => { event.preventDefault(); const trigger = document.getElementById('device-actions'); if (trigger) togglePopup('actions', trigger) }}>
                    <span className="grid size-7 shrink-0 place-items-center rounded-lg bg-tint text-accent"><Icon name="phone" size={16} /></span><span className="min-w-0 flex-1 break-words">{device ?? 'No device selected'}</span><span className="text-muted"><Icon name="chevron" size={16} /></span>
                  </button>
                  {popup === 'device' && <PopupPanel id="device">{paired.length ? paired.map(phone => <Option key={phone} selected={phone === device && connected} onClick={() => choose(() => connect(phone))}><Icon name="phone" size={16} />{phone}</Option>) : <p tabIndex={0} className="p-2 text-sm text-muted">No paired devices in this session.</p>}</PopupPanel>}
                </div>
                <button type="button" {...tool('Disconnect phone')} className={`${iconControl} !size-12 border border-line bg-panel`} disabled={!connected} onClick={() => { setConnected(false); setNotice('Phone disconnected. The bridge is still enabled.') }}><Icon name="close" size={16} /></button>
              </div>
            </div>

            <div className="flex min-h-13 flex-wrap items-center justify-between gap-2 rounded-b-[24px] border-t border-line bg-subtle px-3 py-2.5 text-sm text-muted sm:px-5">
              <div className="flex min-w-0 items-center gap-2"><span className="shrink-0"><Icon name="speaker" size={17} /></span><span className="min-w-0 break-words">{output}</span></div>
              <span className="inline-flex items-center gap-1.5 font-medium"><span className={`size-1.5 rounded-full ${enabled ? 'bg-good' : 'bg-muted'}`} />{enabled ? 'Bridge enabled' : 'Bridge disabled'}</span>
            </div>
          </div>

          <div inert={!settings} aria-hidden={!settings} style={{ clipPath: settings ? 'inset(0 round 24px)' : clip }} className={`absolute inset-0 z-20 flex flex-col rounded-[24px] bg-panel transition-[clip-path,visibility] duration-300 ease-in-out ${settings ? 'visible' : 'pointer-events-none invisible'}`}>
            <div className={`flex min-h-0 flex-1 flex-col transition-opacity ${settings ? 'opacity-100 delay-[130ms] duration-[170ms]' : 'opacity-0 duration-100'}`}>
              <div className="flex min-h-[82px] items-center justify-between gap-1 px-3 py-4 sm:px-5">
                <div className="flex min-w-0 items-center gap-2.5 sm:gap-3"><Logo large /><div><h2 className="text-[21px] leading-tight font-bold tracking-tight">Settings</h2><p className="text-sm font-medium text-muted">Audio routing &amp; gain</p></div></div>
                <div className="flex shrink-0 gap-0.5 sm:gap-1">
                  <button ref={returnGear} type="button" {...tool('Close settings')} className={`${iconControl} bg-tint !text-accent`} onClick={toggleSettings}><Icon name="gear" /></button>
                  <button type="button" {...tool('Minimize to tray')} className={iconControl} onClick={minimize}><Icon name="close" size={19} /></button>
                </div>
              </div>
              <div className="flex-1 space-y-4 px-3 pb-4 sm:px-5">
                <div className="rounded-[18px] border border-line bg-tint px-4 pt-3 pb-2">
                  <div className="flex items-center justify-between gap-2"><label htmlFor="phone-volume" className="flex items-center gap-2 text-sm font-semibold"><span className="text-accent"><Icon name="speaker" size={19} /></span>Phone volume</label><output htmlFor="phone-volume" className="rounded-lg border border-line bg-panel px-2 py-1 text-sm font-bold text-accent tabular-nums">{volume}%</output></div>
                  <input id="phone-volume" title="Adjust bridged phone audio volume" className="h-11 w-full cursor-pointer accent-accent" type="range" min={0} max={100} value={volume} onChange={event => setVolume(Number(event.target.value))} />
                  <div className="-mt-1 flex justify-between text-xs font-medium text-muted"><span>0%</span><span>100%</span></div>
                </div>
                <div>
                  <div className={`mb-2 ${label}`}>Audio output</div>
                  <div className="relative">
                    <button type="button" {...tool(`Audio output: ${output}`)} {...popupState('output')} className={field} onClick={event => togglePopup('output', event.currentTarget)}><span className="grid size-7 shrink-0 place-items-center rounded-lg bg-tint text-accent"><Icon name="speaker" size={16} /></span><span className="min-w-0 flex-1 break-words">{output}</span><Icon name="chevron" size={16} /></button>
                    {popup === 'output' && <PopupPanel id="output" above>{outputs.map(item => <Option key={item} selected={output === item} onClick={() => choose(() => setOutput(item))}>{item}</Option>)}</PopupPanel>}
                  </div>
                  <p className="mt-2 text-sm text-muted">{output === outputs[0] ? 'Follows the default playback device in Windows.' : 'Routes phone audio to this playback device.'}</p>
                </div>
              </div>
              <div className="flex min-h-13 items-center gap-2 rounded-b-[24px] border-t border-line bg-subtle px-3 py-2 text-sm text-muted sm:px-5"><span className={`size-1.5 shrink-0 rounded-full ${connected ? 'bg-good' : 'bg-muted'}`} />{connected ? 'Phone stays connected while you adjust settings.' : 'Adjusting settings won’t change your connection.'}</div>
            </div>
          </div>
        </section>}

        <div className="mt-6 flex flex-wrap items-center justify-center gap-x-2 gap-y-1 text-center text-sm text-muted"><Icon name="screen" size={16} /><span>Interactive preview</span><span aria-hidden="true">·</span><span>No hardware connection</span></div>
        <div role="status" className="mt-2 min-h-5 max-w-[500px] text-center text-sm font-medium text-accent">{notice}</div>
      </main>
    </div>
  )
}
