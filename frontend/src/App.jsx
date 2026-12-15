import React, { useEffect, useMemo, useRef, useState } from 'react'
import {
  Activity, AppWindow, ArrowDownRight, ArrowRight, ArrowUpRight, AudioWaveform,
  ChevronDown, ChevronRight, CircleHelp, Command, Copy, Cpu, Disc3, Download, ExternalLink, Gauge, HardDrive,
  Layers3, MemoryStick, MonitorCog, Network, PackageCheck, PackageOpen, PanelLeftClose,
  PanelLeftOpen, RefreshCw, Search, Settings2, ShieldCheck, Sparkles, Store, Trash2,
  Wrench, X, FlaskConical, Usb, RotateCcw
} from 'lucide-react'

const navGroups = [
  { label: 'СИСТЕМА', items: [
    { id: 'Информация', name: 'Сводка', icon: Layers3 },
    { id: 'Производительность', name: 'Производительность', icon: Gauge },
    { id: 'Приватность', name: 'Приватность', icon: ShieldCheck },
    { id: 'Службы', name: 'Службы Windows', icon: Activity },
    { id: 'Интерфейс', name: 'Интерфейс Windows', icon: Settings2 },
  ]},
  { label: 'ОБОРУДОВАНИЕ', items: [
    { id: 'Диск', name: 'Накопители', icon: HardDrive },
    { id: 'AMD GPU', name: 'AMD GPU', icon: MonitorCog },
    { id: 'NVIDIA GPU', name: 'NVIDIA GPU', icon: MonitorCog },
    { id: 'Сеть & Пинг', name: 'Сеть', icon: Network },
  ]},
  { label: 'ОБСЛУЖИВАНИЕ', items: [
    { id: 'Приложения', name: 'Приложения', icon: AppWindow },
    { id: 'Автозагрузка', name: 'Автозагрузка', icon: Activity },
    { id: 'Драйверы', name: 'Драйверы', icon: MonitorCog },
    { id: 'Обновления', name: 'Обновления', icon: ArrowDownRight },
  ]},
  { label: 'ИНСТРУМЕНТЫ', items: [
    { id: 'Бенчмарк', name: 'Бенчмарк', icon: AudioWaveform },
    { id: 'Экспериментальное', name: 'Экспериментальное', icon: FlaskConical },
    { id: 'Починка', name: 'Починка игр и приложений', icon: Wrench },
    { id: 'Developer', name: 'Среда разработки', icon: Command },
    { id: 'Настройки', name: 'Настройки', icon: Settings2 },
  ]},
]

const fallback = {
  version: '0.9.4.1', selectedCategory: 'Информация', health: null, healthText: 'Собираю данные системы',
  cpu: null, ram: null, ramDetails: '—', cpuName: 'Определяется…', osName: 'Windows', osBuild: '',
  threads: 0, totalRam: 'RAM —', osArchitecture: '—',
  systemManufacturer: 'Производитель не определён', systemModel: 'Модель не определена',
  motherboard: 'Материнская плата не определена', biosVersion: 'BIOS не определён',
  gpuName: 'Проверка адаптера…', gpuVendor: '', gpuType: 'Тип не определён',
  gpuMemory: 'VRAM не определена', gpuDriverVersion: 'Драйвер не определён', systemDrive: null,
  drives: [], activeTweaks: 0, disabledServices: 0,
  cpuHistory: [], ramHistory: [],
  status: 'Подключение к системному ядру', systemReady: false,
}

function send(kind, payload = {}) {
  const host = window.chrome?.webview
  if (host) host.postMessage({ type: kind, ...payload })
}

function useDesktopBridge() {
  const [state, setState] = useState(fallback)
  useEffect(() => {
    const host = window.chrome?.webview
    if (!host) {
      setState(s => ({ ...s, systemReady: true, status: 'Режим предпросмотра — нет соединения с Windows' }))
      return
    }
    const onMessage = e => {
      if (e.data?.type === 'snapshot') setState(s => ({ ...s, ...e.data.payload }))
      if (e.data?.type === 'patch') setState(s => ({ ...s, ...e.data.payload }))
      if (e.data?.type === 'diskProgress') setState(s => ({ ...s, disk: { ...s.disk, ...e.data.payload.disk } }))
      if (e.data?.type === 'toast') setState(s => ({ ...s, toast: { id: e.data.id, message: e.data.message, kind: e.data.kind || 'info', duration: e.data.duration || 5000 } }))
    }
    host.addEventListener('message', onMessage)
    send('ready')
    // Full snapshots include disk trees, installed apps and audit history.
    // Poll less often; explicit actions and navigation still request an immediate snapshot.
    const timer = window.setInterval(() => send('snapshot'), 3000)
    return () => { host.removeEventListener('message', onMessage); window.clearInterval(timer) }
  }, [])
  return state
}

function useAmbientField() {
  const ref = useRef(null)
  useEffect(() => {
    const el = ref.current
    if (!el) return
    let frame = 0
    let point = { x: 0.72, y: 0.24 }
    let target = point
    const move = e => {
      const r = el.getBoundingClientRect()
      target = { x: (e.clientX - r.left) / r.width, y: (e.clientY - r.top) / r.height }
      if (!frame) frame = requestAnimationFrame(draw)
    }
    function draw() {
      frame = 0
      point = { x: point.x + (target.x - point.x) * 0.09, y: point.y + (target.y - point.y) * 0.09 }
      el.style.setProperty('--px', `${point.x * 100}%`)
      el.style.setProperty('--py', `${point.y * 100}%`)
      if (Math.abs(point.x - target.x) + Math.abs(point.y - target.y) > 0.002) frame = requestAnimationFrame(draw)
    }
    el.addEventListener('pointermove', move, { passive: true })
    return () => { el.removeEventListener('pointermove', move); if (frame) cancelAnimationFrame(frame) }
  }, [])
  return ref
}

function WindowButton({ title, children, action, danger }) {
  return <button className={`window-btn ${danger ? 'window-close' : ''}`} title={title} onClick={() => send('window', { action })}>{children}</button>
}

function App() {
  const data = useDesktopBridge()
  const ambientRef = useAmbientField()
  const [active, setActive] = useState('Информация')
  const [collapsed, setCollapsed] = useState(false)
  const [pageDirection, setPageDirection] = useState('right')
  const [query, setQuery] = useState('')
  const [toast, setToast] = useState(null)
  const searchRef = useRef(null)
  const previousPage = useRef('Информация')
  const filteredGroups = useMemo(() => navGroups.map(g => ({ ...g, items: g.items.filter(i => `${i.name} ${i.id}`.toLowerCase().includes(query.toLowerCase())) })).filter(g => g.items.length), [query])

  useEffect(() => {
    if (data.selectedCategory && data.selectedCategory !== active) setActive(data.selectedCategory)
  }, [data.selectedCategory])
  useEffect(() => {
    if (previousPage.current !== active) {
      const order = navGroups.flatMap(group => group.items.map(item => item.id))
      setPageDirection(order.indexOf(active) >= order.indexOf(previousPage.current) ? 'right' : 'left')
      previousPage.current = active
    }
  }, [active])
  useEffect(() => {
    const selected = data.settings?.themes?.find(theme => theme.id === data.settings?.selectedThemeId)
    if (!selected) return
    const hex = selected.color || '#38BDF8'
    const rgb = hex.match(/[\da-f]{2}/gi)?.slice(0, 3).map(value => parseInt(value, 16)).join(',') || '56,189,248'
    const root = document.documentElement
    root.style.setProperty('--accent', hex)
    root.style.setProperty('--accent-rgb', rgb)
    root.style.setProperty('--accent-dim', `rgba(${rgb}, .13)`)
    root.style.setProperty('--glow', selected.glowColor || hex)
    root.style.setProperty('--app-canvas', selected.windowBgColor || '#0B0F19')
    root.style.setProperty('--app-wash', selected.sidebarBgColor || '#070A10')
    root.style.setProperty('--surface-solid', selected.cardBgColor || '#111827')
    root.style.setProperty('--surface-hover', selected.cardHoverColor || '#1E293B')
    root.style.setProperty('--border', `${selected.borderColor || '#1E293B'}99`)
  }, [data.settings?.selectedThemeId])
  useEffect(() => {
    if (!data.toast?.id) return
    setToast({ ...data.toast, leaving: false })
    const exit = setTimeout(() => setToast(current => current?.id === data.toast.id ? { ...current, leaving: true } : current), data.toast.duration || 5000)
    const clear = setTimeout(() => setToast(current => current?.id === data.toast.id ? null : current), (data.toast.duration || 5000) + 240)
    return () => { clearTimeout(exit); clearTimeout(clear) }
  }, [data.toast?.id])
  useEffect(() => {
    const key = e => { if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); searchRef.current?.focus() } if (e.key === 'Escape') { setQuery(''); searchRef.current?.blur() } }
    window.addEventListener('keydown', key); return () => window.removeEventListener('keydown', key)
  }, [])

  const openSection = id => { setActive(id); setQuery(''); send('navigate', { category: id }) }
  const allGroups = filteredGroups.map(g => g.label === 'ОБОРУДОВАНИЕ' ? { ...g, items: g.items.filter(i => i.id === 'Диск' || i.id === 'Сеть & Пинг' || (i.id === 'AMD GPU' && data.gpuVendor === 'AMD') || (i.id === 'NVIDIA GPU' && data.gpuVendor === 'NVIDIA')) } : g).filter(g => g.items.length)

  return <div className="app-shell" ref={ambientRef}>
    <div className="ambient-wash" aria-hidden="true" />
    <header className="titlebar" onPointerDown={e => { if (e.button === 0 && !e.target.closest('button')) send('windowDrag') }} onDoubleClick={() => send('window', { action: 'maximize' })}>
      <div className="brand-mark"><span>H</span><i /></div>
      <div className="brand-copy"><strong>HeroTweaker</strong><span>SYSTEM WORKBENCH <b>·</b> v{data.version}</span></div>
      <div className="titlebar-spacer" />
      <div className="telemetry-chip"><span className="signal signal-cyan" />CPU <b>{data.cpu == null ? '—' : `${Math.round(data.cpu)}%`}</b></div>
      <div className="telemetry-chip"><span className="signal signal-violet" />RAM <b>{data.ram == null ? '—' : `${Math.round(data.ram)}%`}</b></div>
      <div className="titlebar-actions"><WindowButton title="Свернуть" action="minimize">−</WindowButton><WindowButton title="Развернуть" action="maximize">□</WindowButton><WindowButton title="Закрыть" action="close" danger><X size={15}/></WindowButton></div>
    </header>

    <div className={`work-area ${collapsed ? 'work-area-collapsed' : ''}`}>
      <aside className={`sidebar ${collapsed ? 'sidebar-collapsed' : ''}`}>
        <div className="sidebar-topline"><span>РАБОЧАЯ СРЕДА</span><button className="icon-button" title={collapsed ? 'Развернуть меню' : 'Свернуть меню'} onClick={() => setCollapsed(v => !v)}>{collapsed ? <PanelLeftOpen size={15}/> : <PanelLeftClose size={15}/>}</button></div>
        {!collapsed && <div className="quick-search"><Search size={15}/><input ref={searchRef} value={query} onChange={e => setQuery(e.target.value)} placeholder="Найти раздел"/><kbd>Ctrl K</kbd></div>}
        <nav className="nav-groups">
          {allGroups.map(group => <section className="nav-group" key={group.label}>
            {!collapsed && <div className="group-label">{group.label}</div>}
            {group.items.map(item => { const Icon = item.icon; return <button key={item.id} className={`nav-item ${active === item.id ? 'nav-active' : ''}`} title={collapsed ? item.name : undefined} onClick={() => openSection(item.id)}><Icon size={17} strokeWidth={1.8}/>{!collapsed && <><span>{item.name}</span>{active === item.id && <i className="nav-indicator"/>}</>}</button> })}
          </section>)}
        </nav>
        <div className="sidebar-bottom"><div className="connection-state"><span className={`signal ${data.systemReady ? 'signal-green' : 'signal-cyan'}`}/>{!collapsed && <span>{data.systemReady ? 'СИСТЕМА ПОДКЛЮЧЕНА' : 'СБОР ДАННЫХ'}</span>}</div></div>
      </aside>

      <main className="main-stage">
        <div className="stage-top">
          <div><div className="breadcrumb"><span>HERO / SYSTEM</span><ChevronRight size={13}/><span>{active.toUpperCase()}</span></div><h1>{active === 'Информация' ? 'Обзор системы' : active}</h1><p>{active === 'Информация' ? 'Состояние оборудования и быстрый доступ к обслуживанию' : (data.categorySubtitle || 'Рабочая область системного инструмента')}</p></div>
          <button className="icon-button help-button" title="Справка" onClick={() => send('action', { command: 'help' })}><CircleHelp size={17}/></button>
        </div>

        <div key={active} className={`page-transition page-enter-${pageDirection}`}>
          {active === 'Информация' ? <Overview data={data} openSection={openSection}/>
            : active === 'Диск' ? <DiskModule data={data}/>
              : ['AMD GPU', 'NVIDIA GPU'].includes(active) ? <GpuModule data={data} active={active}/>
                : active === 'Сеть & Пинг' ? <NetworkModule data={data}/>
                  : active === 'Бенчмарк' ? <BenchmarkModule data={data}/>
                    : active === 'Приложения' ? <ApplicationsModule data={data}/>
                      : active === 'Автозагрузка' ? <StartupModule data={data}/>
                        : active === 'Драйверы' ? <DriversModule data={data}/>
                          : active === 'Developer' ? <DeveloperModule data={data}/>
                            : active === 'Настройки' ? <SettingsModule data={data}/>
                              : active === 'Починка' ? <RepairModule data={data}/>
                                : active === 'Экспериментальное' ? <ExperimentalModule data={data}/>
                                : ['Производительность', 'Приватность', 'Службы', 'Интерфейс', 'Обновления'].includes(active) ? <TweakModule active={active} data={data}/>
                                : <ModuleSurface active={active} data={data} openSection={openSection}/>}
        </div>
      </main>

      <aside className="inspector">
        <div className="inspector-head"><span>СИСТЕМНАЯ СВОДКА</span><span className="live-label"><i/>LIVE</span></div>
        <div className="inspector-section">
          <span className="micro-label">ОПЕРАЦИОННАЯ СИСТЕМА</span>
          <strong>{data.osName}</strong>
          <small>Сборка {data.osBuild || '—'} · {data.osArchitecture || '—'}</small>
        </div>
        <div className="inspector-section">
          <span className="micro-label">ПРОЦЕССОР</span>
          <strong>{data.cpuName}</strong>
          <small>{data.threads || '—'} логических потоков</small>
        </div>
        <div className="inspector-section">
          <span className="micro-label">ОПЕРАТИВНАЯ ПАМЯТЬ</span>
          <strong>{data.totalRam || 'RAM —'}</strong>
          <small>{data.ramDetails && data.ramDetails !== '—' ? `Используется: ${data.ramDetails}` : 'Текущая загрузка RAM появится после сбора телеметрии'}</small>
        </div>
        <div className="inspector-section">
          <span className="micro-label">СИСТЕМА И ПЛАТА</span>
          <strong>{data.systemManufacturer} {data.systemModel}</strong>
          <small>{data.motherboard}</small>
          <small>BIOS {data.biosVersion}</small>
        </div>
        <div className="inspector-section">
          <span className="micro-label">ГРАФИЧЕСКИЙ АДАПТЕР</span>
          <strong>{data.gpuName}</strong>
          <small>{data.gpuVendor || 'Вендор не определён'} · {data.gpuType}</small>
          <small>VRAM {data.gpuMemory} · драйвер {data.gpuDriverVersion}</small>
        </div>
        <div className="inspector-section">
          <span className="micro-label">СИСТЕМНЫЙ ТОМ</span>
          <strong>{data.systemDrive?.name || data.systemDrive?.rootPath || 'Не определён'}</strong>
          <small>{data.systemDrive ? `${data.systemDrive.free} свободно из ${data.systemDrive.total}` : 'Сведения о системном томе недоступны'}</small>
        </div>
        <div className="inspector-bottom"><ShieldCheck size={15}/><span>Действия выполняются локально</span></div>
      </aside>
    </div>
    {toast && <div className={`toast toast-${toast.kind} ${toast.leaving ? 'toast-leaving' : ''}`} role="status"><Sparkles size={15}/><span>{toast.message}</span><button onClick={() => { const id = toast.id; setToast(current => ({ ...current, leaving: true })); setTimeout(() => setToast(current => current?.id === id ? null : current), 240) }}><X size={14}/></button></div>}
  </div>
}

function Metric({ icon: Icon, label, value, detail, history = [], color = 'blue' }) {
  const points = history.length > 1
    ? history.slice(-35).map((sample, index, values) => `${(index / (values.length - 1)) * 300},${38 - (Math.max(0, Math.min(100, sample)) / 100) * 34}`).join(' ')
    : ''
  const area = points ? `0,40 ${points} 300,40` : ''
  return <div className={`metric metric-${color}`}><div className="metric-head"><span><Icon size={15}/>{label}</span><span className="metric-live">LIVE</span></div><div className="metric-value">{value}<small>{detail}</small></div><svg className="sparkline" viewBox="0 0 300 40" preserveAspectRatio="none" aria-hidden="true">{points && <><polygon points={area} className="spark-area"/><polyline points={points} className="spark-line"/></>}</svg></div>
}

function Overview({ data, openSection }) {
  return <div className="overview-grid">
    <section className="overview-intro panel panel-main">
      <div className="panel-kicker"><span className="live-pulse"/>SYSTEM HEALTH</div>
      <div className="health-row"><div className="health-meter" style={{ '--score': `${data.health ?? 0}%` }}><span>{data.health ?? '—'}</span><small>СОСТОЯНИЕ</small></div><div className="health-summary"><h2>{data.healthText || 'Анализ состояния системы'}</h2><p>{data.activeTweaks ?? 0} активных конфигураций <b>·</b> {data.disabledServices ?? 0} отключённых служб</p><div className="health-actions"><button className="action-primary" onClick={() => send('action', { command: 'analyzeSystem' })}><Activity size={15}/>Пересчитать состояние</button><button className="action-secondary" disabled={data.isGlobalBusy} onClick={() => send('action', { command: 'applyRecommendations' })}><ShieldCheck size={15}/>Применить рекомендации</button></div></div></div>
      <div className="quick-actions"><button onClick={() => send('action', { command: 'createRestorePoint' })}><ShieldCheck size={16}/>Точка восстановления</button><button onClick={() => send('action', { command: 'cleanTemp' })}><Sparkles size={16}/>Очистить временные файлы</button><button onClick={() => send('action', { command: 'cleanTempAndRam' })}><MemoryStick size={16}/>Temp + RAM</button><button onClick={() => send('action', { command: 'rebootSafeMode' })} title="Сохранить работу и перезагрузить ПК в безопасный режим"><RotateCcw size={16}/>Безопасный режим</button><button onClick={() => openSection('Производительность')}><Wrench size={16}/>Настроить систему</button></div>
    </section>
    <Metric icon={Cpu} label="ПРОЦЕССОР" value={data.cpu == null ? '—' : `${Math.round(data.cpu)}%`} detail={data.cpu == null ? 'сбор телеметрии' : 'общая загрузка'} history={data.cpuHistory} color="blue"/>
    <Metric icon={MemoryStick} label="ОПЕРАТИВНАЯ ПАМЯТЬ" value={data.ram == null ? '—' : `${Math.round(data.ram)}%`} detail={data.ramDetails || 'сбор телеметрии'} history={data.ramHistory} color="violet"/>
    <section className="panel drives-panel"><div className="section-head"><div><div className="panel-kicker">ХРАНЕНИЕ</div><h2>Накопители</h2></div><button className="text-action" onClick={() => openSection('Диск')}>Открыть DiskTree<ArrowRight size={14}/></button></div>{data.drives?.length ? <div className="drive-list">{data.drives.slice(0, 4).map(d => <div className="drive-row" key={d.rootPath}><div className="drive-icon"><Disc3 size={17}/></div><div className="drive-meta"><strong>{d.displayName || d.rootPath}</strong><span>{d.availableFreeSpace} свободно · {d.totalSize}</span><div className="drive-track"><i style={{ width: `${d.usedPercentage}%` }}/></div></div><b>{Math.round(d.usedPercentage)}%</b></div>)}</div> : <div className="empty-inline"><HardDrive size={18}/><span>{data.driveStatus || 'Получаю инвентаризацию томов…'}</span></div>}</section>
    <section className="panel machine-panel"><div className="panel-kicker">АППАРАТНАЯ КОНФИГУРАЦИЯ</div><h2>{data.cpuName}</h2><div className="machine-tags"><span><Cpu size={14}/>{data.threads || '—'} потоков</span><span><MemoryStick size={14}/>{data.totalRam || 'RAM —'}</span></div><div className="hardware-row"><span>GPU</span><strong>{data.gpuName}</strong><button className="subtle-arrow" onClick={() => openSection(data.gpuVendor === 'AMD' ? 'AMD GPU' : data.gpuVendor === 'NVIDIA' ? 'NVIDIA GPU' : 'Драйверы')}><ArrowUpRight size={15}/></button></div></section>
    <section className="panel activity-panel"><div className="section-head"><div><div className="panel-kicker">ОБСЛУЖИВАНИЕ</div><h2>Инструменты</h2></div><span className="quiet-count">4 действия</span></div><div className="tool-grid"><button onClick={() => send('action', { command: 'sfcScan' })}><span><ShieldCheck size={17}/></span><b>SFC Scan</b><small>Проверка файлов Windows</small><ArrowRight size={14}/></button><button onClick={() => send('action', { command: 'dismRepair' })}><span><Wrench size={17}/></span><b>DISM Restore</b><small>Восстановление компонентов</small><ArrowRight size={14}/></button><button onClick={() => openSection('Сеть & Пинг')}><span><Network size={17}/></span><b>Сетевой стек</b><small>Диагностика и DNS</small><ArrowRight size={14}/></button><button onClick={() => openSection('Драйверы')}><span><MonitorCog size={17}/></span><b>Драйверы</b><small>Проверка оборудования</small><ArrowRight size={14}/></button></div></section>
  </div>
}

function SunburstChart({ slices = [], total }) {
  const [hovered, setHovered] = useState(null)
  const points = (angle, radius) => {
    const radians = (angle - 90) * Math.PI / 180
    return [110 + radius * Math.cos(radians), 110 + radius * Math.sin(radians)]
  }
  const arc = (start, sweep, inner, outer) => {
    if (!Number.isFinite(start) || !Number.isFinite(sweep) || sweep <= 0) return ''
    if (sweep >= 359.95) sweep = 359.95
    const a = points(start, outer), b = points(start + sweep, outer)
    const c = points(start + sweep, inner), d = points(start, inner)
    const large = sweep > 180 ? 1 : 0
    return `M ${a[0]} ${a[1]} A ${outer} ${outer} 0 ${large} 1 ${b[0]} ${b[1]} L ${c[0]} ${c[1]} A ${inner} ${inner} 0 ${large} 0 ${d[0]} ${d[1]} Z`
  }
  const inner = slices.filter(item => item.level === 1 && item.sweepAngle > .35)
  const outer = slices.filter(item => item.level === 2 && item.sweepAngle > .35)
  const picked = slices.find(item => item.path === hovered)
  return <div className="sunburst-layout">
    <div className="sunburst-visual">
      <svg viewBox="0 0 220 220" role="img" aria-label="Круговая карта занятого места на диске">
        <circle cx="110" cy="110" r="107" fill="none" stroke="rgba(255,255,255,.07)" strokeWidth="1"/>
        {outer.map((item, i) => <path key={`outer-${i}`} d={arc(item.startAngle, item.sweepAngle, 81, 105)} fill={item.color || '#55b9aa'} stroke="#0d1417" strokeWidth="1.4" className="sunburst-slice" onMouseEnter={() => setHovered(item.path)} onMouseLeave={() => setHovered(null)}><title>{item.name} · {item.size}</title></path>)}
        {inner.map((item, i) => <path key={`inner-${i}`} d={arc(item.startAngle, item.sweepAngle, 52, 78)} fill={item.color || '#55b9aa'} stroke="#0d1417" strokeWidth="1.6" className="sunburst-slice" onMouseEnter={() => setHovered(item.path)} onMouseLeave={() => setHovered(null)}><title>{item.name} · {item.size}</title></path>)}
        <circle cx="110" cy="110" r="48" fill="#11191d" stroke="rgba(151,176,194,.16)"/>
      </svg>
      <div className="sunburst-center"><span>{picked?.name || 'ЗАНЯТО'}</span><b>{picked?.size || total || '—'}</b></div>
    </div>
    <div className="sunburst-legend"><div className="panel-kicker">КРУГОВОЕ РАСПРЕДЕЛЕНИЕ</div><span>Внутреннее кольцо — папки верхнего уровня</span><span>Внешнее кольцо — их крупнейшие подпапки</span>{inner.slice(0, 6).map((item, i) => <div key={`legend-${i}`} className="sunburst-legend-row" onMouseEnter={() => setHovered(item.path)} onMouseLeave={() => setHovered(null)}><i style={{ background: item.color || '#55b9aa' }}/><b>{item.name}</b><small>{item.size}</small></div>)}</div>
  </div>
}

function DiskModule({ data }) {
  const disk = data.disk || { items: [], breadcrumbs: [] }
  const tab = disk.tab || 0
  return <div className="module-workspace">
    <div className="workspace-toolbar">
      <div className="disk-toolbar-main">
        <div className="segmented-tabs"><button className={tab === 0 ? 'segment-active' : ''} onClick={() => send('diskTab', { index: 0 })}>DiskTree</button><button className={tab === 1 ? 'segment-active' : ''} onClick={() => send('diskTab', { index: 1 })}>Очистка</button></div>
        {tab === 0 ? <div className="drive-picker"><span className="micro-label">ВЫБРАТЬ ТОМ</span><div className="drive-picker-list">{data.drives?.map(d => <button key={d.rootPath} className={`drive-pill ${disk.path?.startsWith(d.rootPath) ? 'drive-pill-active' : ''}`} onClick={() => send('selectDrive', { path: d.rootPath })}><HardDrive size={15}/><span><b>{d.displayName || d.rootPath}</b><small>{d.availableFreeSpace} / {d.totalSize}</small></span></button>)}</div></div> : <div className="cleanup-toolbar-note">Выбери категории и проверь размер перед запуском очистки.</div>}
      </div>
      {tab === 0 ? <div className="disk-toolbar-actions"><button className="action-secondary refresh-action" disabled={!disk.canGoUp || disk.isScanning} onClick={() => send('diskUp')}><ArrowUpRight size={14}/>Вверх</button><button className="action-secondary refresh-action" disabled={disk.isScanning} onClick={() => send('diskRefresh')}><Activity size={14}/>Обновить</button><button className="action-secondary refresh-action" disabled={disk.isScanning} onClick={() => send('moduleAction', { command: 'chooseDiskFolder' })}>Выбрать папку…</button></div> : <button className="action-secondary refresh-action" disabled={disk.cleanup?.isScanning} onClick={() => send('moduleAction', { command: 'scanCleanup' })}><Activity size={14}/>Пересканировать</button>}
    </div>
    {tab === 1 ? <DiskCleanupModule data={data} /> : <>
    <section className="panel disk-browser">
      <div className="disk-browser-head"><div><div className="panel-kicker">DISKTREE / АНАЛИЗ ФАЙЛОВОЙ СИСТЕМЫ</div><h2>{disk.title || 'Выбери накопитель'}</h2></div><div className="disk-total">{disk.total || ''}</div></div>
      <div className="breadcrumbs">{disk.breadcrumbs?.map((crumb, i) => <React.Fragment key={crumb.path}>{i > 0 && <ChevronRight size={12}/>}<button className={i === disk.breadcrumbs.length - 1 ? 'crumb-current' : ''} onClick={() => send('diskNavigate', { path: crumb.path })}>{crumb.name}</button></React.Fragment>)}</div>
      <div className={`disk-explorer-body ${disk.slices?.length ? 'disk-explorer-with-sunburst' : ''}`}>
      {!!disk.slices?.length && <SunburstChart slices={disk.slices} total={disk.total}/>}
      <div className="disk-table-region"><div className="disk-table-head"><span>ИМЯ</span><span>РАЗМЕР</span><span>ДОЛЯ</span></div>
      <div className="disk-table-body">
        {disk.isScanning && <div className="empty-workspace"><span className="loader-ring"/>Сканирую содержимое выбранного расположения…</div>}
        {!disk.isScanning && disk.items?.length === 0 && <div className="empty-workspace"><HardDrive size={19}/>{data.driveStatus || 'Выбери том для анализа'}</div>}
        {!disk.isScanning && disk.items?.map((item, index) => <div key={`${item.path}-${index}`} className="disk-entry" role={item.isFolder ? 'button' : undefined} tabIndex={item.isFolder ? 0 : -1} onClick={() => item.isFolder && send('diskDrill', { path: item.path })} onKeyDown={event => { if (item.isFolder && (event.key === 'Enter' || event.key === ' ')) { event.preventDefault(); send('diskDrill', { path: item.path }) } }}>
          <span className="disk-entry-name">{item.isFolder ? <Layers3 size={15}/> : <Disc3 size={15}/>}<b>{item.name}</b></span><span className="disk-entry-size">{item.size}</span><span className="disk-share"><i><b style={{ width: `${Math.min(100, item.percent || 0)}%` }}/></i><small>{(item.percent || 0).toFixed(1)}%</small></span><span className="disk-entry-actions"><button title="Открыть в Проводнике" onClick={event => { event.stopPropagation(); send('diskAction', { action: 'open', path: item.path }) }}><ExternalLink size={12}/></button><button title="Скопировать путь" onClick={event => { event.stopPropagation(); send('diskAction', { action: 'copy', path: item.path }) }}><Copy size={12}/></button><button className="disk-delete" title="Переместить в Корзину" disabled={item.isSynthetic || data.isGlobalBusy} onClick={event => { event.stopPropagation(); send('diskAction', { action: 'delete', path: item.path }) }}><Trash2 size={12}/></button></span><ChevronRight size={14}/>
        </div>)}
      </div></div>
      </div>
    </section>
    <div className="workspace-note"><ShieldCheck size={14}/>DiskTree отображает фактический размер элементов. Системные папки не изменяются без отдельного действия.</div>
    </>}
  </div>
}

function DiskCleanupModule({ data }) {
  const cleanup = data.disk?.cleanup || { categories: [] }
  const riskNames = { Safe: 'БЕЗОПАСНО', Advanced: 'ТРЕБУЕТ ВНИМАНИЯ', Experimental: 'ЭКСПЕРИМЕНТАЛЬНО' }
  return <div className="disk-clean-workspace">
    <section className="panel cleanup-summary"><div><div className="panel-kicker">АНАЛИЗ КАТЕГОРИЙ</div><h2>{cleanup.isScanning ? 'Сканирую временные данные…' : 'Проверка перед очисткой'}</h2><p>Выбранные категории будут перепроверены перед удалением.</p></div><div className="cleanup-total"><span>ВЫБРАНО К УДАЛЕНИЮ</span><b>{cleanup.total || '—'}</b></div></section>
    <section className="panel cleanup-categories">{cleanup.categories?.map(item => <label className="cleanup-category" key={item.id}><input type="checkbox" checked={item.isSelected} disabled={cleanup.isScanning || item.bytes <= 0} onChange={event => send('cleanupTarget', { id: item.id, value: event.target.checked })}/><div className="cleanup-category-copy"><div><b>{item.title}</b><span className={`cleanup-risk risk-${item.risk?.toLowerCase()}`}>{riskNames[item.risk] || item.risk}</span></div><small>{item.description}</small></div><div className="cleanup-category-size"><b>{cleanup.isScanning ? '…' : item.size}</b><small>{item.files ? `${item.files} файлов` : 'нет данных'}</small></div></label>)}{!cleanup.categories?.length && <div className="empty-workspace"><HardDrive size={18}/>Категории очистки не загружены.</div>}</section>
    <div className="cleanup-footer"><span><ShieldCheck size={14}/>Очистка спросит подтверждение и запишет результат в историю изменений.</span><button className="action-primary" disabled={cleanup.isScanning || !cleanup.categories?.some(item => item.isSelected && item.bytes > 0)} onClick={() => send('moduleAction', { command: 'cleanSelectedCategories' })}><Trash2 size={14}/>Очистить · {cleanup.total || '0 Б'}</button></div>
  </div>
}

function RangeField({ label, value, min, max, step = 1, control, unit = 'МГц', disabled }) {
  const [localValue, setLocalValue] = useState(value)
  useEffect(() => setLocalValue(value), [value])
  const hasRange = Number.isFinite(Number(min)) && Number.isFinite(Number(max)) && Number(max) > Number(min)
  const hasValue = value != null && Number.isFinite(Number(value))
  const isDisabled = disabled || !hasRange || !hasValue
  const commit = () => { if (!isDisabled) send('gpuControl', { control, value: Number(localValue) }) }
  return <label className={`range-field ${isDisabled ? 'range-disabled' : ''}`}><span className="range-title">{label}<b>{hasValue ? `${Math.round(Number(localValue))} ${unit}` : '—'}</b></span><input type="range" min={hasRange ? min : 0} max={hasRange ? max : 0} step={step} value={hasValue ? Number(localValue) : 0} disabled={isDisabled} onChange={e => setLocalValue(Number(e.target.value))} onPointerUp={commit} onKeyUp={commit}/><span className="range-limits">{hasRange ? <><small>{min} {unit}</small><small>{max} {unit}</small></> : <small>Диапазон не сообщает драйвер</small>}</span></label>
}

function GpuModule({ data, active }) {
  const gpu = data.gpu || { adapters: [], checks: [] }
  const isAmd = active === 'AMD GPU'
  const adapter = gpu.adapters?.find(item => item.vendor?.toLowerCase().includes(isAmd ? 'amd' : 'nvidia')) || gpu.adapters?.[0]
  const telemetry = adapter?.telemetry || {}
  const metric = (value, digits = 0, unit = '') => value == null ? '—' : `${Number(value).toFixed(digits)}${unit}`
  const vram = telemetry.totalMemoryBytes == null
    ? '—'
    : `${(Number(telemetry.usedMemoryBytes || 0) / 1024 ** 3).toFixed(1)} / ${(Number(telemetry.totalMemoryBytes) / 1024 ** 3).toFixed(1)} ГБ`
  return <div className="module-workspace gpu-workspace">
    <section className="gpu-hero panel"><div className="gpu-hero-copy"><div className="panel-kicker"><span className="live-pulse"/>GPU DEVICE / {active.toUpperCase()}</div><h2>{adapter?.name || data.gpuName}</h2><p>{adapter ? `${adapter.vendor} · ${adapter.type} · ${adapter.memory}` : gpu.status || 'Сканирование графического адаптера'}</p></div><div className="gpu-driver"><span className="micro-label">ДРАЙВЕР</span><b>{adapter?.driver || 'Не сообщает драйвер'}</b><small>{adapter?.driverDate || 'Версия доступна после аудита'}</small></div><button className="action-secondary" onClick={() => send('gpuAction', { command: 'refreshAudit' })}><Activity size={14}/>Обновить аудит</button></section>
    <div className="gpu-columns">
      <section className="panel gpu-audit"><div className="section-head"><div><div className="panel-kicker">КОНФИГУРАЦИЯ</div><h2>Проверки адаптера</h2></div><span className="quiet-count">{gpu.checks?.length || 0} параметров</span></div><div className="audit-list">{gpu.checks?.length ? gpu.checks.map((item, index) => <div className="audit-row" key={`${item.title}-${index}`}><i className={`audit-state audit-${item.severity?.toLowerCase()}`}/><div><b>{item.title}</b><small>{item.details}</small></div><strong>{item.value}</strong></div>) : <div className="empty-inline"><Activity size={16}/>{gpu.status || 'Аудит ещё не выполнен'}</div>}</div></section>
      <section className="panel gpu-tuning"><div className="section-head"><div><div className="panel-kicker">{isAmd ? 'РУЧНЫЕ ПАРАМЕТРЫ' : 'NVIDIA / DRIVER TELEMETRY'}</div><h2>{isAmd ? 'Частотные лимиты' : 'Состояние видеокарты'}</h2></div><button className="text-action" disabled={isAmd && gpu.tuningBusy} onClick={() => send('gpuAction', { command: isAmd ? 'refreshTuning' : 'refreshAudit' })}>{gpu.tuningBusy && isAmd ? <><span className="loader-ring"/>Читаю из драйвера…</> : <>{isAmd ? 'Считать из драйвера' : 'Обновить данные'}<ArrowRight size={13}/></>}</button></div>
        {isAmd ? <>
          {!gpu.tuningAvailable && <div className="tuning-empty"><MonitorCog size={17}/><span>{gpu.tuningStatus || 'Нажми «Считать из драйвера», чтобы проверить доступные диапазоны ADLX.'}</span></div>}
          <div className="slider-stack"><RangeField label="Минимальная частота ядра" value={gpu.minFrequency} min={gpu.minFrequencyLimit} max={gpu.maxFrequencyLimit} control="minFrequency" disabled={!gpu.tuningAvailable || gpu.tuningBusy}/><RangeField label="Максимальная частота ядра" value={gpu.maxFrequency} min={gpu.minFrequencyLimit} max={gpu.maxFrequencyLimit} control="maxFrequency" disabled={!gpu.tuningAvailable || gpu.tuningBusy}/>{gpu.powerLimitAvailable && <RangeField label="Лимит мощности" value={gpu.powerLimit} min={gpu.powerLimitMin} max={gpu.powerLimitMax} unit="%" control="powerLimit" disabled={gpu.tuningBusy}/>}{gpu.vramFrequencyAvailable && <RangeField label="Частота видеопамяти" value={gpu.vramFrequency} min={gpu.vramFrequencyMin} max={gpu.vramFrequencyMax} control="vramFrequency" disabled={gpu.tuningBusy}/>}</div>
          <div className="tuning-footer"><span>{gpu.tuningStatus}</span><div><button className="action-secondary" disabled={!gpu.tuningAvailable || gpu.tuningBusy} onClick={() => send('gpuAction', { command: 'reset' })}>Сбросить</button><button className="action-primary" disabled={!gpu.tuningAvailable || gpu.tuningBusy} onClick={() => send('gpuAction', { command: 'applyCore' })}>Применить ядро</button></div></div>
          {gpu.powerLimitAvailable && <button className="text-action apply-extra" onClick={() => send('gpuAction', { command: 'applyPower' })}>Применить лимит мощности</button>}{gpu.vramFrequencyAvailable && <button className="text-action apply-extra" onClick={() => send('gpuAction', { command: 'applyVram' })}>Применить частоту VRAM</button>}
        </> : <>
          <div className="tuning-empty"><MonitorCog size={17}/><span>{telemetry.apiStatus || gpu.apiStatus || 'Телеметрия NVML ещё не проверена.'} Управление частотами и напряжением здесь не включается, пока драйвер не подтвердит поддерживаемый и безопасный диапазон.</span></div>
          <div className="gpu-runtime-grid">
            <div><small>Загрузка GPU</small><b>{metric(telemetry.gpuUtilizationPercent, 0, '%')}</b></div>
            <div><small>Температура</small><b>{metric(telemetry.temperatureC, 0, ' °C')}</b></div>
            <div><small>Мощность</small><b>{metric(telemetry.powerWatts, 1, ' Вт')}</b></div>
            <div><small>Частота ядра</small><b>{metric(telemetry.graphicsClockMhz, 0, ' МГц')}</b></div>
            <div><small>Частота памяти</small><b>{metric(telemetry.memoryClockMhz, 0, ' МГц')}</b></div>
            <div><small>Видеопамять занята / всего</small><b>{vram}</b></div>
            <div><small>Контроллер памяти</small><b>{metric(telemetry.memoryUtilizationPercent, 0, '%')}</b></div>
            <div><small>Вентилятор</small><b>{metric(telemetry.fanPercent, 0, '%')}</b></div>
          </div>
          <p className="gpu-runtime-note">Только чтение. Драйвер может не предоставлять отдельные показатели на этой модели; в таком случае они показаны прочерком.</p>
        </>}
      </section>
    </div>
    <section className="panel gpu-system-links"><div><div className="panel-kicker">ПАРАМЕТРЫ WINDOWS</div><span>Системные страницы управления графикой</span></div><div><button className="action-secondary" onClick={() => send('gpuSystemSetting', { target: 'graphics' })}>Профиль GPU для приложений</button><button className="action-secondary" onClick={() => send('gpuSystemSetting', { target: 'display' })}>Дополнительные параметры дисплея</button><button className="action-secondary" onClick={() => send('gpuSystemSetting', { target: 'device-manager' })}>Диспетчер устройств</button></div></section>
    <section className="panel gpu-profiles"><div className="section-head"><div><div className="panel-kicker">ПРОФИЛИ WINDOWS</div><h2>Игровые приложения</h2></div><button className="action-secondary" onClick={() => send('gpuAction', { command: 'addProfile' })}>＋ Добавить EXE</button></div><div className="profile-list">{gpu.profiles?.length ? gpu.profiles.map(profile => <div className="profile-row" key={profile.path}><AppWindow size={15}/><div><b>{profile.name}</b><small>{profile.path}</small></div><span>{profile.preference}</span><button className="icon-button profile-remove" title="Удалить профиль" onClick={() => send('gpuProfileRemove', { path: profile.path })}><X size={13}/></button></div>) : <div className="empty-inline">Профили не добавлены. Они назначают игре предпочтительный GPU через параметры Windows.</div>}</div></section>
  </div>
}

function NetworkModule({ data }) {
  const network = data.network || { adapters: [], dnsServers: [] }
  return <div className="module-workspace network-workspace">
    <section className="network-device panel"><div><div className="panel-kicker">ФИЗИЧЕСКИЙ АДАПТЕР</div><h2>{network.selectedAdapterName || 'Адаптер не выбран'}</h2><p>{network.adapters?.find(item => item.id === network.selectedAdapterId)?.description || 'Выбери адаптер с маршрутом по умолчанию'}</p></div><div className="network-device-actions"><label className="adapter-select"><span>Сетевой интерфейс</span><select value={network.selectedAdapterId || ''} onChange={e => send('selectAdapter', { id: e.target.value })}>{network.adapters?.map(adapter => <option key={adapter.id} value={adapter.id}>{adapter.name}{adapter.isDefault ? ' · по умолчанию' : ''}</option>)}</select></label><button className="icon-button" title="Обновить список" onClick={() => send('networkAction', { command: 'refreshAdapters' })}><Activity size={16}/></button></div></section>
    <div className="network-columns"><section className="panel dns-panel"><div className="section-head"><div><div className="panel-kicker">DNS / LATENCY</div><h2>Проверка DNS-серверов</h2></div><button className="action-primary" disabled={network.isBenchmarking} onClick={() => send('networkAction', { command: 'dnsBenchmark' })}><AudioWaveform size={14}/>{network.isBenchmarking ? 'Измеряю…' : 'Измерить'}</button></div><div className="dns-table-head"><span>СЕРВЕР</span><span>АДРЕС</span><span>ОТКЛИК</span><span/></div><div className="dns-list">{network.dnsServers?.map(server => <div className={`dns-row ${server.isCurrent ? 'dns-current' : ''}`} key={server.id}><span className="dns-server"><b>{server.name}</b><small>{server.description}</small></span><span className="dns-address">{server.address}</span><span className={`dns-ping ${server.ping >= 0 && server.ping < 45 ? 'ping-good' : server.ping >= 45 && server.ping < 90 ? 'ping-mid' : server.ping >= 90 ? 'ping-high' : ''}`}>{server.pingText}</span><button className="dns-apply" disabled={server.isCurrent || !network.selectedAdapterId} onClick={() => send('applyDns', { id: server.id })}>{server.isCurrent ? 'ТЕКУЩИЙ' : 'Применить'}</button></div>)}</div></section>
      <section className="panel network-tools"><div className="panel-kicker">АДАПТЕР / СИСТЕМА</div><h2>Сетевые инструменты</h2><div className="network-state"><span>IP-адрес</span><b>{network.adapters?.find(item => item.id === network.selectedAdapterId)?.ip || '—'}</b></div><div className="network-state"><span>DNS</span><b>{network.adapters?.find(item => item.id === network.selectedAdapterId)?.dns || 'Автоматически'}</b></div><div className="nagle-row"><div><b>Низкая задержка TCP</b><small>{network.isNagleEnabled ? 'Nagle отключён' : 'Стандартные параметры Windows'}</small></div><button className={`state-toggle ${network.isNagleEnabled ? 'state-toggle-on' : ''}`} onClick={() => send('networkAction', { command: 'toggleNagle' })}><i/></button></div><button className="network-tool-button" onClick={() => send('networkAction', { command: 'resetDns' })}><span>Сбросить DNS на DHCP</span><ArrowRight size={14}/></button><button className="network-tool-button" onClick={() => send('networkAction', { command: 'flushDns' })}><span>Очистить DNS-кэш</span><ArrowRight size={14}/></button><button className="network-tool-button network-danger" onClick={() => send('networkAction', { command: 'resetWinsock' })}><span>Сбросить Winsock и TCP/IP</span><ArrowRight size={14}/></button></section></div>
    <section className="panel network-rescue"><div className="section-head"><div><div className="panel-kicker">RESCUE KIT / ОФЛАЙН-ДИАГНОСТИКА</div><h2>Восстановление сети</h2></div><span className="quiet-count">Действия выполняются только по нажатию</span></div><div className="rescue-actions"><button className="action-secondary" onClick={() => send('networkAction', { command: 'rescanPnp' })}><RefreshCw size={14}/>Пересканировать PnP</button><button className="action-secondary" onClick={() => send('networkAction', { command: 'installDriverFolder' })}><PackageOpen size={14}/>Установить INF из папки</button><button className="action-secondary" onClick={() => send('networkAction', { command: 'installLoopback' })}><Network size={14}/>Установить Loopback</button><button className="action-secondary" onClick={() => send('networkAction', { command: 'rndisHelp' })}><CircleHelp size={14}/>Мастер USB-модема</button><button className="action-secondary rescue-danger" onClick={() => send('networkAction', { command: 'hardResetStack' })}><Wrench size={14}/>Полный сброс сетевого стека</button></div></section>
  </div>
}

function BitLockerCard({ data }) {
  const bitlocker = data.bitlocker || {}
  const volumes = bitlocker.volumes || []
  const isActive = bitlocker.hasDecryptionInProgress || bitlocker.isRemoving
  useEffect(() => {
    if (!isActive) return
    const timer = setInterval(() => send('bitlockerRefresh'), 3000)
    return () => clearInterval(timer)
  }, [isActive])
  if (!data.bitlocker) return null
  const volumeTypeLabel = type => type === 'OperatingSystem' ? 'системный' : type === 'Data' || type === 'FixedData' ? 'фиксированный' : type === 'Removable' ? 'съёмный' : (type || 'тип неизвестен')
  const volumeStatusLabel = volume => volume.isDecryptionInProgress || volume.volumeStatus === 'DecryptionInProgress'
    ? `идёт расшифровка · ${volume.encryptionPercentage}%`
    : volume.volumeStatus === 'FullyDecrypted' && !volume.isEncrypted ? 'расшифрован'
      : volume.volumeStatus === 'FullyEncrypted' ? `зашифрован · защита ${volume.isProtectionOn ? 'включена' : 'выключена'}`
        : volume.volumeStatus === 'EncryptionInProgress' ? `идёт шифрование · ${volume.encryptionPercentage}%`
          : `${volume.volumeStatus || 'статус неизвестен'} · ${volume.encryptionPercentage}%`
  const blockedVolumes = volumes.filter(volume => !volume.isFixedVolume && volume.hasProtectionOrEncryption)
  const canRemove = !bitlocker.error && !bitlocker.isLoading && bitlocker.moduleAvailable && !bitlocker.isFeatureRemoved && !bitlocker.isRemovalPending && !bitlocker.hasUnsupportedProtectedVolumes && !bitlocker.hasDecryptionInProgress && !bitlocker.isRemoving && !bitlocker.isBusy
  const stateTitle = bitlocker.isFeatureRemoved ? 'BitLocker удалён из Windows'
    : bitlocker.isRemovalPending ? 'Удаление BitLocker запланировано'
      : bitlocker.error ? 'BitLocker недоступен'
        : !bitlocker.isLoading && !bitlocker.moduleAvailable ? 'BitLocker недоступен'
          : bitlocker.hasUnsupportedProtectedVolumes ? 'Удаление заблокировано'
            : isActive ? 'Выполняется операция'
              : 'Полное удаление BitLocker'
  return <section className={`panel bitlocker-card ${bitlocker.isFeatureRemoved ? 'bitlocker-removed' : ''}`}>
    <div className="bitlocker-icon"><ShieldCheck size={18}/></div>
    <div className="bitlocker-copy">
      <div className="panel-kicker">BITLOCKER · ПОЛНОЕ УДАЛЕНИЕ КОМПОНЕНТА</div>
      <h2>{stateTitle}</h2>
      {bitlocker.isLoading ? <p>Читаю состояние BitLocker и томов…</p>
        : bitlocker.error ? <p>{bitlocker.error}</p>
          : bitlocker.isFeatureRemoved ? <p>Компонент BitLocker полностью удалён из Windows. Расшифровка больше не требуется.</p>
            : bitlocker.isRemovalPending ? <p>Удаление компонента уже запланировано Windows. Перезагрузите ПК, чтобы завершить удаление.</p>
              : !bitlocker.moduleAvailable ? <p>Компонент BitLocker не установлен, отключён или недоступен в этой редакции Windows{bitlocker.featureState ? ` · состояние: ${bitlocker.featureState}` : ''}.</p>
                : <>
                  <p>Будут расшифрованы все фиксированные тома, затем компонент BitLocker будет удалён из Windows. TPM, загрузчик и пользовательские файлы не изменяются.</p>
                  {!!blockedVolumes.length && <p className="bitlocker-warning">Удаление остановлено: обнаружены защищённые тома других типов — {blockedVolumes.map(volume => `${volume.mountPoint || 'без буквы'} (${volume.volumeType || 'тип неизвестен'})`).join(', ')}. Расшифруйте их вручную и отключите съёмные диски.</p>}
                  {isActive && <p className="bitlocker-progress">Операция выполняется в окне PowerShell. Не закрывайте его и не выключайте ПК; сводка обновляется автоматически.</p>}
                  {bitlocker.featureState && <small>Состояние компонента Windows: {bitlocker.featureState}</small>}
                </>}
      {!!volumes.length && !bitlocker.error && <div className="bitlocker-volumes">
        {volumes.map((volume, index) => <div className={`bitlocker-volume ${!volume.isFixedVolume && volume.hasProtectionOrEncryption ? 'bitlocker-volume-blocked' : ''}`} key={`${volume.mountPoint || 'volume'}-${volume.volumeType || 'type'}-${index}`}>
          <div><b>{volume.mountPoint || 'Без буквы'}</b><small>{volumeTypeLabel(volume.volumeType)}</small></div>
          <span>{volumeStatusLabel(volume)}</span>
        </div>)}
      </div>}
    </div>
    <div className="bitlocker-actions">
      <button className="action-secondary" disabled={bitlocker.isBusy} onClick={() => send('bitlockerRefresh')}><RefreshCw size={13}/>Обновить</button>
      {!bitlocker.isFeatureRemoved && !bitlocker.isRemovalPending && bitlocker.moduleAvailable && !bitlocker.error && <button className="action-danger" disabled={!canRemove} onClick={() => send('bitlockerAction', { action: 'fullRemove' })}>{bitlocker.isBusy ? 'Открываю PowerShell…' : isActive ? 'Операция выполняется' : 'Полностью удалить BitLocker'}</button>}
      {isActive && <span className="bitlocker-running">ВЫПОЛНЯЕТСЯ</span>}
    </div>
  </section>
}

function ExperimentalModule({ data }) {
  const experimental = data.experimental || { mice: [] }
  const selected = experimental.mice?.find(item => item.mouseId === experimental.selectedMouseId)
  return <div className="module-workspace experimental-workspace">
    <section className="panel experimental-intro"><div className="panel-kicker"><FlaskConical size={14}/>ЭКСПЕРИМЕНТАЛЬНЫЕ ПАРАМЕТРЫ</div><h2>USB-контроллер мыши и полное удаление BitLocker</h2><p>Показывает обнаруженную мышь и её PCI xHCI-контроллер. Переключатель меняет только DevicePriority выбранного контроллера; MSI не меняется. Ниже можно полностью удалить BitLocker: сначала расшифровываются все фиксированные тома, затем удаляется компонент Windows. Это системные эксперименты; прирост отклика не гарантирован.</p></section>
    <BitLockerCard data={data}/>
    <section className="panel experimental-device"><div className="experimental-device-icon"><Usb size={20}/></div><div className="experimental-device-copy"><span className="panel-kicker">МЫШЬ И КОНТРОЛЛЕР</span><select value={selected?.mouseId || ''} disabled={experimental.isBusy} onChange={event=>send('experimentalMouseSelect',{mouseId:event.target.value})}>{experimental.mice?.map(item=><option key={item.mouseId} value={item.mouseId}>{item.mouseName}</option>)}</select><b>{selected?.controllerName || 'PCI USB-контроллер не найден'}</b><small>{selected ? `${selected.msiStatus} · текущий приоритет: ${selected.priorityText}` : 'Подключи мышь напрямую к USB-порту компьютера и обнови список.'}</small></div><button className="action-secondary" disabled={experimental.isBusy} onClick={()=>send('experimentalMouseRefresh')}><RefreshCw size={14}/>Обновить</button></section>
    <section className="panel experimental-toggle-panel"><div><div className="panel-kicker">DEVICE INTERRUPT PRIORITY</div><h3>Высокий приоритет контроллера</h3><p>Параметр записывается в конфигурацию выбранного контроллера. Для действия нужны права администратора и перезагрузка Windows.</p></div><label className={`state-toggle experimental-toggle ${selected?.isHighPriority?'state-toggle-on':''}`}><input type="checkbox" checked={!!selected?.isHighPriority} disabled={!selected?.canToggle||experimental.isBusy} onChange={event=>send('experimentalMouseToggle',{enabled:event.target.checked})}/><i/></label></section>
    {!experimental.mice?.length&&<div className="panel empty-inline">Контроллер мыши не обнаружен. Обнови устройства или подключи USB-мышь.</div>}
  </div>
}

function TweakModule({ active, data }) {
  const tweaks = data.tweaks || []
  return <div className="module-workspace tweak-workspace">
    <div className="tweak-toolbar"><div><div className="panel-kicker">КОНФИГУРАЦИЯ WINDOWS</div><div className="tweak-count">{tweaks.length} параметров в разделе <b>{active}</b></div></div><div className="tweak-tools"><label className="tweak-search"><Search size={14}/><input placeholder="Поиск по параметрам" value={data.searchText || ''} onChange={e => send('tweakSearch', { value: e.target.value })}/></label>{data.hasPendingChanges && <><button className="action-secondary" onClick={() => send('tweakAction', { command: 'discard' })}>Отменить</button><button className="action-primary" disabled={data.isGlobalBusy} onClick={() => send('tweakAction', { command: 'apply' })}>Применить · {data.pendingCount}</button></>}</div></div>
    <div className="tweak-list">{tweaks.length ? tweaks.map(item => <article className={`tweak-row ${item.hasPending ? 'tweak-pending' : ''}`} key={item.id}><div className="tweak-main"><div className="tweak-icon"><Wrench size={15}/></div><div className="tweak-copy"><div className="tweak-title"><h2>{item.name}</h2><span className={`risk-tag risk-${item.risk === 'Опасно' ? 'high' : item.risk === 'Продвинутый' ? 'medium' : 'low'}`}>{item.risk}</span>{item.reboot && item.reboot !== 'Мгновенно' && <span className="reboot-tag">Перезапуск: {item.reboot}</span>}</div><p>{item.description}</p>{item.expanded && <div className="tweak-details">{item.userWhy && <p><b>Зачем:</b> {item.userWhy}</p>}{item.technicalDetails && <p><b>Технически:</b> {item.technicalDetails}</p>}</div>}</div><label className="toggle-control"><input type="checkbox" checked={item.targetState} disabled={data.isGlobalBusy} onChange={e => send('tweakTarget', { id: item.id, value: e.target.checked })}/><i/></label></div><div className="tweak-meta"><span className={item.currentState ? 'state-active' : ''}>{item.hasPending ? 'ИЗМЕНЕНИЕ ОЖИДАЕТ ПРИМЕНЕНИЯ' : item.currentState ? 'ВКЛЮЧЕНО' : 'ВЫКЛЮЧЕНО'}</span><button onClick={() => send('tweakExpand', { id: item.id })}>{item.expanded ? 'Скрыть детали' : 'Технические детали'}<ChevronDown size={12}/></button></div></article>) : <div className="panel empty-inline tweak-empty"><Wrench size={18}/>{data.searchText ? 'Совпадений нет' : `Для раздела «${active}» твики не найдены`}</div>}</div>
    <div className="workspace-note"><ShieldCheck size={14}/>Переключатели сначала формируют список изменений. Системные настройки меняются только после нажатия «Применить».</div>
  </div>
}

function BenchmarkModule({ data }) {
  const benchmark = data.benchmark || {}
  const baseline = benchmark.baseline
  const after = benchmark.after
  const [processQuery, setProcessQuery] = useState('')
  const format = (value, digits = 1, unit = '') => value == null ? '—' : `${Number(value).toFixed(digits)}${unit}`
  const metrics = [
    ['Средний FPS', 'AverageFps', 1, ''], ['1% low', 'OnePercentLowFps', 1, ''], ['0.1% low', 'PointOnePercentLowFps', 1, ''], ['P99 кадра', 'P99FrameTimeMs', 2, ' мс'],
    ['Медиана FPS', 'MedianFps', 1, ''], ['P95 кадра', 'P95FrameTimeMs', 2, ' мс'], ['P99.9 кадра', 'P999FrameTimeMs', 2, ' мс'],
    ['Разброс кадра σ', 'FrameTimeStdDevMs', 2, ' мс'], ['Статтеры >2× медианы', 'StutterPercent', 1, '%'],
    ['CPU игры', 'AverageGameCpuPercent', 1, '%'], ['RAM игры / рабочий набор', 'AverageGameWorkingSetMb', 0, ' МБ'], ['RAM игры / приватная', 'AverageGamePrivateMemoryMb', 0, ' МБ'],
    ['GPU движок игры', 'AverageGameGpuEnginePercent', 1, '%'], ['GPU busy на кадр', 'AverageGameGpuBusyMs', 2, ' мс'], ['VRAM игры / выделенная', 'AverageGameDedicatedGpuMemoryMb', 0, ' МБ'], ['VRAM игры / общая', 'AverageGameSharedGpuMemoryMb', 0, ' МБ'],
    ['Пиковый движок GPU системы', 'AverageSystemGpuBusyPercent', 1, '%'], ['CPU системы', 'AverageSystemCpuPercent', 1, '%'], ['RAM системы', 'AverageSystemMemoryPercent', 1, '%'], ['Занято RAM системы', 'AverageSystemUsedMemoryGb', 2, ' ГБ'],
    ['Загрузка GPU', 'AverageGpuLoadPercent', 1, '%'], ['Температура GPU', 'AverageGpuTemperatureC', 1, ' °C'], ['Hotspot GPU', 'AverageGpuHotspotTemperatureC', 1, ' °C'], ['Температура VRAM', 'AverageGpuMemoryTemperatureC', 1, ' °C'],
    ['Потребление GPU', 'AverageGpuPowerWatts', 1, ' Вт'], ['Частота GPU', 'AverageGpuClockMhz', 0, ' МГц'], ['Вентилятор GPU', 'AverageGpuFanPercent', 0, '%'],
  ]
  const processes = (benchmark.processes || []).filter(process => `${process.name} ${process.windowTitle}`.toLowerCase().includes(processQuery.toLowerCase()))
  const liveSamples = benchmark.liveSamples || []
  const pctDelta = (before, current) => before != null && current != null && Number(before) > 0 ? (Number(current) - Number(before)) / Number(before) * 100 : null
  const fmtPct = value => value == null ? '—' : `${value > 0 ? '+' : ''}${value.toFixed(1)}%`
  const optimization = (() => {
    if (!baseline || !after) return null
    const fps = pctDelta(baseline.AverageFps, after.AverageFps)
    const low = pctDelta(baseline.OnePercentLowFps, after.OnePercentLowFps)
    const ultraLow = pctDelta(baseline.PointOnePercentLowFps, after.PointOnePercentLowFps)
    const stutterBefore = Number(baseline.StutterPercent || 0)
    const stutterAfter = Number(after.StutterPercent || 0)
    const stutterDelta = stutterAfter - stutterBefore
    const verdict = benchmark.comparisonWarnings
      ? 'Условия замеров отличаются — сравнение предварительное.'
      : fps != null && low != null && fps >= 2 && low >= 0 && stutterDelta <= 0.5
        ? 'Улучшение: средний FPS и 1% low выросли, статтеры не ухудшились.'
        : fps != null && low != null && (fps <= -2 || low <= -5 || stutterDelta >= 1)
          ? 'Ухудшение: есть падение FPS/1% low или рост статтеров.'
          : 'Без выраженного эффекта: изменения небольшие или разнонаправленные.'
    return { fps: fmtPct(fps), low: fmtPct(low), ultraLow: fmtPct(ultraLow), stutter: `${stutterDelta > 0 ? '+' : ''}${stutterDelta.toFixed(1)} п.п.`, verdict }
  })()
  const sparkPath = (key, maxValue) => {
    const values = liveSamples.map(sample => sample[key]).filter(value => value != null && Number.isFinite(Number(value)))
    if (values.length < 2) return ''
    return values.map((value, index) => `${index ? 'L' : 'M'} ${(index * 100 / (values.length - 1)).toFixed(2)} ${(38 - Math.min(100, Math.max(0, Number(value) / maxValue * 100)) * .34).toFixed(2)}`).join(' ')
  }
  return <div className="module-workspace benchmark-workspace">
    <section className="benchmark-control panel"><div><div className="panel-kicker">PRESENTMON / КАДРЫ + ТЕЛЕМЕТРИЯ</div><h2>Сравнение производительности</h2><p>Автомонитор фиксирует активное окно игры независимо от папки установки, измеряет кадры и собирает телеметрию. При запуске монитор ждёт, пока ты перейдёшь из HeroTweaker в игру.</p></div><div className="benchmark-controls"><label>Длительность<input type="number" min="15" max="600" step="15" value={benchmark.duration || 60} disabled={benchmark.isAutoTracking} onChange={e => send('benchmarkDuration', { value: Number(e.target.value) })}/><small>секунд</small></label><label>Повторы<input type="number" min="1" max="3" step="1" value={benchmark.runs || 3} disabled={benchmark.isCapturing || benchmark.isAutoTracking} onChange={e => send('benchmarkRuns', { value: Number(e.target.value) })}/><small>раза</small></label><button className={benchmark.isAutoTracking?'action-primary':'action-secondary'} disabled={benchmark.isCapturing && !benchmark.isAutoTracking} onClick={() => send('benchmarkAutoTrack')}>{benchmark.isAutoTracking?'Остановить автомонитор':'Автомонитор игры'}</button><button className="action-secondary" disabled={benchmark.isCapturing || benchmark.isAutoTracking || benchmark.isSelectingForeground} onClick={() => send('benchmarkAutoSelect')}>{benchmark.isSelectingForeground ? 'Переключись в игру…' : 'Подхватить активное окно'}</button><button className="action-secondary" disabled={!benchmark.isCapturing || benchmark.isAutoTracking} onClick={() => send('benchmarkCancel')}>Отменить замер</button><button className="action-secondary" disabled={benchmark.isCapturing || benchmark.isAutoTracking} onClick={() => send('benchmarkImport', { kind: 'baseline' })}>Импорт ДО</button></div></section>
    <section className="benchmark-process-panel panel"><div className="section-head"><div><div className="panel-kicker">ОТКРЫТЫЕ ПРИЛОЖЕНИЯ</div><h2>Цель захвата</h2></div><div className="benchmark-process-actions"><input aria-label="Поиск запущенных приложений" placeholder="Найти игру или процесс" value={processQuery} onChange={e => setProcessQuery(e.target.value)}/><button className="action-secondary" disabled={benchmark.isCapturing || benchmark.isAutoTracking} onClick={() => send('benchmarkRefreshProcesses')}>Обновить список</button></div></div><select className="benchmark-process-select" value={benchmark.selectedProcessId || ''} disabled={benchmark.isAutoTracking} onChange={e => send('benchmarkSelectProcess', { processId: Number(e.target.value) })}><option value="">Выбери активное приложение…</option>{processes.map(process => <option key={process.processId} value={process.processId}>{process.name} — {process.windowTitle} · PID {process.processId} · {format(process.workingSetMb, 0, ' МБ')}</option>)}</select><small className="benchmark-process-hint">{benchmark.isAutoTracking ? benchmark.autoStatus : benchmark.selectedProcessId ? 'Игра выбрана. PresentMon измерит кадры, а телеметрия соберёт CPU, RAM, GPU и доступные датчики.' : 'Нажми «Автомонитор игры», чтобы система сама дождалась игры на переднем плане; остальные процессы можно выбрать вручную.'}</small></section>
    {benchmark.isCapturing && <div className="capture-state"><span className="loader-ring"/>{benchmark.status}</div>}
    {(benchmark.isCapturing || liveSamples.length > 0) && <section className="panel benchmark-live"><div className="section-head"><div><div className="panel-kicker">ТЕКУЩАЯ СЕССИЯ · СРЕЗ РАЗ В СЕКУНДУ</div><h2>Нагрузка во время игры</h2></div><span className="device-state"><i/>{benchmark.isCapturing ? 'ЗАПИСЬ' : 'ЗАВЕРШЕНО'}</span></div><div className="benchmark-live-grid">{[['CPU системы','systemCpu','systemCpu','%',100],['GPU движок игры','gameGpu','gameGpu','%',100],['RAM системы','systemRam','systemMemoryPercent',' ГБ',100],['CPU игры','gameCpu','gameCpu','%',100]].map(([label,key,chartKey,unit,max])=>{ const sample=liveSamples.at(-1); const value=sample?.[key]; return <div className="benchmark-live-card" key={key}><small>{label}</small><b>{format(value, key==='systemRam'?1:0, unit)}</b><svg viewBox="0 0 100 42" preserveAspectRatio="none" role="img" aria-label={`График ${label}`}><path className="benchmark-live-gridline" d="M0 37H100 M0 20H100"/><path className="benchmark-live-line" d={sparkPath(chartKey,max)}/></svg></div>})}</div><small className="benchmark-process-hint">Срезов телеметрии: {benchmark.liveSampleCount || 0}. GPU-датчики: {benchmark.gpuSensorStatus || 'ожидание первого среза'}. Прочерки означают, что счётчик не предоставлен Windows или драйвером.</small></section>}
    {benchmark.autoResult&&<section className="panel benchmark-auto-result"><div className="section-head"><div><div className="panel-kicker">ПОСЛЕДНЯЯ АВТОМАТИЧЕСКАЯ СЕССИЯ</div><h2>{benchmark.autoResult.ExecutableName || 'Игра'}</h2></div><div className="fps-delta">{format(benchmark.autoResult.AverageFps,1,' FPS')}</div></div><div className="benchmark-stats">{[['1% low',benchmark.autoResult.OnePercentLowFps],['0.1% low',benchmark.autoResult.PointOnePercentLowFps],['P99 frametime',benchmark.autoResult.P99FrameTimeMs]].map(([label,value])=><div key={label}><small>{label}</small><b>{format(value,2,label.includes('frametime')?' мс':' FPS')}</b></div>)}</div><div className="benchmark-findings"><b>Локальный анализ сигналов</b>{(benchmark.autoResult.DiagnosticFindings||[]).map((finding,index)=><p key={index}><span>•</span>{finding}</p>)}</div></section>}
    <div className="benchmark-pair">{[["ДО / BASELINE", baseline, 'baseline'], ["ПОСЛЕ / AFTER", after, 'after']].map(([label, result, kind]) => <section className={`panel benchmark-card ${result ? 'benchmark-ready' : ''}`} key={kind}><div className="section-head"><div><div className="panel-kicker">{label}</div><h2>{result?.ExecutableName || 'Замер не сохранён'}</h2></div><button className={kind === 'after' ? 'action-primary' : 'action-secondary'} disabled={benchmark.isCapturing || !benchmark.selectedProcessId} onClick={() => send('benchmarkCapture', { kind, processId: Number(benchmark.selectedProcessId) })}>{kind === 'after' ? 'Замер ПОСЛЕ' : 'Замер ДО'}<ArrowRight size={13}/></button></div>{result ? <><div className="benchmark-meta"><span>{result.SourceFileName}</span><span>{Number(result.SampleCount).toLocaleString('ru-RU')} кадров · {Number(result.TelemetrySampleCount || 0).toLocaleString('ru-RU')} срезов</span></div>{(result.RunSummaryText || result.ConditionsSummary) && <div className="benchmark-conditions"><span>{result.RunSummaryText}</span>{result.ConditionsSummary && <span>{result.ConditionsSummary}</span>}</div>}{result.PrimaryDiagnosis && <div className="benchmark-diagnosis"><b>Вероятная причина</b><span>{result.PrimaryDiagnosis}</span>{result.DiagnosisConfidence && <small>Достоверность: {result.DiagnosisConfidence}</small>}{result.DiagnosisExplanation && <p>{result.DiagnosisExplanation}</p>}{Array.isArray(result.Recommendations) && result.Recommendations.length > 0 && <div className="benchmark-recommendations"><b>Как исправить или проверить</b>{result.Recommendations.map((recommendation, index) => <div key={index}><strong>{recommendation.Title}</strong><span>{recommendation.Details}</span></div>)}</div>}</div>}<div className="benchmark-stats">{metrics.slice(0,4).map(([title,key,digits,unit]) => <div key={key}><small>{title}</small><b>{format(result[key],digits,unit)}</b></div>)}</div><div className="benchmark-telemetry-grid">{metrics.slice(4).map(([title,key,digits,unit]) => <div key={key}><small>{title}</small><b>{format(result[key],digits,unit)}</b></div>)}</div>{result.DiagnosticFindings?.length>0&&<div className="benchmark-findings"><b>Сигналы для проверки · эвристическая оценка</b>{result.DiagnosticFindings.map((finding,index)=><p key={index}><span>•</span>{finding}</p>)}</div>}<button className="text-action import-action" onClick={() => send('benchmarkImport', { kind })}>Импортировать другой CSV<ArrowRight size={12}/></button></> : <div className="empty-inline"><AudioWaveform size={17}/>Выбери активное приложение выше, вернись в игру после старта записи. Одинаковая сцена делает сравнение полезнее.</div>}</section>)}</div>
    {baseline && after && <section className="panel benchmark-compare"><div className="section-head"><div><div className="panel-kicker">ИЗМЕРЕННЫЕ ДАННЫЕ</div><h2>До / после</h2></div><div className="fps-delta">{benchmark.averageDelta}</div></div>{benchmark.comparisonWarnings && <div className="benchmark-warning">{benchmark.comparisonWarnings}</div>}{optimization && <div className="benchmark-optimization"><div className="benchmark-optimization-head"><b>Разница ДО → ПОСЛЕ</b><span>{optimization.verdict}</span></div><div className="benchmark-optimization-grid"><div><small>Средний FPS</small><b>{optimization.fps}</b></div><div><small>1% low</small><b>{optimization.low}</b></div><div><small>0.1% low</small><b>{optimization.ultraLow}</b></div><div><small>Статтеры</small><b>{optimization.stutter}</b></div></div></div>}{(baseline.PrimaryDiagnosis || after.PrimaryDiagnosis) && <div className="benchmark-diagnosis-compare"><div><small>ПРИЧИНА ДО</small><span>{baseline.PrimaryDiagnosis || '—'}</span></div><div><small>ПРИЧИНА ПОСЛЕ</small><span>{after.PrimaryDiagnosis || '—'}</span></div></div>}<div className="compare-table"><div className="compare-head"><span>МЕТРИКА</span><span>ДО</span><span>ПОСЛЕ</span><span>ИЗМЕНЕНИЕ</span></div>{metrics.map(([title,key,digits,unit]) => { const before = baseline[key], current = after[key]; const delta = before == null || current == null ? null : current - before; return <div className="compare-row" key={key}><span>{title}</span><b>{format(before,digits,unit)}</b><b>{format(current,digits,unit)}</b><small>{delta == null ? 'Недоступно' : `${delta > 0 ? '+' : ''}${format(delta,digits,unit)}`}</small></div> })}</div><p className="sensor-note">Счётчики, недоступные драйверу или Windows, остаются прочерками. В сравнении используются только значения из CSV/телеметрии.</p></section>}
    <div className="benchmark-status"><span className="status-dot"/>{benchmark.status || 'Ожидание первого замера'}</div>
  </div>
}

function ApplicationsModule({ data }) {
  const apps = data.applications || { catalog: [], installed: [], leftovers: [], uwp: [], tab: 0 }
  const [catalogQuery, setCatalogQuery] = useState('')
  const [uwpQuery, setUwpQuery] = useState('')
  const [storeQuery, setStoreQuery] = useState('')
  const [selectedStoreCandidate, setSelectedStoreCandidate] = useState(null)
  const [selectedUwpRemoval, setSelectedUwpRemoval] = useState(null)
  const [selectedUwpResidues, setSelectedUwpResidues] = useState(new Set())
  const catalog = (apps.catalog || []).filter(item => `${item.name} ${item.category} ${item.description}`.toLowerCase().includes(catalogQuery.toLowerCase()))
  const uwp = (apps.uwp || []).filter(item => `${item.name} ${item.publisher} ${item.status}`.toLowerCase().includes(uwpQuery.toLowerCase()))
  useEffect(() => setSelectedUwpResidues(new Set((apps.uwpResidues || []).map(item => item.id))), [apps.uwpResidues])
  const tabs = [['Каталог', 0], ['Установленные', 1], ['Остатки', 2], ['Приложения Windows', 3]]
  return <div className="module-workspace service-workspace">
    <section className="panel module-toolbar"><div><div className="panel-kicker">ПРИЛОЖЕНИЯ / WINGET И ДЕИНСТАЛЛЯЦИЯ</div><h2>Программы и пакеты</h2></div><div className="segmented-tabs">{tabs.map(([label, index]) => <button key={index} className={apps.tab === index ? 'segment-active' : ''} onClick={() => send('appsTab', { index })}>{label}{index === 1 && apps.selectedUninstallCount > 0 ? ` · ${apps.selectedUninstallCount}` : ''}</button>)}</div></section>
    {apps.tab === 0 && <>
      <div className="module-toolbar plain-toolbar"><div className="module-count">{catalog.length} предложений в проверенном каталоге</div><label className="module-search"><Search size={14}/><input value={catalogQuery} onChange={event => setCatalogQuery(event.target.value)} placeholder="Имя, издатель или категория"/></label></div>
      <div className="catalog-grid">{catalog.map(item => <article className="panel catalog-item" key={item.id}><div className="app-glyph"><PackageOpen size={18}/></div><div className="catalog-copy"><span className="micro-label">{item.category || 'WINGET'}</span><h3>{item.name}</h3><p>{item.description}</p><small>{item.id}</small></div><button className="action-secondary" disabled={item.isInstalling || data.isGlobalBusy} onClick={() => send('moduleAction', { command: 'installCatalogApp', id: item.id })}>{item.isInstalling ? 'Установка…' : <><Download size={13}/>Установить</>}</button></article>)}{!catalog.length && <div className="empty-inline panel">В каталоге нет совпадений по этому запросу.</div>}</div>
    </>}
    {apps.tab === 1 && <>
      <div className="module-toolbar plain-toolbar"><div><div className="module-count">{apps.installed?.length || 0} программ в текущем представлении</div><small className="soft-note">Выбери несколько строк и запусти пакетное удаление одной командой.</small></div><div className="module-actions"><label className="module-search"><Search size={14}/><input value={apps.search || ''} onChange={event => send('appsSearch', { value: event.target.value })} placeholder="Фильтр по установленным"/></label><button className="action-secondary" onClick={() => send('moduleAction', { command: 'refreshApps' })}><RefreshCw size={14}/>Обновить</button><button className="action-primary" disabled={!apps.selectedUninstallCount || data.isGlobalBusy} onClick={() => send('moduleAction', { command: 'uninstallApps' })}><Trash2 size={14}/>Удалить выбранные · {apps.selectedUninstallCount || 0}</button></div></div>
      <section className="panel table-panel"><div className="app-table app-table-head"><span>ПРОГРАММА</span><span>ВЕРСИЯ</span><span>ИЗДАТЕЛЬ</span><span>РАЗМЕР</span><span>ВЫБРАТЬ</span></div><div className="app-table-body">{apps.installed?.map(item => <label className="app-table app-row" key={item.id}><span className="app-name"><b>{item.name}</b><small>{item.removalStatus || item.installDate || 'Приложение Windows'}</small></span><span>{item.version || '—'}</span><span className="ellipsize">{item.publisher || '—'}</span><span>{item.size || '—'}</span><input type="checkbox" checked={item.isSelected} onChange={event => send('appTarget', { kind: 'installed', id: item.id, value: event.target.checked })}/></label>)}{!apps.installed?.length && <div className="empty-workspace"><PackageCheck size={18}/>Нажми «Обновить», чтобы получить список программ.</div>}</div></section>
    </>}
    {apps.tab === 2 && <>
      <div className="module-toolbar plain-toolbar"><div><div className="module-count">Остатки и восстановление системных приложений</div><small className="soft-note">Остатки удаляются по выбранным путям. Восстановление Store и UWP повторно регистрирует системные пакеты.</small></div><div className="module-actions"><button className="action-secondary" disabled={data.isGlobalBusy} onClick={() => send('moduleAction', { command: 'scanLeftovers' })}><Search size={14}/>Найти остатки</button><button className="action-primary" disabled={!apps.selectedLeftoverCount || data.isGlobalBusy} onClick={() => send('moduleAction', { command: 'removeLeftovers' })}><Trash2 size={14}/>Удалить выбранные · {apps.selectedLeftoverCount || 0}</button></div></div>
      <section className="panel leftovers-list">{apps.leftovers?.length ? apps.leftovers.map(item => <label className="leftover-row" key={item.id}><input type="checkbox" checked={item.isSelected} onChange={event => send('appTarget', { kind: 'leftover', id: item.id, value: event.target.checked })}/><div><b>{item.program}</b><small>{item.path}</small></div><span>{item.kind}</span></label>) : <div className="empty-workspace"><PackageCheck size={18}/>{apps.hasLeftovers ? 'Найденные остатки не содержат доступных элементов.' : 'Сканирование не запускалось. После удаления программ проверь остаточные записи.'}</div>}</section>
      <div className="app-repair-actions"><button className="action-secondary" disabled={data.isGlobalBusy} onClick={() => send('storeRestore')}><Store size={14}/>Восстановить регистрацию Store</button><button className="action-secondary" disabled={data.isGlobalBusy} onClick={() => send('storeCacheReset')}><RefreshCw size={14}/>Сбросить кэш Store</button><button className="action-secondary" disabled={data.isGlobalBusy} onClick={() => send('moduleAction', { command: 'restoreUwp' })}><PackageCheck size={14}/>Перерегистрировать системные UWP</button><small className="soft-note">Удаление Microsoft Store Windows не поддерживает. Управление удалением отключено, чтобы не повредить канал установки и обновления приложений.</small></div>
    </>}
    {apps.tab === 3 && <>
      <div className="module-toolbar plain-toolbar"><div><div className="module-count">{uwp.length} встроенных пакетов Microsoft</div><small className="soft-note">Если локальный пакетный файл удалён, ищи приложение в официальном Microsoft Store через WinGet.</small></div><div className="module-actions"><label className="module-search"><Search size={14}/><input value={uwpQuery} onChange={event => setUwpQuery(event.target.value)} placeholder="Фильтр пакетов"/></label><label className="module-search store-query"><Store size={14}/><input value={storeQuery} onChange={event => setStoreQuery(event.target.value)} placeholder="Поиск в Microsoft Store"/></label><button className="action-primary" disabled={!storeQuery.trim()||apps.storeSearchBusy||apps.storeInstallBusy||apps.uwpBusy} onClick={()=>send('uwpStoreSearch',{packageName:storeQuery})}><Search size={13}/>{apps.storeSearchBusy?'Поиск…':'Искать в Store'}</button><button className="action-secondary" disabled={apps.storeInstallBusy||apps.uwpBusy} onClick={() => send('uwpRefresh')}><RefreshCw size={14}/>{apps.uwpBusy?'Выполняется…':'Обновить список'}</button></div></div>
      <section className="panel uwp-list"><div className="uwp-list-head"><span>ПРИЛОЖЕНИЕ</span><span>ВЕРСИЯ</span><span>СОСТОЯНИЕ</span><span>ДЕЙСТВИЕ</span></div>{uwp.map(item=><article className="uwp-row" key={item.name}><div className="uwp-app"><PackageCheck size={16}/><span><b>{item.name.replace(/^Microsoft\./,'').replaceAll('.',' ')}</b><small>{item.name} · {item.publisher || 'Microsoft'}</small></span></div><span>{item.version || '—'}</span><span className={item.isInstalled?'uwp-installed':'uwp-staged'}>{item.status}</span><button className={item.canRemove?'action-secondary':'action-primary'} disabled={data.isGlobalBusy || apps.storeSearchBusy || apps.storeInstallBusy || apps.uwpBusy || (!item.canInstall && !item.canRemove && !item.canSearchStore)} onClick={()=>item.canRemove?setSelectedUwpRemoval(item):item.canSearchStore&&!item.canInstall?send('uwpStoreSearch',{packageName:item.name}):send('uwpAction',{packageName:item.name,action:'install'})}>{item.canRemove?<><Trash2 size={13}/>Удалить</>:item.canInstall?<><Download size={13}/>Установить</>:item.canSearchStore?<><Store size={13}/>Найти в Store</>:'Недоступно'}</button></article>)}{!uwp.length&&<div className="empty-workspace"><PackageCheck size={18}/>Пакеты не загружены или поиск не дал результатов. Используй поле поиска выше, чтобы проверить Microsoft Store.</div>}</section>
      {!!apps.uwpResidues?.length && <section className="panel uwp-residues"><div className="section-head"><div><div className="panel-kicker">ТОЧНЫЕ ОСТАТКИ ПАКЕТА</div><h2>{apps.uwpResiduePackageName}</h2></div><div className="module-actions"><button className="action-secondary" disabled={apps.uwpBusy||apps.storeInstallBusy} onClick={()=>send('uwpCleanupScan',{packageName:apps.uwpResiduePackageName})}><RefreshCw size={13}/>Пересканировать</button><button className="action-primary" disabled={!selectedUwpResidues.size||data.isGlobalBusy||apps.uwpBusy||apps.storeInstallBusy} onClick={()=>send('uwpCleanupApply',{packageName:apps.uwpResiduePackageName,ids:[...selectedUwpResidues]})}><Trash2 size={13}/>Очистить · {selectedUwpResidues.size}</button></div></div><p>Проверь каждый объект. Служба попадёт в список только если её исполняемый файл находится в каталоге удалённого пакета.</p>{apps.uwpResidues.map(item=><label className="uwp-residue-row" key={item.id}><input type="checkbox" checked={selectedUwpResidues.has(item.id)} onChange={event=>setSelectedUwpResidues(current=>{const next=new Set(current);event.target.checked?next.add(item.id):next.delete(item.id);return next})}/><span><b>{item.kind}</b><small>{item.description}</small><code>{item.path}</code></span></label>)}</section>}
      {!!apps.storeCandidates?.length && <section className="panel store-candidates"><div><div className="panel-kicker">MICROSOFT STORE / РЕЗУЛЬТАТЫ WINGET</div><p>Проверь название и идентификатор: установка будет выполнена только из официального источника Microsoft Store.</p></div>{apps.storeCandidates.map(item=><article key={item.id}><span><b>{item.name}</b><small>{item.id} · {item.version}</small></span><button className="action-primary" disabled={apps.storeInstallBusy||apps.uwpBusy} onClick={()=>setSelectedStoreCandidate(item)}><Download size={13}/>Выбрать</button></article>)}</section>}
      {selectedStoreCandidate && <div className="repair-modal-backdrop" role="presentation"><section className="repair-modal" role="dialog" aria-modal="true"><div className="panel-kicker">ПОДТВЕРЖДЕНИЕ УСТАНОВКИ</div><h2>{selectedStoreCandidate.name}</h2><p>Приложение будет установлено через официальный источник Microsoft Store.</p><div className="repair-change"><b>Идентификатор Store</b><span>{selectedStoreCandidate.id}</span></div><div className="repair-modal-actions"><button className="action-secondary" onClick={()=>setSelectedStoreCandidate(null)}>Отмена</button><button className="action-primary" disabled={apps.storeInstallBusy||apps.uwpBusy} onClick={()=>{send('uwpStoreInstall',{productId:selectedStoreCandidate.id});setSelectedStoreCandidate(null)}}>{apps.storeInstallBusy?'Установка…':'Подтвердить установку'}</button></div></section></div>}
      {selectedUwpRemoval && <div className="repair-modal-backdrop" role="presentation" onMouseDown={event=>{if(event.target===event.currentTarget)setSelectedUwpRemoval(null)}}><section className="repair-modal" role="dialog" aria-modal="true"><div className="panel-kicker">УДАЛЕНИЕ UWP-ПАКЕТА</div><h2>{selectedUwpRemoval.name.replace(/^Microsoft\./,'').replaceAll('.',' ')}</h2><p>Удалится из текущего профиля{selectedUwpRemoval.isProvisioned?' и из образа Windows для новых профилей':''}. После этого будет выполнен поиск точных остатков: данных приложения, ключей реестра с точным именем пакета и связанных служб. Найденное можно будет просмотреть и отметить отдельно.</p><div className="repair-confirm-note">Данные приложения могут содержать локальные настройки и сохранения. Общие компоненты Windows и службы вне каталога пакета не затрагиваются.</div><div className="repair-modal-actions"><button className="action-secondary" onClick={()=>setSelectedUwpRemoval(null)}>Отмена</button><button className="action-primary" disabled={data.isGlobalBusy||apps.uwpBusy||apps.storeInstallBusy} onClick={()=>{send('uwpAction',{packageName:selectedUwpRemoval.name,action:'remove'});setSelectedUwpRemoval(null)}}><Trash2 size={13}/>Удалить пакет</button></div></section></div>}
    </>}
  </div>
}

function RepairModule({ data }) {
  const repair = data.repair || { profiles: [], isBusy: false }
  const [selected, setSelected] = useState(null)
  const profile = repair.profiles.find(item => item.id === selected)
  return <div className="module-workspace repair-workspace">
    <section className="panel repair-intro"><div className="panel-kicker"><ShieldCheck size={14}/>ВОССТАНОВЛЕНИЕ СОВМЕСТИМОСТИ</div><h2>Вернуть Windows к исходному поведению</h2><p>Выбери сценарий, проверь конкретные изменения и только потом подтверди их. Это помогает откатить параметры HeroTweaker, которые могли повлиять на игру или приложение.</p></section>
    <div className="repair-profile-grid">{repair.profiles.map(item=><article className="panel repair-profile" key={item.id}><div className="repair-profile-icon"><Wrench size={17}/></div><div className="repair-profile-copy"><h3>{item.name}</h3><p>{item.description}</p><small>{item.changes.length ? `${item.changes.length} параметров к восстановлению${item.requiresRestart ? ' · потребуется перезагрузка' : ''}` : 'Изменений не требуется'}</small></div><button className="action-primary" disabled={repair.isBusy || !item.changes.length} onClick={()=>setSelected(item.id)}>{item.changes.length?'Проверить изменения':'Всё восстановлено'}<ArrowRight size={14}/></button></article>)}</div>
    <section className="panel repair-note"><b>Границы восстановления</b><p>Профили управляют только перечисленными твиками HeroTweaker. Они не отменяют изменения других программ или ручные настройки. Для Majestic некоторые оверлеи сами по себе могут мешать запуску, поэтому приложение не будет включать Game Bar или запись экрана автоматически.</p></section>
    {profile && <div className="repair-modal-backdrop" role="presentation" onMouseDown={event=>{if(event.target===event.currentTarget)setSelected(null)}}><section className="repair-modal" role="dialog" aria-modal="true"><div className="panel-kicker">ПРЕДПРОСМОТР И ПОДТВЕРЖДЕНИЕ</div><h2>{profile.name}</h2><p>{profile.description}</p><div className="repair-change-list">{profile.changes.map(change=><article className="repair-change" key={change.id}><div><b>{change.name}</b><small>{change.reason}</small></div><span>{change.currentState?'Включён → отключить':'Ожидание → отменить'}</span></article>)}</div><div className="repair-confirm-note">Будет обработано параметров: {profile.changes.length}.{profile.requiresRestart?' После завершения рекомендуется перезагрузить ПК.':''}</div><div className="repair-modal-actions"><button className="action-secondary" onClick={()=>setSelected(null)}>Отмена</button><button className="action-primary" disabled={repair.isBusy||!profile.changes.length} onClick={()=>{send('repairApply',{profileId:profile.id});setSelected(null)}}>Подтвердить и начать</button></div></section></div>}
  </div>
}

function StartupModule({ data }) {
  const startup = data.startup || { items: [] }
  return <div className="module-workspace service-workspace">
    <section className="panel module-toolbar"><div><div className="panel-kicker">АВТОЗАПУСК WINDOWS</div><h2>{startup.count || 0} записей <span className="inline-subtle">· {startup.highImpactCount || 0} с высоким влиянием</span></h2><p className="soft-note">Состояние меняется для выбранной записи в реестре или папке автозагрузки.</p></div><button className="action-secondary" disabled={startup.isScanning} onClick={() => send('moduleAction', { command: 'scanStartup' })}><RefreshCw size={14}/>{startup.isScanning ? 'Сканирование…' : 'Пересканировать'}</button></section>
    <section className="panel startup-list">{startup.items?.length ? startup.items.map(item => <article className="startup-row" key={item.id}><div className={`startup-led ${item.isEnabled ? 'led-on' : ''}`}/><div className="startup-copy"><div className="startup-title"><b>{item.name}</b><span className={`impact-tag ${item.impact?.includes('ВЫСОКОЕ') ? 'impact-high' : item.impact?.includes('СРЕДНЕЕ') ? 'impact-medium' : ''}`}>{item.impact}</span><small>{item.publisher}</small></div><small className="startup-command">{item.command || item.location}</small></div><label className="toggle-control"><input type="checkbox" checked={item.isEnabled} disabled={startup.isScanning} onChange={event => send('startupTarget', { id: item.id, value: event.target.checked })}/><i/></label></article>) : <div className="empty-workspace"><Activity size={18}/>{startup.isScanning ? 'Собираю записи Run и папок автозагрузки…' : 'Записи автозагрузки не загружены. Запусти пересканирование.'}</div>}</section>
  </div>
}

function DriversModule({ data }) {
  const drivers = data.drivers || { logs: [] }
  const commands = [
    ['driverSearch', 'Поиск в Windows Update', Search], ['driverBackup', 'Экспорт драйверов', Download],
    ['driverRestore', 'Импорт из резервной копии', PackageCheck], ['installVCRuntimes', 'Visual C++ Runtime', PackageOpen],
    ['rescanPnp', 'Пересканировать устройства', RefreshCw], ['installDriverFolder', 'Установка из каталога', Store],
  ]
  return <div className="module-workspace service-workspace">
    <section className="panel module-toolbar"><div><div className="panel-kicker">ДРАЙВЕРЫ / УСТРОЙСТВА И ПАКЕТЫ</div><h2>Обслуживание оборудования</h2><p className="soft-note">Обновления поступают через Windows Update. Резервные копии драйверов можно экспортировать и восстановить.</p></div><span className={`device-state ${drivers.isRunning ? 'device-busy' : ''}`}><i/>{drivers.isRunning ? 'ВЫПОЛНЯЕТСЯ' : 'ГОТОВ'}</span></section>
    <div className="driver-command-grid">{commands.map(([command, label, Icon]) => <button className="panel driver-command" key={command} disabled={drivers.isRunning} onClick={() => send('moduleAction', { command })}><span><Icon size={17}/></span><b>{label}</b><ArrowRight size={14}/></button>)}</div>
    {drivers.hasUpdates && <section className="panel update-driver-banner"><div><div className="panel-kicker">ОБНОВЛЕНИЯ НАЙДЕНЫ</div><p>{drivers.status}</p></div><button className="action-primary" disabled={drivers.isRunning} onClick={() => send('moduleAction', { command: 'installDriverUpdates' })}><Download size={14}/>Установить</button></section>}
    <section className="panel log-panel"><div className="section-head"><div><div className="panel-kicker">ЖУРНАЛ ВЫПОЛНЕНИЯ</div><h2>Операции с драйверами</h2></div><span className="quiet-count">{drivers.logs?.length || 0} событий</span></div><div className="module-log">{drivers.logs?.length ? drivers.logs.map((item, index) => <div className={`log-row log-${item.level?.toLowerCase()}`} key={`${item.time}-${index}`}><time>{item.time}</time><b>{item.prefix}</b><span>{item.message}</span></div>) : <div className="empty-workspace">Результаты команд будут отображаться здесь.</div>}</div></section>
  </div>
}

function DeveloperModule({ data }) {
  const dev = data.developer || { components: [], paths: [] }
  return <div className="module-workspace service-workspace">
    <section className="panel module-toolbar"><div><div className="panel-kicker">DEVELOPER DOCTOR / PATH</div><h2>Аудит среды разработки</h2><p className="soft-note">Проверка доступности компиляторов, SDK и записей переменной PATH.</p></div><button className="action-secondary" disabled={dev.isScanning} onClick={() => send('moduleAction', { command: 'scanDeveloper' })}><RefreshCw size={14}/>{dev.isScanning ? 'Сканирование…' : 'Пересканировать'}</button></section>
    <div className="dev-component-grid">{dev.components?.map(item => <article className="panel dev-component" key={item.id}><div className={`dev-status dev-${item.statusCode?.toLowerCase()}`}/><div><span className="micro-label">{item.status}</span><h3>{item.name}</h3><b>{item.version}</b><small>{item.path || item.details}</small></div></article>)}</div>
    <section className="panel dev-inspector"><div className="section-head"><div><div className="panel-kicker">РАЗРЕШЕНИЕ КОМАНДЫ</div><h2>Где находится исполняемый файл?</h2></div><span className="quiet-count">PATH · {dev.paths?.length || 0} записей · {dev.brokenPaths || 0} проблем</span></div><div className="dev-command-form"><label className="module-search"><Command size={14}/><input value={dev.inspectInput || ''} onChange={event => send('inspectInput', { value: event.target.value })} placeholder="Например: python, dotnet, git"/></label><button className="action-primary" disabled={dev.isScanning || !dev.inspectInput} onClick={() => send('moduleAction', { command: 'inspectCommand' })}>Найти в PATH<ArrowRight size={14}/></button></div>
      {dev.inspectResult && <div className={`inspect-result ${dev.inspectResult.found ? 'inspect-found' : 'inspect-missing'}`}><span>{dev.inspectResult.found ? 'НАЙДЕНО' : 'НЕ НАЙДЕНО'}</span><b>{dev.inspectResult.path}</b>{dev.inspectResult.version && <small>{dev.inspectResult.version}</small>}</div>}
      <div className="path-list">{dev.paths?.map((item, index) => <div className="path-row" key={`${item.scope}-${item.path}-${index}`}><span className={`path-state ${!item.exists ? 'path-missing' : item.duplicate ? 'path-duplicate' : ''}`}>{item.status}</span><small>{item.scope}</small><code>{item.path}</code></div>)}{!dev.paths?.length && <div className="empty-workspace">Записи PATH загрузятся после аудита окружения.</div>}</div>
      {dev.brokenPaths > 0 && <div className="dev-clean-action"><span>Найдено проблемных записей: <b>{dev.brokenPaths}</b></span><button className="action-secondary" disabled={dev.isScanning} onClick={() => send('moduleAction', { command: 'cleanBrokenPaths' })}><Trash2 size={14}/>Очистить PATH</button></div>}
    </section>
  </div>
}

function SettingsModule({ data }) {
  const settings = data.settings || { themes: [], history: [] }
  return <div className="module-workspace service-workspace settings-workspace">
    <section className="panel themes-panel"><div className="section-head"><div><div className="panel-kicker">ВНЕШНИЙ ВИД</div><h2>Цветовой профиль</h2></div><span className="quiet-count">Сохраняется в текущем сеансе</span></div><div className="theme-options">{settings.themes?.map(theme => <button key={theme.id} className={`theme-option ${settings.selectedThemeId === theme.id ? 'theme-selected' : ''}`} onClick={() => send('themeSelect', { id: theme.id })}><i style={{ background: theme.color }}/><span><b>{theme.name}</b><small>{theme.description}</small></span>{settings.selectedThemeId === theme.id && <span className="theme-check">АКТИВЕН</span>}</button>)}</div></section>
    <section className="panel updates-panel"><div className="section-head"><div><div className="panel-kicker">SELF UPDATE</div><h2>Обновление HeroTweaker</h2></div><span className="version-chip">v{data.version}</span></div><div className="update-status">{settings.updateStatus || 'Состояние обновлений пока не проверено.'}</div>{settings.isUpdateInstalling && <div className="progress-track"><i style={{ width: `${settings.updateProgress || 0}%` }}/></div>}<div className="module-actions"><button className="action-secondary" disabled={settings.isUpdateChecking || settings.isUpdateInstalling} onClick={() => send('moduleAction', { command: 'checkUpdates' })}><RefreshCw size={14}/>{settings.updateActionText || 'Проверить обновления'}</button>{settings.hasUpdateAvailable && <><button className="action-primary" disabled={!settings.canInstallUpdate} onClick={() => send('moduleAction', { command: 'installUpdate' })}><Download size={14}/>Скачать и установить</button><button className="action-secondary" onClick={() => send('moduleAction', { command: 'openRelease' })}>Открыть релиз</button></>}</div></section>
    <section className="panel maintenance-panel"><div className="section-head"><div><div className="panel-kicker">СОСТОЯНИЕ И ВОССТАНОВЛЕНИЕ</div><h2>Обслуживание</h2></div><span className="quiet-count">DiskTree кэш · {settings.diskCache || '—'}</span></div><div className="maintenance-actions"><button className="action-secondary" onClick={() => send('moduleAction', { command: 'restorePoint' })}><ShieldCheck size={14}/>Создать точку восстановления</button><button className="action-secondary" onClick={() => send('moduleAction', { command: 'cleanDiskCache' })}><Trash2 size={14}/>Очистить кэш DiskTree</button></div></section>
    <section className="panel audit-panel"><div className="section-head"><div><div className="panel-kicker">ЖУРНАЛ ИЗМЕНЕНИЙ</div><h2>Транзакции конфигурации</h2></div><span className="quiet-count">{settings.history?.length || 0} записей</span></div><div className="audit-history">{settings.history?.map(item => <article className="history-row" key={item.id}><div className={`history-state ${item.isRolledBack ? '' : item.isApplied ? 'history-applied' : ''}`}/><div><b>{item.name}</b><small>{item.time} · {item.category} · {item.details}</small></div>{item.isApplied && !item.isRolledBack && <button className="text-action" disabled={data.isGlobalBusy} onClick={() => send('moduleAction', { command: 'rollback', id: item.id })}>Откатить<ArrowRight size={13}/></button>}</article>)}{!settings.history?.length && <div className="empty-workspace">Здесь появятся применённые изменения и доступные операции отката.</div>}</div></section>
  </div>
}

function ModuleSurface({ active, data, openSection }) {
  const icon = navGroups.flatMap(g => g.items).find(i => i.id === active)?.icon || MonitorCog
  const Icon = icon
  return <section className="module-placeholder panel">
    <div className="module-glyph"><Icon size={24}/></div><div className="panel-kicker">РАБОЧАЯ ОБЛАСТЬ</div><h2>{active}</h2><p>Этот раздел пока не подключён. Остальные системные модули остаются доступны из навигации.</p>
    <div className="module-status"><span className="status-dot"/>{data.status || 'Ожидание'}</div>
    <div className="module-actions"><button className="action-primary" onClick={() => openSection('Информация')}>К сводке<ArrowRight size={15}/></button></div>
  </section>
}

export default App;
