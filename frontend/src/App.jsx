import React, { useEffect, useMemo, useRef, useState } from 'react'
import {
  Activity, AppWindow, ArrowDownRight, ArrowRight, ArrowUpRight, AudioWaveform, Check,
  ChevronDown, ChevronRight, CircleHelp, Command, Copy, Cpu, Database, Disc3, Download, ExternalLink, Gauge, HardDrive,
  Info, Layers3, MemoryStick, MonitorCog, Network, PackageCheck, PackageOpen, PanelLeftClose,
  PanelLeftOpen, Plus, RefreshCw, Search, Settings2, ShieldCheck, Store, Trash2,
  Wrench, X, FlaskConical, Usb, RotateCcw, FileText
} from 'lucide-react'

const navGroups = [
  { label: 'Система', items: [
    { id: 'Информация', name: 'Сводка', icon: Layers3 },
    { id: 'Производительность', name: 'Производительность', icon: Gauge },
    { id: 'Приватность', name: 'Приватность', icon: ShieldCheck },
    { id: 'Службы', name: 'Службы Windows', icon: Activity },
    { id: 'Интерфейс', name: 'Интерфейс Windows', icon: Settings2 },
  ]},
  { label: 'Оборудование', items: [
    { id: 'Диск', name: 'Накопители', icon: HardDrive },
    { id: 'Реестр', name: 'Реестр', icon: Database },
    { id: 'AMD GPU', name: 'AMD GPU', icon: MonitorCog },
    { id: 'NVIDIA GPU', name: 'NVIDIA GPU', icon: MonitorCog },
    { id: 'Сеть & Пинг', name: 'Сеть', icon: Network },
  ]},
  { label: 'Обслуживание', items: [
    { id: 'Приложения', name: 'Приложения', icon: AppWindow },
    { id: 'Автозагрузка', name: 'Автозагрузка', icon: Activity },
    { id: 'Драйверы', name: 'Драйверы', icon: MonitorCog },
    { id: 'Обновления', name: 'Обновления', icon: ArrowDownRight },
    { id: 'Профили', name: 'Профили и защита', icon: Layers3 },
  ]},
  { label: 'Инструменты', items: [
    { id: 'Бенчмарк', name: 'Бенчмарк', icon: AudioWaveform },
    { id: 'Экспериментальное', name: 'Экспериментальное', icon: FlaskConical },
    { id: 'Починка', name: 'Починка игр и приложений', icon: Wrench },
    { id: 'Developer', name: 'Среда разработки', icon: Command },
    { id: 'Настройки', name: 'Настройки', icon: Settings2 },
  ]},
]

const themeWallpapers = {
  SlateCyan: {
    secondary: '#34D399',
    tertiary: '#A78BFA',
    primaryAlpha: '.22',
    secondaryAlpha: '.14',
    tertiaryAlpha: '.16',
    primarySize: '58% 48%',
    secondarySize: '48% 46%',
    tertiarySize: '44% 44%',
    secondaryPos: '12% 92%',
    tertiaryPos: '88% 84%',
    pattern: 'repeating-linear-gradient(118deg, rgba(255,255,255,.022) 0 1px, transparent 1px 92px)',
    blobA: { size: '44vw', x: '-12vw', y: '-16vw', opacity: '.42' },
    blobB: { size: '40vw', x: '-10vw', y: '-18vw', opacity: '.34' },
  },
  EmeraldSage: {
    secondary: '#10B981',
    tertiary: '#A7F3D0',
    primaryAlpha: '.20',
    secondaryAlpha: '.16',
    tertiaryAlpha: '.12',
    primarySize: '62% 56%',
    secondarySize: '50% 54%',
    tertiarySize: '42% 40%',
    secondaryPos: '86% 16%',
    tertiaryPos: '20% 88%',
    pattern: 'repeating-radial-gradient(circle at 14% 82%, rgba(52,211,153,.05) 0 1px, transparent 1px 96px)',
    blobA: { size: '46vw', x: '-14vw', y: '-12vw', opacity: '.36' },
    blobB: { size: '42vw', x: '-8vw', y: '-14vw', opacity: '.30' },
  },
  AmethystViolet: {
    secondary: '#7C3AED',
    tertiary: '#F472B6',
    primaryAlpha: '.24',
    secondaryAlpha: '.18',
    tertiaryAlpha: '.14',
    primarySize: '60% 52%',
    secondarySize: '46% 54%',
    tertiarySize: '50% 46%',
    secondaryPos: '18% 14%',
    tertiaryPos: '82% 82%',
    pattern: 'repeating-linear-gradient(135deg, rgba(167,139,250,.035) 0 1px, transparent 1px 84px), repeating-linear-gradient(45deg, rgba(244,114,182,.025) 0 1px, transparent 1px 132px)',
    blobA: { size: '48vw', x: '-14vw', y: '-14vw', opacity: '.40' },
    blobB: { size: '44vw', x: '-12vw', y: '-16vw', opacity: '.36' },
  },
  SunsetAmber: {
    secondary: '#F97316',
    tertiary: '#FB7185',
    primaryAlpha: '.20',
    secondaryAlpha: '.16',
    tertiaryAlpha: '.14',
    primarySize: '70% 42%',
    secondarySize: '56% 38%',
    tertiarySize: '46% 44%',
    secondaryPos: '14% 88%',
    tertiaryPos: '86% 74%',
    pattern: 'linear-gradient(180deg, rgba(251,191,36,.07), transparent 34%, rgba(251,113,133,.05) 70%, transparent), repeating-linear-gradient(0deg, rgba(251,191,36,.03) 0 1px, transparent 1px 120px)',
    blobA: { size: '46vw', x: '-10vw', y: '-18vw', opacity: '.34' },
    blobB: { size: '42vw', x: '-12vw', y: '-12vw', opacity: '.38' },
  },
  NordicFrost: {
    secondary: '#38BDF8',
    tertiary: '#E0F2FE',
    primaryAlpha: '.22',
    secondaryAlpha: '.14',
    tertiaryAlpha: '.12',
    primarySize: '58% 54%',
    secondarySize: '44% 52%',
    tertiarySize: '52% 38%',
    secondaryPos: '86% 18%',
    tertiaryPos: '22% 80%',
    pattern: 'repeating-linear-gradient(90deg, rgba(224,242,254,.035) 0 2px, transparent 2px 98px), linear-gradient(180deg, rgba(56,189,248,.06), transparent 48%)',
    blobA: { size: '48vw', x: '-10vw', y: '-20vw', opacity: '.38' },
    blobB: { size: '44vw', x: '-10vw', y: '-14vw', opacity: '.32' },
  },
  CrimsonRose: {
    secondary: '#E11D48',
    tertiary: '#C084FC',
    primaryAlpha: '.22',
    secondaryAlpha: '.16',
    tertiaryAlpha: '.15',
    primarySize: '56% 50%',
    secondarySize: '48% 52%',
    tertiarySize: '46% 44%',
    secondaryPos: '16% 86%',
    tertiaryPos: '86% 20%',
    pattern: 'repeating-linear-gradient(122deg, rgba(251,113,133,.04) 0 1px, transparent 1px 76px), repeating-linear-gradient(58deg, rgba(192,132,252,.026) 0 1px, transparent 1px 128px)',
    blobA: { size: '44vw', x: '-14vw', y: '-16vw', opacity: '.40' },
    blobB: { size: '42vw', x: '-12vw', y: '-16vw', opacity: '.34' },
  },
  Titanium: {
    secondary: '#64748B',
    tertiary: '#CBD5E1',
    primaryAlpha: '.14',
    secondaryAlpha: '.10',
    tertiaryAlpha: '.08',
    primarySize: '60% 52%',
    secondarySize: '48% 48%',
    tertiarySize: '44% 44%',
    secondaryPos: '14% 88%',
    tertiaryPos: '86% 82%',
    pattern: 'repeating-linear-gradient(0deg, rgba(255,255,255,.032) 0 1px, transparent 1px 72px), repeating-linear-gradient(90deg, rgba(255,255,255,.032) 0 1px, transparent 1px 72px)',
    blobA: { size: '42vw', x: '-12vw', y: '-16vw', opacity: '.24' },
    blobB: { size: '38vw', x: '-10vw', y: '-16vw', opacity: '.22' },
  },
}

function hexToRgbCsv(hex, fallback = '56, 189, 248') {
  const match = String(hex || '').match(/#?([\da-f]{2})([\da-f]{2})([\da-f]{2})/i)
  return match ? `${parseInt(match[1], 16)}, ${parseInt(match[2], 16)}, ${parseInt(match[3], 16)}` : fallback
}

const fallback = {
  version: '', selectedCategory: 'Информация', health: null, healthText: 'Собираю данные системы',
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

function renderInlineMarkdown(text, keyPrefix = 'md') {
  const source = String(text || '')
  const nodes = []
  const pattern = /(\*\*[^*]+\*\*|__[^_]+__|`[^`]+`|\[[^\]]+\]\([^)]+\))/g
  let lastIndex = 0
  let tokenIndex = 0
  let match
  while ((match = pattern.exec(source)) !== null) {
    if (match.index > lastIndex) nodes.push(source.slice(lastIndex, match.index))
    const token = match[0]
    const key = `${keyPrefix}-${tokenIndex++}`
    if (token.startsWith('**') || token.startsWith('__')) {
      nodes.push(<strong key={key}>{renderInlineMarkdown(token.slice(2, -2), `${key}-b`)}</strong>)
    } else if (token.startsWith('`')) {
      nodes.push(<code key={key}>{token.slice(1, -1)}</code>)
    } else {
      const link = token.match(/^\[([^\]]+)\]\(([^)]+)\)$/)
      nodes.push(link ? <a key={key} href={link[2]} target="_blank" rel="noreferrer">{link[1]}</a> : token)
    }
    lastIndex = pattern.lastIndex
  }
  if (lastIndex < source.length) nodes.push(source.slice(lastIndex))
  return nodes
}

function parseChangelogBlocks(text) {
  const lines = String(text || '').replace(/\r\n?/g, '\n').split('\n')
  const blocks = []
  let i = 0
  while (i < lines.length) {
    const raw = lines[i]
    const trimmed = raw.trim()
    if (!trimmed) { i++; continue }
    if (trimmed.startsWith('```')) {
      i++
      const code = []
      while (i < lines.length && !lines[i].trim().startsWith('```')) { code.push(lines[i]); i++ }
      if (i < lines.length) i++
      blocks.push({ type: 'code', text: code.join('\n') })
      continue
    }
    const heading = trimmed.match(/^(#{1,6})\s+(.*)$/)
    if (heading) {
      blocks.push({ type: 'heading', level: heading[1].length, text: heading[2].trim() })
      i++
      continue
    }
    if (/^(-{3,}|\*{3,}|_{3,})$/.test(trimmed)) {
      blocks.push({ type: 'hr' })
      i++
      continue
    }
    if (/^[-*+]\s+/.test(trimmed)) {
      const items = []
      while (i < lines.length) {
        const current = lines[i]
        const item = current.match(/^(\s*)[-*+]\s+(.+)$/)
        if (!item) {
          if (!current.trim()) {
            let next = i + 1
            while (next < lines.length && !lines[next].trim()) next++
            if (next < lines.length && /^\s*[-*+]\s+/.test(lines[next])) { i = next; continue }
          }
          break
        }
        items.push({ indent: item[1].replace(/\t/g, '  ').length, text: item[2].trim() })
        i++
      }
      blocks.push({ type: 'list', ordered: false, items })
      continue
    }
    if (/^\d+[.)]\s+/.test(trimmed)) {
      const items = []
      while (i < lines.length) {
        const current = lines[i]
        const item = current.match(/^(\s*)\d+[.)]\s+(.+)$/)
        if (!item) {
          if (!current.trim()) {
            let next = i + 1
            while (next < lines.length && !lines[next].trim()) next++
            if (next < lines.length && /^\s*\d+[.)]\s+/.test(lines[next])) { i = next; continue }
          }
          break
        }
        items.push({ indent: item[1].replace(/\t/g, '  ').length, text: item[2].trim() })
        i++
      }
      blocks.push({ type: 'list', ordered: true, items })
      continue
    }
    if (/^>\s?/.test(trimmed)) {
      const quote = []
      while (i < lines.length && /^>\s?/.test(lines[i].trim())) {
        quote.push(lines[i].trim().replace(/^>\s?/, ''))
        i++
      }
      blocks.push({ type: 'quote', text: quote.join(' ') })
      continue
    }
    const paragraph = []
    while (i < lines.length) {
      const current = lines[i].trim()
      if (!current || /^(#{1,6})\s+/.test(current) || /^([-*+]|\d+[.)])\s+/.test(current) || current.startsWith('```') || current.startsWith('>')) break
      paragraph.push(current)
      i++
    }
    blocks.push({ type: 'paragraph', text: paragraph.join(' ') })
  }
  return blocks
}

function ChangelogDocument({ text }) {
  const blocks = useMemo(() => parseChangelogBlocks(text), [text])
  return <div className="changelog-doc">
    {blocks.map((block, index) => {
      if (block.type === 'heading') {
        const Heading = block.level <= 1 ? 'h3' : block.level === 2 ? 'h4' : 'h5'
        return <Heading key={index} className={`changelog-heading changelog-level-${Math.min(block.level, 3)}`}>{renderInlineMarkdown(block.text, `h-${index}`)}</Heading>
      }
      if (block.type === 'list') {
        const List = block.ordered ? 'ol' : 'ul'
        return <List key={index} className={`changelog-list ${block.ordered ? 'changelog-ordered' : ''}`}>{block.items.map((item, itemIndex) => <li key={`${index}-${itemIndex}`} className={item.indent > 0 ? 'changelog-nested' : ''} style={item.indent > 0 ? { marginLeft: `${Math.min(24, item.indent * 4)}px` } : undefined}>{renderInlineMarkdown(item.text, `li-${index}-${itemIndex}`)}</li>)}</List>
      }
      if (block.type === 'hr') return <hr key={index} className="changelog-rule"/>
      if (block.type === 'quote') return <blockquote key={index} className="changelog-quote">{renderInlineMarkdown(block.text, `q-${index}`)}</blockquote>
      if (block.type === 'code') return <pre key={index} className="changelog-code"><code>{block.text}</code></pre>
      return <p key={index} className="changelog-paragraph">{renderInlineMarkdown(block.text, `p-${index}`)}</p>
    })}
  </div>
}

function useDesktopBridge() {
  const [state, setState] = useState(fallback)
  useEffect(() => {
    const host = window.chrome?.webview
    if (!host) {
      setState(s => ({ ...s, systemReady: false, status: 'Режим предпросмотра — нет соединения с Windows' }))
      return
    }
    const onMessage = e => {
      if (e.data?.type === 'snapshot') setState(s => ({ ...s, ...e.data.payload }))
      if (e.data?.type === 'patch') setState(s => ({ ...s, ...e.data.payload }))
      if (e.data?.type === 'settingsPatch' && e.data.payload) setState(s => ({ ...s, settings: { ...(s.settings || {}), ...e.data.payload } }))
      if (e.data?.type === 'diskProgress') setState(s => ({ ...s, disk: { ...s.disk, ...e.data.payload.disk } }))
      if (e.data?.type === 'applyProgress') setState(s => ({ ...s, ...e.data.payload }))
      if (e.data?.type === 'driversPatch' && e.data.payload?.drivers) setState(s => ({ ...s, drivers: { ...(s.drivers || {}), ...e.data.payload.drivers } }))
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
      point = { x: point.x + (target.x - point.x) * 0.08, y: point.y + (target.y - point.y) * 0.08 }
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

function BrandLogo() {
  return <svg className="brand-logo" viewBox="0 0 32 32" aria-hidden="true">
    <rect className="brand-logo-panel" x="1" y="1" width="30" height="30" rx="7"/>
    <path className="brand-logo-crest" d="M16 3.75 L25.75 7.625 L24.625 18.25 L16 27.75 L7.375 18.25 L6.25 7.625 Z"/>
    <path className="brand-logo-h" d="M11.625 9.75 L14.625 9.75 L13.5 21 L10.5 21 Z M19.125 9.75 L22.125 9.75 L21 21 L18 21 Z M13.8 14.25 L18.925 14.25 L18.75 17.25 L13.625 17.25 Z"/>
  </svg>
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
  const stageRef = useRef(null)
  const previousPage = useRef('Информация')
  const filteredGroups = useMemo(() => navGroups.map(g => ({ ...g, items: g.items.filter(i => `${i.name} ${i.id}`.toLowerCase().includes(query.toLowerCase())) })).filter(g => g.items.length), [query])
  const activeNav = navGroups.flatMap(group => group.items).find(item => item.id === active)
  const pageTitle = active === 'Информация' ? 'Обзор системы' : (activeNav?.name || active)
  const systemMaker = data.systemManufacturer && !data.systemManufacturer.startsWith('Производитель не определён') ? data.systemManufacturer : null

  useEffect(() => {
    if (data.selectedCategory && data.selectedCategory !== active) setActive(data.selectedCategory)
  }, [data.selectedCategory])
  useEffect(() => {
    if (previousPage.current !== active) {
      const order = navGroups.flatMap(group => group.items.map(item => item.id))
      setPageDirection(order.indexOf(active) >= order.indexOf(previousPage.current) ? 'right' : 'left')
      if (stageRef.current) stageRef.current.scrollTop = 0
      previousPage.current = active
    }
  }, [active])
  useEffect(() => {
    const themes = data.theme?.themes || data.settings?.themes
    const selectedThemeId = data.theme?.selectedThemeId || data.settings?.selectedThemeId
    const selected = themes?.find(theme => theme.id === selectedThemeId)
    if (!selected) return
    const hex = selected.color || '#38BDF8'
    const rgb = hexToRgbCsv(hex)
    const wallpaper = themeWallpapers[selected.id] || themeWallpapers.SlateCyan
    const secondaryRgb = hexToRgbCsv(wallpaper.secondary || selected.glowColor, rgb)
    const tertiaryRgb = hexToRgbCsv(wallpaper.tertiary || hex, rgb)
    const root = document.documentElement
    root.dataset.theme = selected.id
    root.style.setProperty('--accent', hex)
    root.style.setProperty('--accent-rgb', rgb)
    root.style.setProperty('--accent-dim', `rgba(${rgb}, .13)`)
    root.style.setProperty('--glow', selected.glowColor || hex)
    root.style.setProperty('--app-canvas', selected.windowBgColor || '#0B0F19')
    root.style.setProperty('--app-wash', selected.sidebarBgColor || '#070A10')
    root.style.setProperty('--surface-solid', selected.cardBgColor || '#111827')
    root.style.setProperty('--surface-hover', selected.cardHoverColor || '#1E293B')
    root.style.setProperty('--border', `${selected.borderColor || '#1E293B'}99`)
    root.style.setProperty('--wall-primary-rgb', rgb)
    root.style.setProperty('--wall-secondary-rgb', secondaryRgb)
    root.style.setProperty('--wall-tertiary-rgb', tertiaryRgb)
    root.style.setProperty('--wall-primary-alpha', wallpaper.primaryAlpha)
    root.style.setProperty('--wall-secondary-alpha', wallpaper.secondaryAlpha)
    root.style.setProperty('--wall-tertiary-alpha', wallpaper.tertiaryAlpha)
    root.style.setProperty('--wall-primary-size', wallpaper.primarySize)
    root.style.setProperty('--wall-secondary-size', wallpaper.secondarySize)
    root.style.setProperty('--wall-tertiary-size', wallpaper.tertiarySize)
    root.style.setProperty('--wall-secondary-pos', wallpaper.secondaryPos)
    root.style.setProperty('--wall-tertiary-pos', wallpaper.tertiaryPos)
    root.style.setProperty('--wall-pattern', wallpaper.pattern || 'none')
    root.style.setProperty('--wall-backdrop', `linear-gradient(135deg, ${selected.sidebarBgColor || '#070A10'} 0%, ${selected.windowBgColor || '#0B0F19'} 54%, ${selected.cardBgColor || '#111827'} 100%)`)
    root.style.setProperty('--wall-blob-a-size', wallpaper.blobA.size)
    root.style.setProperty('--wall-blob-a-x', wallpaper.blobA.x)
    root.style.setProperty('--wall-blob-a-y', wallpaper.blobA.y)
    root.style.setProperty('--wall-blob-a-opacity', wallpaper.blobA.opacity)
    root.style.setProperty('--wall-blob-b-size', wallpaper.blobB.size)
    root.style.setProperty('--wall-blob-b-x', wallpaper.blobB.x)
    root.style.setProperty('--wall-blob-b-y', wallpaper.blobB.y)
    root.style.setProperty('--wall-blob-b-opacity', wallpaper.blobB.opacity)
  }, [data.theme?.selectedThemeId, data.settings?.selectedThemeId])
  useEffect(() => {
    if (!data.toast?.id) return
    setToast({ ...data.toast, leaving: false })
    const exit = setTimeout(() => setToast(current => current?.id === data.toast.id ? { ...current, leaving: true } : current), data.toast.duration || 5000)
    const clear = setTimeout(() => setToast(current => current?.id === data.toast.id ? null : current), (data.toast.duration || 5000) + 240)
    return () => { clearTimeout(exit); clearTimeout(clear) }
  }, [data.toast?.id])
  useEffect(() => {
    const key = e => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault()
        setCollapsed(false)
        window.setTimeout(() => searchRef.current?.focus(), 0)
      }
      if (e.key === 'Escape') { setQuery(''); searchRef.current?.blur() }
    }
    window.addEventListener('keydown', key); return () => window.removeEventListener('keydown', key)
  }, [])

  const openSection = id => { setActive(id); setQuery(''); send('navigate', { category: id }) }
  const allGroups = filteredGroups.map(g => g.label === 'Оборудование' ? { ...g, items: g.items.filter(i => i.id === 'Диск' || i.id === 'Реестр' || i.id === 'Сеть & Пинг' || (i.id === 'AMD GPU' && data.gpuVendor === 'AMD') || (i.id === 'NVIDIA GPU' && data.gpuVendor === 'NVIDIA')) } : g).filter(g => g.items.length)

  return <div className="app-shell" ref={ambientRef}>
    <div className="ambient-wash" aria-hidden="true" />
    <header className="titlebar" onPointerDown={e => { if (e.button === 0 && !e.target.closest('button')) send('windowDrag') }} onDoubleClick={() => send('window', { action: 'maximize' })}>
      <div className="brand-mark"><BrandLogo /></div>
      <div className="brand-copy"><strong>HeroTweaker</strong><span>Системная утилита{data.version ? ` · v${data.version}` : ''}</span></div>
      <div className="titlebar-spacer" />
      <div className="health-gauge" title="Оценка оптимизации"><span>Оптимизация</span><div className="health-segments">{[...Array(10)].map((_, index) => <i key={index} className={data.health != null && data.health >= (index + 1) * 10 ? 'on' : ''} />)}</div><b>{data.health == null ? '—' : data.health}</b></div>
      <div className="telemetry-chip"><span className="signal signal-cyan"/><span>ЦП</span><b>{data.cpu == null ? '—' : `${Math.round(data.cpu)}%`}</b></div>
      <div className="telemetry-chip"><span className="signal signal-violet"/><span>ОЗУ</span><b>{data.ram == null ? '—' : `${Math.round(data.ram)}%`}</b></div>
      <div className="titlebar-actions"><WindowButton title="Свернуть" action="minimize">−</WindowButton><WindowButton title="Развернуть" action="maximize">□</WindowButton><WindowButton title="Закрыть" action="close" danger><X size={16}/></WindowButton></div>
    </header>

    <div className={`work-area ${collapsed ? 'work-area-collapsed' : ''}`}>
      <aside className={`sidebar ${collapsed ? 'sidebar-collapsed' : ''}`}>
        <div className="sidebar-topline"><span>Разделы</span><button className="icon-button" title={collapsed ? 'Развернуть меню' : 'Свернуть меню'} onClick={() => setCollapsed(v => !v)}>{collapsed ? <PanelLeftOpen size={16}/> : <PanelLeftClose size={16}/>}</button></div>
        {!collapsed && <div className="quick-search"><Search size={16}/><input ref={searchRef} value={query} onChange={e => setQuery(e.target.value)} placeholder="Поиск по разделам"/><kbd>Ctrl K</kbd></div>}
        <nav className="nav-groups">
          {allGroups.map(group => <section className="nav-group" key={group.label}>
            {!collapsed && <div className="group-label">{group.label}</div>}
            {group.items.map(item => { const Icon = item.icon; return <button key={item.id} className={`nav-item ${active === item.id ? 'nav-active' : ''}`} title={collapsed ? item.name : undefined} onClick={() => openSection(item.id)}><Icon size={16} strokeWidth={1.5}/>{!collapsed && <span>{item.name}</span>}</button> })}
          </section>)}
        </nav>
        <div className="sidebar-bottom"><div className="connection-state"><span className={`signal ${data.systemReady ? 'signal-green' : 'signal-cyan'}`}/>{!collapsed && <span>{data.systemReady ? 'Система подключена' : data.status?.startsWith('Режим предпросмотра') ? 'Режим предпросмотра' : 'Сбор данных'}</span>}</div></div>
      </aside>

      <main className="main-stage" ref={stageRef}>
        <div className="stage-top">
          <div><div className="breadcrumb"><span>HeroTweaker</span><ChevronRight size={16}/><span>{pageTitle}</span></div><h1>{pageTitle}</h1><p>{active === 'Информация' ? 'Состояние оборудования и быстрый доступ к обслуживанию' : (data.categorySubtitle || 'Рабочая область системного инструмента')}</p></div>
          <button className="icon-button help-button" title="Справка" onClick={() => send('action', { command: 'help' })}><CircleHelp size={16}/></button>
        </div>

        <div key={active} className={`page-transition page-enter-${pageDirection}`}>
          {active === 'Информация' ? <Overview data={data} openSection={openSection}/>
            : active === 'Диск' ? <DiskModule data={data}/>
              : ['AMD GPU', 'NVIDIA GPU'].includes(active) ? <GpuModule data={data} active={active}/>
                : active === 'Сеть & Пинг' ? <NetworkModule data={data}/>
                  : active === 'Бенчмарк' ? <BenchmarkModule data={data}/>
                    : active === 'Приложения' ? <ApplicationsModule data={data}/>
                      : active === 'Автозагрузка' ? <StartupModule data={data}/>
                        : active === 'Реестр' ? <RegistryModule data={data}/>
: active === 'Драйверы' ? <DriversModule data={data}/>
                          : active === 'Developer' ? <DeveloperModule data={data}/>
                            : active === 'Профили' ? <ProfilesModule data={data}/>
                            : active === 'Настройки' ? <SettingsModule data={data}/>
                              : active === 'Починка' ? <RepairModule data={data}/>
                                : active === 'Экспериментальное' ? <ExperimentalModule data={data}/>
                                : ['Производительность', 'Приватность', 'Службы', 'Интерфейс', 'Обновления'].includes(active) ? <TweakModule active={active} data={data}/>
                                : <ModuleSurface active={active} data={data} openSection={openSection}/>}
        </div>
      </main>

      <aside className="inspector">
        <div className="inspector-head"><span>Системная сводка</span><span className="inspector-state">каждые 3 с</span></div>
        <div className="inspector-section">
          <span className="micro-label">Операционная система</span>
          <strong>{data.osName}</strong>
          <small>Сборка {data.osBuild || '—'} · {data.osArchitecture || '—'}</small>
        </div>
        <div className="inspector-section">
          <span className="micro-label">Процессор</span>
          <strong>{data.cpuName}</strong>
          <small>{data.threads || '—'} логических потоков</small>
        </div>
        <div className="inspector-section">
          <span className="micro-label">Оперативная память</span>
          <strong>{data.totalRam || 'RAM —'}</strong>
          <small>{data.ramDetails && data.ramDetails !== '—' ? `Используется: ${data.ramDetails}` : 'Текущая загрузка RAM появится после сбора телеметрии'}</small>
        </div>
        <div className="inspector-section">
          <span className="micro-label">Система и плата</span>
          <strong>{systemMaker ? `${systemMaker} ` : ''}{data.systemModel}</strong>
          <small>{data.motherboard}</small>
          <small>BIOS {data.biosVersion}</small>
        </div>
        <div className="inspector-section">
          <span className="micro-label">Графический адаптер</span>
          <strong>{data.gpuName}</strong>
          <small>{data.gpuVendor || 'Вендор не определён'} · {data.gpuType}</small>
          <small>{data.gpuMemory?.startsWith('VRAM') ? data.gpuMemory : `VRAM ${data.gpuMemory}`} · драйвер {data.gpuDriverVersion}</small>
        </div>
        <div className="inspector-section">
          <span className="micro-label">Системный том</span>
          <strong>{data.systemDrive?.name || data.systemDrive?.rootPath || 'Не определён'}</strong>
          <small>{data.systemDrive ? `${data.systemDrive.free} свободно из ${data.systemDrive.total}` : 'Сведения о системном томе недоступны'}</small>
        </div>
        <div className="inspector-bottom"><ShieldCheck size={16}/><span>Действия выполняются локально</span></div>
      </aside>
    </div>
    <TweakApplyBar apply={data.tweakApply}/>
    <GlobalProgressBar progress={data.globalProgress} hidden={!!data.tweakApply?.active || !!data.tweakApply?.status}/>
    {toast && <div className={`toast toast-${toast.kind} ${toast.leaving ? 'toast-leaving' : ''}`} role="status"><Info size={16}/><span>{toast.message}</span><button onClick={() => { const id = toast.id; setToast(current => ({ ...current, leaving: true })); setTimeout(() => setToast(current => current?.id === id ? null : current), 240) }}><X size={16}/></button></div>}
  </div>
}

function TweakApplyBar({ apply }) {
  if (!apply?.active && !apply?.status) return null
  const running = !!apply.active && (apply.tone || 'running') === 'running'
  const tone = apply.tone || 'running'
  const pct = Math.max(0, Math.min(100, Number(apply.progress || 0)))
  const total = Number(apply.total || 0)
  const done = Number(apply.done || 0)
  return <div className={`apply-bar apply-bar-${tone}`} role="status" aria-live="polite">
    <div className="apply-bar-head">
      <div className="apply-bar-title"><Wrench size={15}/><span>{apply.status || 'Применение изменений…'}</span></div>
      <div className="apply-bar-meta">{total > 0 && <span className="apply-bar-count">{done} / {total}</span>}<b>{Math.round(pct)}%</b></div>
    </div>
    <div className={`apply-bar-track ${running ? 'apply-bar-track-running' : ''}`}>
      <i className="apply-bar-fill" style={{ width: `${pct}%` }}/>
    </div>
  </div>
}

function GlobalProgressBar({ progress, hidden }) {
  if (hidden || !progress?.active) return null
  const pct = Math.max(0, Math.min(100, Number(progress.progress || 0)))
  const indeterminate = !!progress.indeterminate || pct <= 0
  return <div className="apply-bar apply-bar-global" role="status" aria-live="polite">
    <div className="apply-bar-head">
      <div className="apply-bar-title"><Activity size={15}/><span>{progress.status || 'Выполняется действие…'}</span></div>
      <div className="apply-bar-meta">{indeterminate ? <span>выполняется…</span> : <b>{Math.round(pct)}%</b>}</div>
    </div>
    <div className={`apply-bar-track ${indeterminate ? 'apply-bar-track-running' : ''}`}>
      <i className="apply-bar-fill" style={{ width: indeterminate ? '0%' : `${pct}%` }}/>
    </div>
  </div>
}

function Metric({ icon: Icon, label, value, detail, history = [], color = 'blue' }) {
  const points = history.length > 1
    ? history.slice(-35).map((sample, index, values) => `${(index / (values.length - 1)) * 300},${38 - (Math.max(0, Math.min(100, sample)) / 100) * 34}`).join(' ')
    : ''
  const area = points ? `0,40 ${points} 300,40` : ''
  return <div className={`metric metric-${color}`}><div className="metric-head"><span><Icon size={16}/>{label}</span></div><div className="metric-value">{value}<small>{detail}</small></div><svg className="sparkline" viewBox="0 0 300 40" preserveAspectRatio="none" aria-hidden="true">{points && <><polygon points={area} className="spark-area"/><polyline points={points} className="spark-line"/></>}</svg></div>
}

function Overview({ data, openSection }) {
  const [recommendationsOpen, setRecommendationsOpen] = useState(false)
  const recommendations = data.healthRecommendations || []
  const busy = !!data.isGlobalBusy || !!data.globalProgress?.active || !!data.tweakApply?.active
  const globalProgress = data.globalProgress
  const inlineProgressVisible = !!globalProgress?.active && !data.tweakApply?.active && !data.tweakApply?.status
  const inlineIndeterminate = !!globalProgress?.indeterminate || !(Number(globalProgress?.progress || 0) > 0)
  const inlinePct = Math.max(0, Math.min(100, Number(globalProgress?.progress || 0)))
  return <div className="overview-grid">
    <section className="overview-intro panel panel-main">
      <div className="panel-kicker">Оценка оптимизации</div>
      <div className="health-row"><div className="health-meter"><svg viewBox="0 0 96 96" aria-hidden="true"><circle cx="48" cy="48" r="42" className="health-track"/><circle cx="48" cy="48" r="42" className="health-value" style={{ strokeDasharray: 263.9, strokeDashoffset: 263.9 - (Math.max(0, Math.min(100, data.health ?? 0)) / 100) * 263.9 }}/></svg><div><span>{data.health ?? '—'}</span><small>из 100</small></div></div><div className="health-summary"><h2>{data.healthText || 'Анализ состояния системы'}</h2><p>Активных параметров: {data.activeTweaks ?? 0} · отключённых служб: {data.disabledServices ?? 0}</p><div className="health-actions"><button className="action-primary" disabled={busy} onClick={() => send('action', { command: 'analyzeSystem' })}><Activity size={16}/>Пересчитать оценку</button><button className="action-secondary" onClick={() => setRecommendationsOpen(true)}><ShieldCheck size={16}/>Посмотреть рекомендации</button></div></div></div>
      <div className="quick-actions"><span className="quick-actions-label">Быстрые действия</span><button disabled={busy} onClick={() => send('action', { command: 'createRestorePoint' })}><ShieldCheck size={16}/>Точка восстановления</button><button disabled={busy} onClick={() => send('action', { command: 'cleanTemp' })}><Trash2 size={16}/>Очистить временные файлы</button><button disabled={busy} onClick={() => send('action', { command: 'cleanTempAndRam' })}><MemoryStick size={16}/>Temp и RAM</button><button disabled={busy} onClick={() => send('action', { command: 'rebootSafeMode' })} title="Сохранить работу и перезагрузить ПК в безопасный режим"><RotateCcw size={16}/>Безопасный режим</button><button onClick={() => openSection('Производительность')}><Wrench size={16}/>Настроить систему</button></div>
      {inlineProgressVisible && <div className="overview-action-progress" role="status" aria-live="polite">
        <div className="apply-bar-head"><div className="apply-bar-title"><Activity size={14}/><span>{globalProgress.status || 'Выполняется действие…'}</span></div><div className="apply-bar-meta">{inlineIndeterminate ? <span>выполняется…</span> : <b>{Math.round(inlinePct)}%</b>}</div></div>
        <div className={`apply-bar-track ${inlineIndeterminate ? 'apply-bar-track-running' : ''}`}><i className="apply-bar-fill" style={{ width: inlineIndeterminate ? '0%' : `${inlinePct}%` }}/></div>
      </div>}
    </section>
    <Metric icon={Cpu} label="Процессор" value={data.cpu == null ? '—' : `${Math.round(data.cpu)}%`} detail={data.cpu == null ? 'сбор данных' : 'общая загрузка'} history={data.cpuHistory} color="blue"/>
    <Metric icon={MemoryStick} label="Оперативная память" value={data.ram == null ? '—' : `${Math.round(data.ram)}%`} detail={data.ramDetails || 'сбор данных'} history={data.ramHistory} color="violet"/>
    <section className="panel drives-panel"><div className="section-head"><div><div className="panel-kicker">Хранение</div><h2>Накопители</h2></div><button className="text-action" onClick={() => openSection('Диск')}>Открыть анализ диска<ArrowRight size={16}/></button></div>{data.drives?.length ? <div className="drive-list">{data.drives.slice(0, 4).map(d => <div className="drive-row" key={d.rootPath}><div className="drive-icon"><Disc3 size={16}/></div><div className="drive-meta"><strong>{d.displayName || d.rootPath}</strong><span>{d.availableFreeSpace} свободно · {d.totalSize}</span><div className="drive-track"><i style={{ width: `${d.usedPercentage}%` }}/></div></div><b>{Math.round(d.usedPercentage)}%</b></div>)}</div> : <div className="empty-inline"><HardDrive size={18}/><span>{data.driveStatus || 'Получаю инвентаризацию томов…'}</span></div>}</section>
    <section className="panel machine-panel"><div className="panel-kicker">Аппаратная конфигурация</div><h2>{data.cpuName}</h2><div className="machine-tags"><span><Cpu size={16}/>{data.threads || '—'} потоков</span><span><MemoryStick size={16}/>{data.totalRam || 'RAM —'}</span></div><div className="hardware-row"><span>GPU</span><strong>{data.gpuName}</strong><button className="subtle-arrow" onClick={() => openSection(data.gpuVendor === 'AMD' ? 'AMD GPU' : data.gpuVendor === 'NVIDIA' ? 'NVIDIA GPU' : 'Драйверы')}><ArrowUpRight size={16}/></button></div></section>
    <section className="panel activity-panel"><div className="section-head"><div><div className="panel-kicker">Обслуживание</div><h2>Инструменты</h2></div><span className="quiet-count">4 действия</span></div><div className="tool-grid"><button disabled={busy} onClick={() => send('action', { command: 'sfcScan' })}><span><ShieldCheck size={16}/></span><b>Проверка SFC</b><small>Целостность файлов Windows</small><ArrowRight size={16}/></button><button disabled={busy} onClick={() => send('action', { command: 'dismRepair' })}><span><Wrench size={16}/></span><b>Восстановление DISM</b><small>Компоненты Windows</small><ArrowRight size={16}/></button><button onClick={() => openSection('Сеть & Пинг')}><span><Network size={16}/></span><b>Сетевой стек</b><small>Диагностика и DNS</small><ArrowRight size={16}/></button><button onClick={() => openSection('Драйверы')}><span><MonitorCog size={16}/></span><b>Драйверы</b><small>Проверка оборудования</small><ArrowRight size={16}/></button></div></section>
    {recommendationsOpen && <div className="repair-modal-backdrop" role="presentation" onMouseDown={event => { if (event.target === event.currentTarget) setRecommendationsOpen(false) }}><section className="repair-modal" role="dialog" aria-modal="true" aria-label="Рекомендации по оптимизации">
      <div className="panel-kicker">Рекомендации</div>
      <h2>Что можно улучшить</h2>
      {recommendations.length ? <div className="recommendation-list">{recommendations.map((item, index) => <article className="recommendation-item" key={`${item.id || item.title || 'rec'}-${index}`}>
        <div className="recommendation-head"><b>{item.title}</b>{item.category && <span>{item.category}</span>}</div>
        {item.description && <p>{item.description}</p>}
        {item.why && <small>{item.why}</small>}
      </article>)}</div> : <p>Сейчас выраженных узких мест не найдено — оценка оптимизации в порядке.</p>}
      <div className="repair-modal-actions"><button className="action-primary" onClick={() => setRecommendationsOpen(false)}>Понятно</button></div>
    </section></div>}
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
        <circle cx="110" cy="110" r="107" className="sunburst-ring"/>
        {outer.map((item, i) => <path key={`outer-${i}`} d={arc(item.startAngle, item.sweepAngle, 81, 105)} fill={item.color || '#55b9aa'} stroke="#0d1417" strokeWidth="1.4" className="sunburst-slice" onMouseEnter={() => setHovered(item.path)} onMouseLeave={() => setHovered(null)}><title>{item.name} · {item.size}</title></path>)}
        {inner.map((item, i) => <path key={`inner-${i}`} d={arc(item.startAngle, item.sweepAngle, 52, 78)} fill={item.color || '#55b9aa'} stroke="#0d1417" strokeWidth="1.6" className="sunburst-slice" onMouseEnter={() => setHovered(item.path)} onMouseLeave={() => setHovered(null)}><title>{item.name} · {item.size}</title></path>)}
        <circle cx="110" cy="110" r="48" className="sunburst-core"/>
      </svg>
      <div className="sunburst-center"><span>{picked?.name || 'Занято'}</span><b>{picked?.size || total || '—'}</b></div>
    </div>
    <div className="sunburst-legend"><div className="panel-kicker">Распределение по папкам</div><span>Внутреннее кольцо — папки верхнего уровня</span><span>Внешнее кольцо — их крупнейшие подпапки</span>{inner.slice(0, 6).map((item, i) => <div key={`legend-${i}`} className="sunburst-legend-row" onMouseEnter={() => setHovered(item.path)} onMouseLeave={() => setHovered(null)}><i style={{ background: item.color || '#55b9aa' }}/><b>{item.name}</b><small>{item.size}</small></div>)}</div>
  </div>
}

function DiskModule({ data }) {
  const disk = data.disk || { items: [], breadcrumbs: [] }
  const tab = disk.tab || 0
  return <div className="module-workspace">
    <div className="workspace-toolbar">
      <div className="disk-toolbar-main">
        <div className="segmented-tabs"><button className={tab === 0 ? 'segment-active' : ''} onClick={() => send('diskTab', { index: 0 })}>DiskTree</button><button className={tab === 1 ? 'segment-active' : ''} onClick={() => send('diskTab', { index: 1 })}>Очистка</button></div>
        {tab === 0 ? <div className="drive-picker"><span className="micro-label">Том</span><div className="drive-picker-list">{data.drives?.map(d => <button key={d.rootPath} className={`drive-pill ${disk.path?.startsWith(d.rootPath) ? 'drive-pill-active' : ''}`} onClick={() => send('selectDrive', { path: d.rootPath })}><HardDrive size={16}/><span><b>{d.displayName || d.rootPath}</b><small>{d.availableFreeSpace} / {d.totalSize}</small></span></button>)}</div></div> : <div className="cleanup-toolbar-note">Выбери категории и проверь размер перед запуском очистки.</div>}
      </div>
      {tab === 0 ? <div className="disk-toolbar-actions"><button className="action-secondary refresh-action" disabled={!disk.canGoUp || disk.isScanning} onClick={() => send('diskUp')}><ArrowUpRight size={16}/>Вверх</button><button className="action-secondary refresh-action" disabled={disk.isScanning} onClick={() => send('diskRefresh')}><Activity size={16}/>Обновить</button><button className="action-secondary refresh-action" disabled={disk.isScanning} onClick={() => send('moduleAction', { command: 'chooseDiskFolder' })}>Выбрать папку…</button></div> : <button className="action-secondary refresh-action" disabled={disk.cleanup?.isScanning} onClick={() => send('moduleAction', { command: 'scanCleanup' })}><Activity size={16}/>Пересканировать</button>}
    </div>
    {tab === 1 ? <DiskCleanupModule data={data} /> : <>
    <section className="panel disk-browser">
      <div className="disk-browser-head"><div><div className="panel-kicker">Анализ файловой системы</div><h2>{disk.title || 'Выбери накопитель'}</h2></div><div className="disk-total">{disk.total || ''}</div></div>
      <div className="breadcrumbs">{disk.breadcrumbs?.map((crumb, i) => <React.Fragment key={crumb.path}>{i > 0 && <ChevronRight size={14}/>}<button className={i === disk.breadcrumbs.length - 1 ? 'crumb-current' : ''} onClick={() => send('diskNavigate', { path: crumb.path })}>{crumb.name}</button></React.Fragment>)}</div>
      <div className={`disk-explorer-body ${disk.slices?.length ? 'disk-explorer-with-sunburst' : ''}`}>
      {!!disk.slices?.length && <SunburstChart slices={disk.slices} total={disk.total}/>}
      <div className="disk-table-region"><div className="disk-table-head"><span>Имя</span><span>Размер</span><span>Доля</span></div>
      <div className="disk-table-body">
        {disk.isScanning && <div className="empty-workspace"><span className="loader-ring"/>Сканирую содержимое выбранного расположения…</div>}
        {!disk.isScanning && disk.items?.length === 0 && <div className="empty-workspace"><HardDrive size={18}/>{data.driveStatus || 'Выбери том для анализа'}</div>}
        {!disk.isScanning && disk.items?.map((item, index) => <div key={`${item.path}-${index}`} className="disk-entry" role={item.isFolder ? 'button' : undefined} tabIndex={item.isFolder ? 0 : -1} onClick={() => item.isFolder && send('diskDrill', { path: item.path })} onKeyDown={event => { if (event.target !== event.currentTarget) return; if (item.isFolder && (event.key === 'Enter' || event.key === ' ')) { event.preventDefault(); send('diskDrill', { path: item.path }) } }}>
          <span className="disk-entry-name">{item.isFolder ? <Layers3 size={16}/> : <Disc3 size={16}/>}<b>{item.name}</b></span><span className="disk-entry-size">{item.size}</span><span className="disk-share"><i><b style={{ width: `${Math.min(100, item.percent || 0)}%` }}/></i><small>{(item.percent || 0).toFixed(1)}%</small></span><span className="disk-entry-actions"><button title="Открыть в Проводнике" onClick={event => { event.stopPropagation(); send('diskAction', { action: 'open', path: item.path }) }}><ExternalLink size={14}/></button><button title="Скопировать путь" onClick={event => { event.stopPropagation(); send('diskAction', { action: 'copy', path: item.path }) }}><Copy size={14}/></button><button className="disk-delete" title="Переместить в Корзину" disabled={item.isSynthetic || data.isGlobalBusy} onClick={event => { event.stopPropagation(); send('diskAction', { action: 'delete', path: item.path }) }}><Trash2 size={14}/></button></span><ChevronRight size={16}/>
        </div>)}
      </div></div>
      </div>
    </section>
    <div className="workspace-note"><ShieldCheck size={16}/>DiskTree отображает фактический размер элементов. Системные папки не изменяются без отдельного действия.</div>
    </>}
  </div>
}

function DiskCleanupModule({ data }) {
  const cleanup = data.disk?.cleanup || { categories: [] }
  const riskNames = { Safe: 'Безопасно', Advanced: 'Требует внимания', Experimental: 'Экспериментально' }
  const scanning = !!cleanup.isScanning
  const operationText = cleanup.operationText || (scanning ? 'Сканирую временные данные…' : 'Проверка перед очисткой')
  return <div className="disk-clean-workspace">
    <section className="panel cleanup-summary"><div><div className="panel-kicker">Анализ категорий</div><h2>{operationText}</h2><p>Выбранные категории будут перепроверены перед удалением.</p></div><div className="cleanup-total"><span>Выбрано к удалению</span><b>{cleanup.total || '—'}</b></div></section>
    {scanning && <section className="panel cleanup-progress" role="status" aria-live="polite">
      <div className="cleanup-progress-head"><span className="loader-ring"/><b>{operationText}</b><span>Подождите, это может занять несколько минут</span></div>
      <div className="cleanup-progress-track" aria-hidden="true"><i/></div>
    </section>}
    <section className="panel cleanup-categories">{cleanup.categories?.map(item => <label className="cleanup-category" key={item.id}><input type="checkbox" checked={item.isSelected} disabled={cleanup.isScanning || item.bytes <= 0} onChange={event => send('cleanupTarget', { id: item.id, value: event.target.checked })}/><div className="cleanup-category-copy"><div><b>{item.title}</b><span className={`cleanup-risk risk-${item.risk?.toLowerCase()}`}>{riskNames[item.risk] || item.risk}</span></div><small>{item.description}</small></div><div className="cleanup-category-size"><b>{cleanup.isScanning ? '…' : item.size}</b><small>{item.files ? `${item.files} файлов` : 'нет данных'}</small></div></label>)}{!cleanup.categories?.length && <div className="empty-workspace"><HardDrive size={18}/>Категории очистки не загружены.</div>}</section>
    <div className="cleanup-footer"><span><ShieldCheck size={16}/>Очистка спросит подтверждение и запишет результат в историю изменений.</span><button className="action-primary" disabled={cleanup.isScanning || !cleanup.categories?.some(item => item.isSelected && item.bytes > 0)} onClick={() => send('moduleAction', { command: 'cleanSelectedCategories' })}><Trash2 size={16}/>Очистить · {cleanup.total || '0 Б'}</button></div>
  </div>
}

function RangeField({ label, value, min, max, step = 1, control, unit = 'МГц', disabled }) {
  const [localValue, setLocalValue] = useState(value)
  const draggingRef = useRef(false)
  useEffect(() => { if (!draggingRef.current) setLocalValue(value) }, [value])
  const hasRange = Number.isFinite(Number(min)) && Number.isFinite(Number(max)) && Number(max) > Number(min)
  const hasValue = value != null && Number.isFinite(Number(value))
  const isDisabled = disabled || !hasRange || !hasValue
  const commit = () => { if (!isDisabled) send('gpuControl', { control, value: Number(localValue) }) }
  const finishPointer = () => { if (!draggingRef.current) return; draggingRef.current = false; commit() }
  return <label className={`range-field ${isDisabled ? 'range-disabled' : ''}`}><span className="range-title">{label}<b>{hasValue ? `${Math.round(Number(localValue))} ${unit}` : '—'}</b></span><input type="range" min={hasRange ? min : 0} max={hasRange ? max : 0} step={step} value={hasValue ? Number(localValue) : 0} disabled={isDisabled} onChange={e => setLocalValue(Number(e.target.value))} onPointerDown={() => { draggingRef.current = true }} onPointerUp={finishPointer} onPointerCancel={() => { draggingRef.current = false }} onBlur={finishPointer} onKeyUp={commit}/><span className="range-limits">{hasRange ? <><small>{min} {unit}</small><small>{max} {unit}</small></> : <small>Диапазон не сообщает драйвер</small>}</span></label>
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
  const tweaks = gpu.tweaks || {}
  const tweaksBusy = !!tweaks.busy
  const telemetryState = isAmd
    ? { id: 'amdTelemetry', has: !!tweaks.hasAmdTelemetry, disabled: !!tweaks.amdTelemetryDisabled, items: tweaks.amdTelemetryItems || [], label: 'Отключить AMD-телеметрию (AUEP)', note: 'Отключает только задачи AMD с User Experience / AUEP / Telemetry. AMD External Events Utility и Crash Defender не затрагиваются.' }
    : { id: 'nvidiaTelemetry', has: !!tweaks.hasNvidiaTelemetry, disabled: !!tweaks.nvidiaTelemetryDisabled, items: tweaks.nvidiaTelemetryItems || [], label: 'Отключить телеметрию NVIDIA', note: 'Отключает только задачи NvTm* / NvTelemetry* и службу NvTelemetryContainer, если она есть. NVDisplay и NvContainer не затрагиваются.' }
  const runtimeGrid = <>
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
    <p className="gpu-runtime-note">{telemetry.apiStatus || 'Датчики ещё не считаны; обновите аудит.'} Только чтение; недоступные показатели показаны прочерком.</p>
  </>
  return <div className="module-workspace gpu-workspace">
    <section className="gpu-hero panel"><div className="gpu-hero-copy"><div className="panel-kicker">Графический адаптер · {active}</div><h2>{adapter?.name || data.gpuName}</h2><p>{adapter ? `${adapter.vendor} · ${adapter.type} · ${adapter.memory}` : gpu.status || 'Сканирование графического адаптера'}</p></div><div className="gpu-driver"><span className="micro-label">Драйвер</span><b>{adapter?.driver || 'Не сообщает драйвер'}</b><small>{adapter?.driverDate || 'Версия доступна после аудита'}</small></div><button className="action-secondary" onClick={() => send('gpuAction', { command: 'refreshAudit' })}><Activity size={16}/>Обновить аудит</button></section>
    <div className="gpu-columns">
      <section className="panel gpu-audit"><div className="section-head"><div><div className="panel-kicker">Конфигурация</div><h2>Проверки адаптера</h2></div><span className="quiet-count">{gpu.checks?.length || 0} параметров</span></div><div className="audit-list">{gpu.checks?.length ? gpu.checks.map((item, index) => <div className="audit-row" key={`${item.title}-${index}`}><i className={`audit-state audit-${item.severity?.toLowerCase()}`}/><div><b>{item.title}</b><small>{item.details}</small></div><strong>{item.value}</strong></div>) : <div className="empty-inline"><Activity size={16}/>{gpu.status || 'Аудит ещё не выполнен'}</div>}</div></section>
      <section className="panel gpu-tuning"><div className="section-head"><div><div className="panel-kicker">{isAmd ? 'Ручные параметры' : 'Телеметрия NVIDIA'}</div><h2>{isAmd ? 'Частотные лимиты' : 'Состояние видеокарты'}</h2><p className="soft-note">{isAmd ? (gpu.tuningAvailable ? 'ADLX: драйвер поддерживает управление частотами и лимитами в безопасных пределах.' : 'ADLX: драйвер не подтвердил поддержку — управление недоступно.') : 'NVML: только чтение телеметрии; управление частотами и напряжением отключено.'}</p></div><button className="text-action" disabled={isAmd && gpu.tuningBusy} onClick={() => send('gpuAction', { command: isAmd ? 'refreshTuning' : 'refreshAudit' })}>{gpu.tuningBusy && isAmd ? <><span className="loader-ring"/>Читаю из драйвера…</> : <>{isAmd ? 'Считать из драйвера' : 'Обновить данные'}<ArrowRight size={16}/></>}</button></div>
        {isAmd ? <>
          {!gpu.tuningAvailable && <div className="tuning-empty"><MonitorCog size={16}/><span>{gpu.tuningStatus || 'Нажми «Считать из драйвера», чтобы проверить доступные диапазоны ADLX.'}</span></div>}
          <div className="slider-stack"><RangeField label="Минимальная частота ядра" value={gpu.minFrequency} min={gpu.minFrequencyLimit} max={gpu.maxFrequencyLimit} control="minFrequency" disabled={!gpu.tuningAvailable || gpu.tuningBusy}/><RangeField label="Максимальная частота ядра" value={gpu.maxFrequency} min={gpu.minFrequencyLimit} max={gpu.maxFrequencyLimit} control="maxFrequency" disabled={!gpu.tuningAvailable || gpu.tuningBusy}/>{gpu.powerLimitAvailable && <RangeField label="Лимит мощности" value={gpu.powerLimit} min={gpu.powerLimitMin} max={gpu.powerLimitMax} unit="%" control="powerLimit" disabled={gpu.tuningBusy}/>}{gpu.vramFrequencyAvailable && <RangeField label="Частота видеопамяти" value={gpu.vramFrequency} min={gpu.vramFrequencyMin} max={gpu.vramFrequencyMax} control="vramFrequency" disabled={gpu.tuningBusy}/>}</div>
          <div className="tuning-footer"><span>{gpu.tuningStatus}</span><div><button className="action-secondary" disabled={!gpu.tuningAvailable || gpu.tuningBusy} onClick={() => send('gpuAction', { command: 'reset' })}>Сбросить</button><button className="action-primary" disabled={!gpu.tuningAvailable || gpu.tuningBusy} onClick={() => send('gpuAction', { command: 'applyCore' })}>Применить ядро</button></div></div>
          {gpu.powerLimitAvailable && <button className="text-action apply-extra" onClick={() => send('gpuAction', { command: 'applyPower' })}>Применить лимит мощности</button>}{gpu.vramFrequencyAvailable && <button className="text-action apply-extra" onClick={() => send('gpuAction', { command: 'applyVram' })}>Применить частоту VRAM</button>}
          {runtimeGrid}
        </> : <>
          <div className="tuning-empty"><MonitorCog size={16}/><span>{telemetry.apiStatus || gpu.apiStatus || 'Телеметрия NVML ещё не проверена.'} Управление частотами и напряжением здесь не включается, пока драйвер не подтвердит поддерживаемый и безопасный диапазон.</span></div>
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
    <section className="panel gpu-tweaks"><div className="section-head"><div><div className="panel-kicker">Продвинутые переключатели</div><h2>GPU-настройки Windows</h2><p className="soft-note">Применяются к Windows и сохраняют исходное состояние для отката. Эффект зависит от игры, драйвера и конфигурации.</p></div><span className="quiet-count">{tweaksBusy ? 'Выполняется…' : 'с откатом'}</span></div>
      <div className="gpu-tweaks-grid">
        <article className="gpu-tweak-card"><div className="gpu-tweak-head"><div><b>Отключить MPO (Multi-Plane Overlay)</b><small>Помогает при чёрных экранах, мерцании и проблемах захвата. Не повышает FPS; может потребоваться перезапуск Проводника или Windows.</small></div><label className={`state-toggle ${tweaks.mpoDisabled ? 'state-toggle-on' : ''}`}><input type="checkbox" aria-label="Отключить MPO" checked={!!tweaks.mpoDisabled} disabled={tweaksBusy} onChange={event => send('gpuToggle', { id: 'mpo', disabled: event.target.checked })}/><i/></label></div></article>
        <article className="gpu-tweak-card"><div className="gpu-tweak-head"><div><b>Отключить PCIe ASPM</b><small>Отключает Link State Power Management для текущей схемы питания. Прирост не гарантирован; возможен рост энергопотребления. {tweaks.pcieAspmSummary}</small></div><label className={`state-toggle ${tweaks.pcieAspmDisabled ? 'state-toggle-on' : ''}`}><input type="checkbox" aria-label="Отключить PCIe ASPM" checked={!!tweaks.pcieAspmDisabled} disabled={tweaksBusy} onChange={event => send('gpuToggle', { id: 'pcieAspm', disabled: event.target.checked })}/><i/></label></div></article>
        <article className="gpu-tweak-card"><div className="gpu-tweak-head"><div><b>{telemetryState.label}</b><small>{telemetryState.has ? telemetryState.note : 'Компоненты телеметрии не найдены или не установлены.'}</small></div>{telemetryState.has && <label className={`state-toggle ${telemetryState.disabled ? 'state-toggle-on' : ''}`}><input type="checkbox" aria-label={telemetryState.label} checked={telemetryState.disabled} disabled={tweaksBusy} onChange={event => send('gpuToggle', { id: telemetryState.id, disabled: event.target.checked })}/><i/></label>}</div>
          {telemetryState.items.length > 0 && <div className="gpu-tweak-list">{telemetryState.items.map((item, index) => <div key={`${item.kind}-${item.name}-${index}`}><span>{item.name}{item.path ? ` · ${item.path}` : ''}</span><em>{item.stateText}</em></div>)}</div>}
        </article>
      </div>
    </section>
    <section className="panel gpu-system-links"><div><div className="panel-kicker">Параметры Windows</div><span>Системные страницы управления графикой</span></div><div><button className="action-secondary" onClick={() => send('gpuSystemSetting', { target: 'graphics' })}>Профиль GPU для приложений</button><button className="action-secondary" onClick={() => send('gpuSystemSetting', { target: 'display' })}>Дополнительные параметры дисплея</button><button className="action-secondary" onClick={() => send('gpuSystemSetting', { target: 'device-manager' })}>Диспетчер устройств</button></div></section>
    <section className="panel gpu-profiles"><div className="section-head"><div><div className="panel-kicker">Профили Windows</div><h2>Игровые приложения</h2></div><button className="action-secondary" onClick={() => send('gpuAction', { command: 'addProfile' })}><Plus size={16}/>Добавить .exe</button></div><div className="profile-list">{gpu.profiles?.length ? gpu.profiles.map(profile => <div className="profile-row" key={profile.path}><AppWindow size={16}/><div><b>{profile.name}</b><small>{profile.path}</small></div><span>{profile.preference}</span><button className="icon-button profile-remove" title="Удалить профиль" onClick={() => send('gpuProfileRemove', { path: profile.path })}><X size={16}/></button></div>) : <div className="empty-inline">Профили не добавлены. Они назначают игре предпочтительный GPU через параметры Windows.</div>}</div></section>
  </div>
}

function NetworkModule({ data }) {
  const network = data.network || { adapters: [], dnsServers: [] }
  return <div className="module-workspace network-workspace">
    <section className="network-device panel"><div><div className="panel-kicker">Физический адаптер</div><h2>{network.selectedAdapterName || 'Адаптер не выбран'}</h2><p>{network.adapters?.find(item => item.id === network.selectedAdapterId)?.description || 'Выбери адаптер с маршрутом по умолчанию'}</p></div><div className="network-device-actions"><label className="adapter-select"><span>Сетевой интерфейс</span><select value={network.selectedAdapterId || ''} onChange={e => send('selectAdapter', { id: e.target.value })}>{network.adapters?.map(adapter => <option key={adapter.id} value={adapter.id}>{adapter.name}{adapter.isDefault ? ' · по умолчанию' : ''}</option>)}</select></label><button className="icon-button" title="Обновить список" onClick={() => send('networkAction', { command: 'refreshAdapters' })}><Activity size={16}/></button></div></section>
    <div className="network-columns"><section className="panel dns-panel"><div className="section-head"><div><div className="panel-kicker">DNS и задержка</div><h2>Проверка DNS-серверов</h2></div><button className="action-primary" disabled={network.isBenchmarking} onClick={() => send('networkAction', { command: 'dnsBenchmark' })}><AudioWaveform size={16}/>{network.isBenchmarking ? 'Измеряю…' : 'Измерить'}</button></div><div className="dns-table-head"><span>Сервер</span><span>Адрес</span><span>Отклик</span><span/></div><div className="dns-list">{network.dnsServers?.map(server => <div className={`dns-row ${server.isCurrent ? 'dns-current' : ''}`} key={server.id}><span className="dns-server"><b>{server.name}</b><small>{server.description}</small></span><span className="dns-address">{server.address}</span><span className={`dns-ping ${server.ping >= 0 && server.ping < 45 ? 'ping-good' : server.ping >= 45 && server.ping < 90 ? 'ping-mid' : server.ping >= 90 ? 'ping-high' : ''}`}>{server.pingText}</span><button className="dns-apply" disabled={server.isCurrent || !network.selectedAdapterId} onClick={() => send('applyDns', { id: server.id })}>{server.isCurrent ? 'Текущий' : 'Применить'}</button></div>)}</div></section>
      <section className="panel network-tools"><div className="panel-kicker">Адаптер и система</div><h2>Сетевые инструменты</h2><div className="network-state"><span>IP-адрес</span><b>{network.adapters?.find(item => item.id === network.selectedAdapterId)?.ip || '—'}</b></div><div className="network-state"><span>DNS</span><b>{network.adapters?.find(item => item.id === network.selectedAdapterId)?.dns || 'Автоматически'}</b></div><div className="nagle-row"><div><b>Низкая задержка TCP</b><small>{network.isNagleEnabled ? 'Nagle отключён' : 'Стандартные параметры Windows'}</small></div><button className={`state-toggle ${network.isNagleEnabled ? 'state-toggle-on' : ''}`} aria-label="Низкая задержка TCP (отключить Nagle)" aria-pressed={!!network.isNagleEnabled} onClick={() => send('networkAction', { command: 'toggleNagle' })}><i/></button></div><button className="network-tool-button" onClick={() => send('networkAction', { command: 'resetDns' })}><span>Сбросить DNS на DHCP</span><ArrowRight size={16}/></button><button className="network-tool-button" onClick={() => send('networkAction', { command: 'flushDns' })}><span>Очистить DNS-кэш</span><ArrowRight size={16}/></button><button className="network-tool-button network-danger" onClick={() => send('networkAction', { command: 'resetWinsock' })}><span>Сбросить Winsock и TCP/IP</span><ArrowRight size={16}/></button></section></div>
    <section className="panel network-rescue"><div className="section-head"><div><div className="panel-kicker">Офлайн-диагностика</div><h2>Восстановление сети</h2></div><span className="quiet-count">Действия выполняются только по нажатию</span></div><div className="rescue-actions"><button className="action-secondary" onClick={() => send('networkAction', { command: 'rescanPnp' })}><RefreshCw size={16}/>Пересканировать PnP</button><button className="action-secondary" onClick={() => send('networkAction', { command: 'installDriverFolder' })}><PackageOpen size={16}/>Установить INF из папки</button><button className="action-secondary" onClick={() => send('networkAction', { command: 'installLoopback' })}><Network size={16}/>Установить Loopback</button><button className="action-secondary" onClick={() => send('networkAction', { command: 'rndisHelp' })}><CircleHelp size={16}/>Мастер USB-модема</button><button className="action-secondary rescue-danger" onClick={() => send('networkAction', { command: 'hardResetStack' })}><Wrench size={16}/>Полный сброс сетевого стека</button></div></section>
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
  const featureStateLabel = value => ({ Enabled: 'включён', Disabled: 'отключён', DisabledWithPayloadRemoved: 'отключён без файлов компонента', EnablePending: 'включение ожидает перезагрузки', DisablePending: 'отключение ожидает перезагрузки', RemovePending: 'удаление ожидает перезагрузки', Superseded: 'заменён' }[value] || value)
  const blockedVolumes = volumes.filter(volume => !volume.isFixedVolume && volume.hasProtectionOrEncryption)
  const canRemove = !bitlocker.error && !bitlocker.isLoading && bitlocker.moduleAvailable && !bitlocker.isFeatureRemoved && !bitlocker.isRemovalPending && !bitlocker.hasUnsupportedProtectedVolumes && !bitlocker.hasDecryptionInProgress && !bitlocker.isRemoving && !bitlocker.isBusy
  const stateTitle = bitlocker.isFeatureRemoved ? 'BitLocker удалён из Windows'
    : bitlocker.isRemovalPending ? 'Удаление BitLocker запланировано'
      : bitlocker.error ? 'BitLocker недоступен'
        : !bitlocker.isLoading && !bitlocker.moduleAvailable ? 'BitLocker недоступен'
          : bitlocker.hasUnsupportedProtectedVolumes ? 'Удаление заблокировано'
            : isActive ? 'Выполняется операция'
              : 'Удаление BitLocker'
  return <section className={`panel bitlocker-card ${bitlocker.isFeatureRemoved ? 'bitlocker-removed' : ''}`}>
    <div className="bitlocker-icon"><ShieldCheck size={18}/></div>
    <div className="bitlocker-copy">
      <div className="panel-kicker">BitLocker · удаление компонента</div>
      <h2>{stateTitle}</h2>
      {bitlocker.isLoading ? <p>Читаю состояние BitLocker и томов…</p>
        : bitlocker.error ? <p>{bitlocker.error}</p>
          : bitlocker.isFeatureRemoved ? <p>Компонент BitLocker полностью удалён из Windows. Расшифровка больше не требуется.</p>
            : bitlocker.isRemovalPending ? <p>Удаление компонента уже запланировано Windows. Перезагрузите ПК, чтобы завершить удаление.</p>
              : !bitlocker.moduleAvailable ? <p>Компонент BitLocker не установлен, отключён или недоступен в этой редакции Windows{bitlocker.featureState ? ` · компонент ${featureStateLabel(bitlocker.featureState)}` : ''}.</p>
                : <>
                  <p>Будут расшифрованы все фиксированные тома, после чего приложение попробует удалить компонент BitLocker из Windows. На новых сборках Windows компонент может быть защищённым системным компонентом и не удаляться через DISM — тогда тома останутся расшифрованными, а защита BitLocker будет снята. TPM, загрузчик и пользовательские файлы не изменяются.</p>
                  {!!blockedVolumes.length && <p className="bitlocker-warning">Удаление остановлено: обнаружены защищённые тома других типов — {blockedVolumes.map(volume => `${volume.mountPoint || 'без буквы'} (${volume.volumeType || 'тип неизвестен'})`).join(', ')}. Расшифруйте их вручную и отключите съёмные диски.</p>}
                  {isActive && <p className="bitlocker-progress">Операция выполняется в окне PowerShell. Не закрывайте его и не выключайте ПК; сводка обновляется автоматически.</p>}
                  {bitlocker.featureState && <small>Компонент Windows: {featureStateLabel(bitlocker.featureState)}</small>}
                </>}
      {!!volumes.length && !bitlocker.error && <div className="bitlocker-volumes">
        {volumes.map((volume, index) => <div className={`bitlocker-volume ${!volume.isFixedVolume && volume.hasProtectionOrEncryption ? 'bitlocker-volume-blocked' : ''}`} key={`${volume.mountPoint || 'volume'}-${volume.volumeType || 'type'}-${index}`}>
          <div><b>{volume.mountPoint || 'Без буквы'}</b><small>{volumeTypeLabel(volume.volumeType)}</small></div>
          <span>{volumeStatusLabel(volume)}</span>
        </div>)}
      </div>}
    </div>
    <div className="bitlocker-actions">
      <button className="action-secondary" disabled={bitlocker.isBusy} onClick={() => send('bitlockerRefresh')}><RefreshCw size={16}/>Обновить</button>
      {!bitlocker.isFeatureRemoved && !bitlocker.isRemovalPending && bitlocker.moduleAvailable && !bitlocker.error && <button className="action-danger" disabled={!canRemove} onClick={() => send('bitlockerAction', { action: 'fullRemove' })}>{bitlocker.isBusy ? 'Открываю PowerShell…' : isActive ? 'Операция выполняется' : 'Расшифровать и удалить BitLocker'}</button>}
      {isActive && <span className="bitlocker-running">Выполняется</span>}
    </div>
  </section>
}

function ExperimentalModule({ data }) {
  const experimental = data.experimental || { mice: [] }
  const selected = experimental.mice?.find(item => item.mouseId === experimental.selectedMouseId)
  return <div className="module-workspace experimental-workspace">
    <section className="panel experimental-intro"><div className="panel-kicker"><FlaskConical size={16}/>Экспериментальные параметры</div><h2>Экспериментальные твики, приоритет USB-контроллера и удаление BitLocker</h2><p>Ниже собраны все твики с уровнем риска «Экспериментально»: планировщик CPU, таймеры, HPET, сетевой стек, Prefetch, парковка ядер, CPU-митигации, Sudo, Administrator protection и Energy Saver, а также UAC/Defender/службы обновлений. Они могут заметно влиять на стабильность, безопасность и энергопотребление. Ниже также доступны приоритет USB-контроллера мыши (меняет только DevicePriority выбранного контроллера; MSI не изменяется) и удаление компонента BitLocker с расшифровкой всех фиксированных томов (если компонент разрешает удаление; на защищённых сборках Windows компонент останется установленным, а тома будут расшифрованы). Прирост производительности не гарантирован.</p></section>
    <TweakModule active="Экспериментальное" data={data}/>
    <BitLockerCard data={data}/>
    <section className="panel experimental-device"><div className="experimental-device-icon"><Usb size={20}/></div><div className="experimental-device-copy"><span className="panel-kicker">Мышь и контроллер</span><select value={selected?.mouseId || ''} disabled={experimental.isBusy} onChange={event=>send('experimentalMouseSelect',{mouseId:event.target.value})}>{experimental.mice?.map(item=><option key={item.mouseId} value={item.mouseId}>{item.mouseName}</option>)}</select><b>{selected?.controllerName || 'PCI USB-контроллер не найден'}</b><small>{selected ? `${selected.msiStatus} · текущий приоритет: ${selected.priorityText}` : 'Подключи мышь напрямую к USB-порту компьютера и обнови список.'}</small></div><button className="action-secondary" disabled={experimental.isBusy} onClick={()=>send('experimentalMouseRefresh')}><RefreshCw size={16}/>Обновить</button></section>
    <section className="panel experimental-toggle-panel"><div><div className="panel-kicker">Приоритет прерываний устройства</div><h3>Высокий приоритет контроллера</h3><p>Параметр записывается в конфигурацию выбранного контроллера. Для действия нужны права администратора и перезагрузка Windows.</p></div><label className={`state-toggle experimental-toggle ${selected?.isHighPriority?'state-toggle-on':''}`}><input type="checkbox" aria-label="Высокий приоритет контроллера мыши" checked={!!selected?.isHighPriority} disabled={!selected?.canToggle||experimental.isBusy} onChange={event=>send('experimentalMouseToggle',{enabled:event.target.checked})}/><i/></label></section>
    {!experimental.mice?.length&&<div className="panel empty-inline">Контроллер мыши не обнаружен. Обнови устройства или подключи USB-мышь.</div>}
  </div>
}

function TweakModule({ active, data }) {
  const tweaks = data.tweaks || []
  const riskClass = item => item.unsupportedOnHome ? 'unsupported' : (item.risk === 'Опасно' || item.risk === 'Экспериментально') ? 'high' : item.risk === 'Продвинутый' ? 'medium' : 'low'
  return <div className="module-workspace tweak-workspace">
    <section className="panel tweak-header">
      <div className="section-head tweak-toolbar">
        <div>
          <div className="panel-kicker"><Wrench size={16}/>Параметры Windows</div>
          <h2 className="tweak-count">{tweaks.length} параметров в разделе <b>«{active}»</b></h2>
          <p className="soft-note">Переключатели формируют список изменений. Системные настройки меняются только после нажатия «Применить».{data.isWindowsHome && ' Установлена Windows Home: твики с меткой «Не поддерживается на Home» недоступны.'}</p>
        </div>
        <div className="tweak-tools">
          <label className="tweak-search"><Search size={16}/><input placeholder="Поиск по параметрам" value={data.searchText || ''} onChange={e => send('tweakSearch', { value: e.target.value })}/></label>
          {data.hasPendingChanges && <><button className="action-secondary" onClick={() => send('tweakAction', { command: 'discard' })}>Отменить</button><button className="action-primary" disabled={data.isGlobalBusy} onClick={() => send('tweakAction', { command: 'apply' })}><ShieldCheck size={16}/>Применить · {data.pendingCount}</button></>}
        </div>
      </div>
    </section>
    <div className="tweak-list">{tweaks.length ? tweaks.map(item => <article className={`panel tweak-row ${item.hasPending ? 'tweak-pending' : ''} ${item.unsupportedOnHome ? 'tweak-unsupported' : ''}`} key={item.id}><div className="tweak-main"><div className="tweak-icon"><Wrench size={16}/></div><div className="tweak-copy"><div className="tweak-title"><h3>{item.name}</h3><span className={`risk-tag risk-${riskClass(item)}`}>{item.unsupportedOnHome ? 'Не поддерживается на Home' : item.risk}</span>{item.reboot && item.reboot !== 'Мгновенно' && <span className="reboot-tag">Перезапуск: {item.reboot}</span>}</div><p>{item.description}</p>{item.expanded && <div className="tweak-details">{item.userWhy && <p><b>Зачем:</b> {item.userWhy}</p>}{item.whenNotToUse && <p className="tweak-caution"><b>Когда не включать:</b> {item.whenNotToUse}</p>}{item.technicalDetails && <p><b>Технически:</b> {item.technicalDetails}</p>}</div>}</div><label className="toggle-control" title={item.unsupportedOnHome ? 'Твик не поддерживается в Windows Home' : undefined}><input type="checkbox" checked={item.targetState} disabled={data.isGlobalBusy || item.unsupportedOnHome} onChange={e => send('tweakTarget', { id: item.id, value: e.target.checked })}/><i/></label></div><div className="tweak-meta"><span className={item.currentState ? 'state-active' : ''}>{item.unsupportedOnHome ? 'Недоступно в Windows Home' : item.hasPending ? 'Ожидает применения' : item.currentState ? 'Включено' : 'Выключено'}</span><button onClick={() => send('tweakExpand', { id: item.id })}>{item.expanded ? 'Скрыть детали' : 'Технические детали'}<ChevronDown size={14}/></button></div></article>) : <div className="panel empty-inline tweak-empty"><Wrench size={18}/>{data.searchText ? 'Совпадений нет' : `Для раздела «${active}» твики не найдены`}</div>}</div>
    <div className="workspace-note"><ShieldCheck size={16}/>Переключатели сначала формируют список изменений. Системные настройки меняются только после нажатия «Применить».</div>
  </div>
}

function SpikeDiagnosisPanel({ diagnosis }) {
  return <section className="panel benchmark-spike-diagnosis">
    <div className="section-head"><div><div className="panel-kicker">Диагностика 3 серий · причина скачков кадра</div><h2>{diagnosis.PrimaryCause || 'Анализ скачков времени кадра'}</h2></div><span className="device-state"><i/>{diagnosis.Confidence || 'низкая'} уверенность</span></div>
    <p className="soft-note">{diagnosis.Summary}</p>
    {diagnosis.Episodes?.length ? <div className="spike-episode-list">{diagnosis.Episodes.slice(0, 8).map((episode, index) => <div className="spike-episode" key={index}><span>{episode.SeriesLabel || `Серия ${episode.SeriesIndex + 1}`}</span><b>{Number(episode.StartSeconds || 0).toFixed(1)} с</b><span>пик {Math.round(Number(episode.PeakFrameTimeMs || 0))} мс</span><small>порог {Math.round(Number(episode.ThresholdMs || 0))} мс · кадров {episode.SlowFrames}</small></div>)}</div> : null}
    {diagnosis.Evidence?.length ? <ul className="spike-evidence">{diagnosis.Evidence.map((item, index) => <li key={index}><b>{item.Source}{item.Metric ? ` · ${item.Metric}` : ''}:</b> {item.Summary}</li>)}</ul> : null}
    {diagnosis.AlternativeCauses?.length ? <p className="soft-note">Альтернативные причины: {diagnosis.AlternativeCauses.join(', ')}</p> : null}
    {diagnosis.Recommendations?.length ? <div className="spike-recommendations">{diagnosis.Recommendations.map((item, index) => <article key={index}><b>{item.Title}</b><p>{item.Details}</p></article>)}</div> : null}
  </section>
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
    <section className="benchmark-control panel"><div><div className="panel-kicker">PresentMon · кадры и телеметрия</div><h2>Сравнение производительности</h2><p>Автомонитор фиксирует активное окно игры независимо от папки установки, измеряет кадры и собирает телеметрию. При запуске монитор ждёт, пока ты перейдёшь из HeroTweaker в игру.</p></div><div className="benchmark-controls"><label>Длительность<input type="number" min="15" max="600" step="15" value={benchmark.duration || 60} disabled={benchmark.isAutoTracking} onChange={e => send('benchmarkDuration', { value: Number(e.target.value) })}/><small>секунд</small></label><label>Повторы<input type="number" min="1" max="3" step="1" value={benchmark.runs || 3} disabled={benchmark.isCapturing || benchmark.isAutoTracking} onChange={e => send('benchmarkRuns', { value: Number(e.target.value) })}/><small>раза</small></label><button className={benchmark.isAutoTracking?'action-primary':'action-secondary'} disabled={benchmark.isCapturing && !benchmark.isAutoTracking} onClick={() => send('benchmarkAutoTrack')}>{benchmark.isAutoTracking?'Остановить автомонитор':'Автомонитор игры'}</button><button className="action-secondary" disabled={benchmark.isCapturing || benchmark.isAutoTracking || benchmark.isSelectingForeground} onClick={() => send('benchmarkAutoSelect')}>{benchmark.isSelectingForeground ? 'Переключись в игру…' : 'Подхватить активное окно'}</button><button className="action-secondary" disabled={!benchmark.isCapturing || benchmark.isAutoTracking} onClick={() => send('benchmarkCancel')}>Отменить замер</button><button className="action-secondary" disabled={benchmark.isCapturing || benchmark.isAutoTracking} onClick={() => send('benchmarkImport', { kind: 'baseline' })}>Импортировать «до»</button><button className="action-secondary" disabled={benchmark.isCapturing || benchmark.isAutoTracking || !baseline} onClick={() => send('exportBenchmark')}>Экспорт отчёта</button><button className="action-secondary" disabled={benchmark.isCapturing || benchmark.isAutoTracking || !benchmark.selectedProcessId} onClick={() => send('benchmarkOverheadTest')}>Тест нагрузки 3×60 с</button></div></section>
    <section className="benchmark-process-panel panel"><div className="section-head"><div><div className="panel-kicker">Открытые приложения</div><h2>Цель захвата</h2></div><div className="benchmark-process-actions"><input aria-label="Поиск запущенных приложений" placeholder="Найти игру или процесс" value={processQuery} onChange={e => setProcessQuery(e.target.value)}/><button className="action-secondary" disabled={benchmark.isCapturing || benchmark.isAutoTracking} onClick={() => send('benchmarkRefreshProcesses')}>Обновить список</button></div></div><select className="benchmark-process-select" value={benchmark.selectedProcessId || ''} disabled={benchmark.isAutoTracking} onChange={e => send('benchmarkSelectProcess', { processId: Number(e.target.value) })}><option value="">Выбери активное приложение…</option>{processes.map(process => <option key={process.processId} value={process.processId}>{process.name} — {process.windowTitle} · PID {process.processId} · {format(process.workingSetMb, 0, ' МБ')}</option>)}</select><small className="benchmark-process-hint">{benchmark.isAutoTracking ? benchmark.autoStatus : benchmark.selectedProcessId ? 'Игра выбрана. PresentMon измерит кадры, а телеметрия соберёт CPU, RAM, GPU и доступные датчики.' : 'Нажми «Автомонитор игры», чтобы система сама дождалась игры на переднем плане; остальные процессы можно выбрать вручную.'}</small></section>
    {benchmark.isCapturing && <div className="capture-state"><span className="loader-ring"/>{benchmark.status}</div>}
    {(benchmark.isCapturing || liveSamples.length > 0) && <section className="panel benchmark-live"><div className="section-head"><div><div className="panel-kicker">Текущая сессия · срез раз в секунду</div><h2>Нагрузка во время игры</h2></div><span className="device-state"><i/>{benchmark.isCapturing ? 'Идёт запись' : 'Завершено'}</span></div><div className="benchmark-live-grid">{[['CPU системы','systemCpu','systemCpu','%',100],['GPU движок игры','gameGpu','gameGpu','%',100],['RAM системы','systemRam','systemMemoryPercent',' ГБ',100],['CPU игры','gameCpu','gameCpu','%',100]].map(([label,key,chartKey,unit,max])=>{ const sample=liveSamples.at(-1); const value=sample?.[key]; return <div className="benchmark-live-card" key={key}><small>{label}</small><b>{format(value, key==='systemRam'?1:0, unit)}</b><svg viewBox="0 0 100 42" preserveAspectRatio="none" role="img" aria-label={`График ${label}`}><path className="benchmark-live-gridline" d="M0 37H100 M0 20H100"/><path className="benchmark-live-line" d={sparkPath(chartKey,max)}/></svg></div>})}</div><small className="benchmark-process-hint">Срезов телеметрии: {benchmark.liveSampleCount || 0}. GPU-датчики: {benchmark.gpuSensorStatus || 'ожидание первого среза'}. Прочерки означают, что счётчик не предоставлен Windows или драйвером.</small></section>}
    {benchmark.autoResult&&<section className="panel benchmark-auto-result"><div className="section-head"><div><div className="panel-kicker">Последняя автоматическая сессия</div><h2>{benchmark.autoResult.ExecutableName || 'Игра'}</h2></div><div className="fps-delta">{format(benchmark.autoResult.AverageFps,1,' FPS')}</div></div><div className="benchmark-stats">{[['1% low',benchmark.autoResult.OnePercentLowFps],['0.1% low',benchmark.autoResult.PointOnePercentLowFps],['P99 frametime',benchmark.autoResult.P99FrameTimeMs]].map(([label,value])=><div key={label}><small>{label}</small><b>{format(value,2,label.includes('frametime')?' мс':' FPS')}</b></div>)}</div><div className="benchmark-findings"><b>Локальный анализ сигналов</b>{(benchmark.autoResult.DiagnosticFindings||[]).map((finding,index)=><p key={index}><span>•</span>{finding}</p>)}</div></section>}
    {benchmark.overheadTest && <section className="panel benchmark-overhead"><div className="section-head"><div><div className="panel-kicker">Контрольный тест · 3 серии по 60 с</div><h2>Собственная нагрузка HeroTweaker</h2></div><span className="device-state"><i/>{benchmark.overheadTest.NoticeableImpact ? 'заметный вклад' : 'в пределах погрешности'}</span></div><div className="benchmark-stats">{[[ 'Серия 1 · UI + телеметрия', benchmark.overheadTest.Normal ], [ 'Серия 2 · свёрнуто, UI остановлен', benchmark.overheadTest.Minimized ], [ 'Серия 3 · только PresentMon', benchmark.overheadTest.PresentMonOnly ]].map(([label, series]) => series && <div key={label}><small>{label}</small><b>{format(series.AverageFps, 1, ' FPS')}</b><span className="soft-note">1% low {format(series.OnePercentLowFps, 1, ' FPS')} · ЦП HeroTweaker {format(series.AverageHeroCpuPercent, 2, '%')} / пик {format(series.PeakHeroCpuPercent, 2, '%')} · ОЗУ {format(series.AverageHeroRamMb, 0, ' МБ')} · потоков {format(series.AverageHeroThreads, 1, '')}</span></div>)}</div><p className="soft-note">{benchmark.overheadTest.SummaryText}</p></section>}
    <div className="benchmark-pair">{[["До изменений", baseline, 'baseline'], ["После изменений", after, 'after']].map(([label, result, kind]) => <section className={`panel benchmark-card ${result ? 'benchmark-ready' : ''}`} key={kind}><div className="section-head"><div><div className="panel-kicker">{label}</div><h2>{result?.ExecutableName || (kind === 'baseline' ? 'Первый замер' : 'Второй замер')}</h2></div><button className={kind === 'after' ? 'action-primary' : 'action-secondary'} disabled={benchmark.isCapturing || !benchmark.selectedProcessId} onClick={() => send('benchmarkCapture', { kind, processId: Number(benchmark.selectedProcessId) })}>{kind === 'after' ? 'Замер после' : 'Замер до'}<ArrowRight size={16}/></button></div>{result ? <><div className="benchmark-meta"><span>{result.SourceFileName}</span><span>{Number(result.SampleCount).toLocaleString('ru-RU')} кадров · {Number(result.TelemetrySampleCount || 0).toLocaleString('ru-RU')} срезов</span></div>{(result.RunSummaryText || result.ConditionsSummary) && <div className="benchmark-conditions"><span>{result.RunSummaryText}</span>{result.ConditionsSummary && <span>{result.ConditionsSummary}</span>}</div>}{result.AverageHeroCpuPercent != null && <div className="benchmark-conditions"><span>HeroTweaker во время замера: ЦП ср. {format(result.AverageHeroCpuPercent, 2, '%')} / пик {format(result.PeakHeroCpuPercent, 2, '%')} · ОЗУ {format(result.AverageHeroRamMb, 0, ' МБ')} · потоков {format(result.AverageHeroThreads, 1, '')}</span></div>}{result.PrimaryDiagnosis && <div className="benchmark-diagnosis"><b>Вероятная причина</b><span>{result.PrimaryDiagnosis}</span>{result.DiagnosisConfidence && <small>Достоверность: {result.DiagnosisConfidence}</small>}{result.DiagnosisExplanation && <p>{result.DiagnosisExplanation}</p>}{Array.isArray(result.Recommendations) && result.Recommendations.length > 0 && <div className="benchmark-recommendations"><b>Как исправить или проверить</b>{result.Recommendations.map((recommendation, index) => <div key={index}><strong>{recommendation.Title}</strong><span>{recommendation.Details}</span></div>)}</div>}</div>}<div className="benchmark-stats">{metrics.slice(0,4).map(([title,key,digits,unit]) => <div key={key}><small>{title}</small><b>{format(result[key],digits,unit)}</b></div>)}</div><div className="benchmark-telemetry-grid">{metrics.slice(4).map(([title,key,digits,unit]) => <div key={key}><small>{title}</small><b>{format(result[key],digits,unit)}</b></div>)}</div>{result.DiagnosticFindings?.length>0&&<div className="benchmark-findings"><b>Сигналы для проверки · эвристическая оценка</b>{result.DiagnosticFindings.map((finding,index)=><p key={index}><span>•</span>{finding}</p>)}</div>}<button className="text-action import-action" onClick={() => send('benchmarkImport', { kind })}>Импортировать другой CSV<ArrowRight size={14}/></button></> : <div className="empty-inline"><AudioWaveform size={16}/>{kind === 'baseline' ? 'Выберите приложение выше и запишите исходный замер до изменений. Одинаковая сцена делает сравнение полезнее.' : 'После изменений повторите ту же сцену и запишите второй замер.'}</div>}</section>)}</div>
    {baseline && after && <section className="panel benchmark-compare"><div className="section-head"><div><div className="panel-kicker">Измеренные данные</div><h2>До / после</h2></div><div className="fps-delta">{benchmark.averageDelta}</div></div>{benchmark.comparisonWarnings && <div className="benchmark-warning">{benchmark.comparisonWarnings}</div>}{optimization && <div className="benchmark-optimization"><div className="benchmark-optimization-head"><b>Разница до → после</b><span>{optimization.verdict}</span></div><div className="benchmark-optimization-grid"><div><small>Средний FPS</small><b>{optimization.fps}</b></div><div><small>1% low</small><b>{optimization.low}</b></div><div><small>0.1% low</small><b>{optimization.ultraLow}</b></div><div><small>Статтеры</small><b>{optimization.stutter}</b></div></div></div>}{(baseline.PrimaryDiagnosis || after.PrimaryDiagnosis) && <div className="benchmark-diagnosis-compare"><div><small>Причина до</small><span>{baseline.PrimaryDiagnosis || '—'}</span></div><div><small>Причина после</small><span>{after.PrimaryDiagnosis || '—'}</span></div></div>}<div className="compare-table"><div className="compare-head"><span>Метрика</span><span>До</span><span>После</span><span>Изменение</span></div>{metrics.map(([title,key,digits,unit]) => { const before = baseline[key], current = after[key]; const delta = before == null || current == null ? null : current - before; return <div className="compare-row" key={key}><span>{title}</span><b>{format(before,digits,unit)}</b><b>{format(current,digits,unit)}</b><small>{delta == null ? 'Недоступно' : `${delta > 0 ? '+' : ''}${format(delta,digits,unit)}`}</small></div> })}</div><p className="sensor-note">Счётчики, недоступные драйверу или Windows, остаются прочерками. В сравнении используются только значения из CSV/телеметрии.</p></section>}
    {benchmark.isSpikeDiagnosing && <div className="capture-state"><span className="loader-ring"/>{benchmark.spikeStatus || 'Анализирую скачки времени кадра…'}</div>}
    {benchmark.spikeDiagnosis && <SpikeDiagnosisPanel diagnosis={benchmark.spikeDiagnosis}/>}
    <div className="benchmark-status"><span className="status-dot"/>{benchmark.status || 'Ожидание первого замера'}</div>
  </div>
}

const APP_TABS = [
  { index: 0, label: 'Каталог', icon: PackageOpen },
  { index: 1, label: 'Установленные', icon: PackageCheck },
  { index: 2, label: 'Остатки', icon: RotateCcw },
  { index: 3, label: 'Системные приложения', icon: Store },
]
const APP_CATEGORY_ORDER = ['Microsoft', 'Браузеры', 'Разработка', 'Утилиты', 'Общение', 'Медиа', 'Графика и дизайн', 'Безопасность', 'Облако и файлы', 'Игры']
const appInitials = name => (name || '?').split(/\s+/).filter(Boolean).slice(0, 2).map(part => part[0]).join('').toUpperCase()

function ApplicationsModule({ data }) {
  const apps = data.applications || {}
  const [catalogQuery, setCatalogQuery] = useState('')
  const [catalogCategory, setCatalogCategory] = useState('Все')
  const [uwpQuery, setUwpQuery] = useState('')
  const [storeQuery, setStoreQuery] = useState('')
  const [selectedStoreCandidate, setSelectedStoreCandidate] = useState(null)
  const [selectedUwpRemoval, setSelectedUwpRemoval] = useState(null)
  const [selectedUwpResidues, setSelectedUwpResidues] = useState(new Set())
  const [pendingUwpCleanup, setPendingUwpCleanup] = useState(false)
  const [brokenIcons, setBrokenIcons] = useState(new Set())

  const busy = !!data.isGlobalBusy
  const tab = apps.tab ?? 0
  const catalog = apps.catalog || []
  const installed = apps.installed || []
  const leftovers = apps.leftovers || []
  const uwp = apps.uwp || []
  const uwpResidues = apps.uwpResidues || []
  const storeCandidates = apps.storeCandidates || []
  const isRefreshing = !!apps.isRefreshing
  const uwpBusy = !!apps.uwpBusy
  const storeBusy = !!apps.storeSearchBusy || !!apps.storeInstallBusy
  const recentlyRemovedNames = apps.recentlyRemovedNames || []
  const normalizedCatalogQuery = catalogQuery.trim().toLowerCase()
  const normalizedUwpQuery = uwpQuery.trim().toLowerCase()

  const categories = useMemo(() => {
    const counts = new Map()
    catalog.forEach(item => {
      const category = item.category || 'Другое'
      counts.set(category, (counts.get(category) || 0) + 1)
    })
    return [...counts.entries()].sort((a, b) => {
      const ai = APP_CATEGORY_ORDER.indexOf(a[0])
      const bi = APP_CATEGORY_ORDER.indexOf(b[0])
      return (ai < 0 ? APP_CATEGORY_ORDER.length : ai) - (bi < 0 ? APP_CATEGORY_ORDER.length : bi) || a[0].localeCompare(b[0], 'ru')
    })
  }, [catalog])

  const filteredCatalog = catalog.filter(item => {
    if (catalogCategory !== 'Все' && (item.category || 'Другое') !== catalogCategory) return false
    if (!normalizedCatalogQuery) return true
    return `${item.name} ${item.category} ${item.description} ${item.id}`.toLowerCase().includes(normalizedCatalogQuery)
  })
  const catalogSections = categories
    .filter(([category]) => catalogCategory === 'Все' || catalogCategory === category)
    .map(([category, count]) => ({
      category,
      count,
      items: filteredCatalog.filter(item => (item.category || 'Другое') === category),
    }))
    .filter(section => section.items.length > 0)

  const filteredUwp = uwp.filter(item => `${item.name} ${item.publisher} ${item.status}`.toLowerCase().includes(normalizedUwpQuery))
  const uwpResidueIds = uwpResidues.map(item => item.id)
  const uwpResidueSignature = `${apps.uwpResiduePackageName || ''}|${uwpResidueIds.join('|')}`
  useEffect(() => { setSelectedUwpResidues(new Set()) }, [uwpResidueSignature])

  const toggleUwpResidue = (id, checked) => setSelectedUwpResidues(current => {
    const next = new Set(current)
    if (checked) next.add(id)
    else next.delete(id)
    return next
  })

  return <div className="module-workspace apps-workspace">
    <section className="panel apps-hero">
      <div className="apps-hero-copy">
        <div className="panel-kicker">WinGet · установка и обслуживание</div>
        <h2>Программы и пакеты</h2>
        <p>Проверенный каталог WinGet, установленные программы, безопасная очистка остатков и системные приложения Windows.</p>
      </div>
      <div className="apps-tabs segmented-tabs" role="tablist" aria-label="Разделы приложений">
        {APP_TABS.map(item => {
          const Icon = item.icon
          const active = tab === item.index
          return <button key={item.index} role="tab" aria-selected={active} className={active ? 'segment-active' : ''} onClick={() => send('appsTab', { index: item.index })}>
            <Icon size={15}/><span>{item.label}</span>
            {item.index === 1 && apps.selectedUninstallCount > 0 && <span className="apps-tab-badge">{apps.selectedUninstallCount}</span>}
          </button>
        })}
      </div>
    </section>

    {tab === 0 && <div className="apps-pane">
      <div className="panel apps-toolbar">
        <div>
          <div className="module-count">{filteredCatalog.length} из {catalog.length} приложений</div>
          <small className="soft-note">Установка выполняется через WinGet с автоматическим принятием условий источника и пакета.</small>
        </div>
        <label className="module-search">
          <Search size={16}/>
          <input value={catalogQuery} onChange={event => setCatalogQuery(event.target.value)} placeholder="Название, категория или идентификатор" aria-label="Поиск по каталогу приложений"/>
        </label>
      </div>

      <div className="app-category-bar" role="tablist" aria-label="Категории приложений">
        <button role="tab" aria-selected={catalogCategory === 'Все'} className={`app-category-chip ${catalogCategory === 'Все' ? 'is-active' : ''}`} onClick={() => setCatalogCategory('Все')}>
          <span>Все</span><small>{catalog.length}</small>
        </button>
        {categories.map(([category, count]) => <button key={category} role="tab" aria-selected={catalogCategory === category} className={`app-category-chip ${catalogCategory === category ? 'is-active' : ''}`} onClick={() => setCatalogCategory(category)}>
          <span>{category}</span><small>{count}</small>
        </button>)}
      </div>

      {catalogSections.length ? <div className="catalog-sections">
        {catalogSections.map(section => <section className="panel catalog-section" key={section.category}>
          <div className="catalog-section-head">
            <div><div className="panel-kicker">{section.category === 'Microsoft' ? 'Приложения Microsoft' : 'Категория'}</div><h3>{section.category}</h3></div>
            <span className="quiet-count">{section.items.length}</span>
          </div>
          <div className="catalog-grid">
            {section.items.map(item => <article className="catalog-card" key={item.id}>
              <div className="catalog-card-top">
                {item.iconUrl && !brokenIcons.has(item.id)
                  ? <img className="catalog-icon" src={item.iconUrl} alt="" loading="lazy" onError={() => setBrokenIcons(current => new Set(current).add(item.id))}/>
                  : <span className="catalog-mark" aria-hidden="true">{appInitials(item.name)}</span>}
                <div className="catalog-copy">
                  <div className="catalog-name-row">
                    <h4>{item.name}</h4>
                    {item.category === 'Microsoft' && <span className="catalog-source">Microsoft</span>}
                  </div>
                  <code>{item.id}</code>
                </div>
              </div>
              <p>{item.description}</p>
              <button className="action-primary catalog-install" disabled={item.isInstalling || busy} onClick={() => send('moduleAction', { command: 'installCatalogApp', id: item.id })}>
                <Download size={15}/>{item.isInstalling ? 'Установка…' : 'Установить'}
              </button>
            </article>)}
          </div>
        </section>)}
      </div> : <div className="panel empty-workspace">
        <PackageOpen size={22}/><b>Ничего не найдено</b><span>Измените запрос или выберите другую категорию каталога.</span>
      </div>}
    </div>}

    {tab === 1 && <div className="apps-pane">
      <div className="panel apps-toolbar">
        <div>
          <div className="module-count">{isRefreshing ? 'Обновляю список…' : `${installed.length} программ`}</div>
          <small className="soft-note">Отметьте несколько строк для пакетного удаления. Для MSI используется тихий деинсталлятор, для остальных — штатный.</small>
        </div>
        <div className="apps-toolbar-actions">
          <label className="module-search">
            <Search size={16}/>
            <input value={apps.search || ''} onChange={event => send('appsSearch', { value: event.target.value })} placeholder="Фильтр по названию" aria-label="Поиск установленных программ"/>
          </label>
          <button className="action-secondary" disabled={isRefreshing || busy} onClick={() => send('moduleAction', { command: 'refreshApps' })}>
            <RefreshCw size={15}/>{isRefreshing ? 'Обновляю…' : 'Обновить'}
          </button>
          <button className="action-primary" disabled={!apps.selectedUninstallCount || busy} onClick={() => send('moduleAction', { command: 'uninstallApps' })}>
            <Trash2 size={15}/>Удалить выбранные · {apps.selectedUninstallCount || 0}
          </button>
        </div>
      </div>

      {isRefreshing && !installed.length ? <div className="panel apps-loading">
        <span className="loader-ring"/><span>Получаю список установленных программ…</span>
      </div> : <section className="panel table-panel">
        <div className="app-table app-table-head"><span>Программа</span><span>Версия</span><span>Издатель</span><span>Размер</span><span>Выбор</span></div>
        <div className="app-table-body">
          {installed.map(item => <label className={`app-table app-row ${item.isSelected ? 'app-row-selected' : ''}`} key={item.id}>
            <span className="app-name">
              <b>{item.name}</b>
              <small>{item.removalStatus || (item.installDate ? `Установлено ${item.installDate}` : 'Дата установки не указана')}</small>
            </span>
            <span>{item.version || '—'}</span>
            <span className="ellipsize">{item.publisher || '—'}</span>
            <span>{item.size || '—'}</span>
            <input type="checkbox" aria-label={`Выбрать ${item.name}`} checked={item.isSelected} onChange={event => send('appTarget', { kind: 'installed', id: item.id, value: event.target.checked })}/>
          </label>)}
          {!installed.length && <div className="empty-workspace">
            <PackageCheck size={22}/><b>Список пока пуст</b><span>Нажми «Обновить», чтобы получить установленные программы.</span>
          </div>}
        </div>
      </section>}
    </div>}

    {tab === 2 && <div className="apps-pane apps-split-layout">
      <div className="apps-main-column">
        <div className="panel apps-toolbar">
          <div>
            <div className="module-count">Остатки удалённых программ</div>
            <small className="soft-note">{apps.recentlyRemovedCount > 0 ? `В этом сеансе удалено программ: ${apps.recentlyRemovedCount}. Поиск идёт только по ним.` : 'Сначала удалите программу на вкладке «Установленные» — остатки ищутся только по успешно удалённым приложениям.'}</small>
            {!!recentlyRemovedNames.length && <div className="apps-removed-chips">{recentlyRemovedNames.map(name => <span key={name}>{name}</span>)}</div>}
          </div>
          <div className="apps-toolbar-actions">
            <button className="action-secondary" disabled={busy} onClick={() => send('moduleAction', { command: 'scanLeftovers' })}>
              <Search size={15}/>Найти остатки
            </button>
            <button className="action-primary" disabled={!apps.selectedLeftoverCount || busy} onClick={() => send('moduleAction', { command: 'removeLeftovers' })}>
              <Trash2 size={15}/>В Корзину · {apps.selectedLeftoverCount || 0}
            </button>
          </div>
        </div>

        <section className="panel leftovers-list">
          {leftovers.length ? leftovers.map(item => <label className="leftover-row" key={item.id}>
            <input type="checkbox" aria-label={`Выбрать ${item.program}`} checked={item.isSelected} onChange={event => send('appTarget', { kind: 'leftover', id: item.id, value: event.target.checked })}/>
            <div><b>{item.program}</b><small>{item.path}</small></div>
            <span className="leftover-kind">{item.kind}</span>
          </label>) : <div className="empty-workspace">
            <PackageCheck size={22}/><b>{apps.hasLeftovers ? 'Найденные остатки недоступны' : 'Остатки ещё не искали'}</b>
            <span>Нажми «Найти остатки» после удаления программы. Каталоги установленных приложений сюда не попадают.</span>
          </div>}
        </section>
      </div>

      <aside className="panel apps-side-panel">
        <div className="panel-kicker">Системные приложения</div>
        <h3>Восстановление Store и UWP</h3>
        <p>Повторная регистрация встроенных пакетов Windows и штатный сброс кэша Microsoft Store.</p>
        <div className="apps-side-actions">
          <button className="action-secondary" disabled={busy} onClick={() => send('storeRestore')}><Store size={15}/>Восстановить Store</button>
          <button className="action-secondary" disabled={busy} onClick={() => send('storeCacheReset')}><RefreshCw size={15}/>Сбросить кэш Store</button>
          <button className="action-secondary" disabled={busy} onClick={() => send('moduleAction', { command: 'restoreUwp' })}><PackageCheck size={15}/>Перерегистрировать UWP</button>
        </div>
        <div className="apps-danger-note"><Info size={15}/><span>Удаление Microsoft Store Windows не поддерживается. Остатки отправляются в Корзину; ошибки показываются в уведомлении.</span></div>
      </aside>
    </div>}

    {tab === 3 && <div className="apps-pane">
      <div className="panel apps-toolbar">
        <div>
          <div className="module-count">{filteredUwp.length} из {uwp.length} системных пакетов</div>
          <small className="soft-note">Встроенные пакеты Microsoft. Недоступные локально приложения можно найти в официальном Microsoft Store.</small>
        </div>
        <div className="apps-toolbar-actions">
          <label className="module-search">
            <Search size={16}/>
            <input value={uwpQuery} onChange={event => setUwpQuery(event.target.value)} placeholder="Фильтр пакетов" aria-label="Поиск по системным приложениям"/>
          </label>
          <button className="action-secondary" disabled={uwpBusy || storeBusy} onClick={() => send('uwpRefresh')}>
            <RefreshCw size={15}/>{uwpBusy ? 'Обновляю…' : 'Обновить список'}
          </button>
        </div>
      </div>

      <section className="panel apps-store-search">
        <div>
          <div className="panel-kicker">Microsoft Store · WinGet</div>
          <h3>Найти приложение в Store</h3>
          <p className="soft-note">Поиск идёт по официальному источнику msstore. Установка — только после подтверждения найденного пакета.</p>
        </div>
        <div className="apps-store-controls">
          <label className="module-search store-query">
            <Store size={16}/>
            <input value={storeQuery} onChange={event => setStoreQuery(event.target.value)} placeholder="Например, Notepad или Microsoft Photos" aria-label="Поиск в Microsoft Store"/>
          </label>
          <button className="action-primary" disabled={!storeQuery.trim() || storeBusy || uwpBusy} onClick={() => send('uwpStoreSearch', { packageName: storeQuery })}>
            <Search size={15}/>{apps.storeSearchBusy ? 'Поиск…' : 'Искать в Store'}
          </button>
        </div>
      </section>

      {!!storeCandidates.length && <section className="panel store-candidates">
        <div className="section-head">
          <div>
            <div className="panel-kicker">Microsoft Store · результаты WinGet</div>
            <h3>Выберите приложение</h3>
            <p className="soft-note">Проверьте название и идентификатор: установка будет выполнена только из официального источника Microsoft Store.</p>
          </div>
        </div>
        <div className="store-candidate-list">
          {storeCandidates.map(item => <article key={item.id}>
            <span><b>{item.name}</b><small>{item.id} · {item.version}</small></span>
            <button className="action-primary" disabled={storeBusy || uwpBusy} onClick={() => setSelectedStoreCandidate(item)}>
              <Download size={15}/>Выбрать
            </button>
          </article>)}
        </div>
      </section>}

      <section className="panel uwp-list">
        <div className="uwp-list-head"><span>Приложение</span><span>Версия</span><span>Состояние</span><span>Действие</span></div>
        {uwpBusy && !filteredUwp.length ? <div className="apps-loading"><span className="loader-ring"/><span>Получаю список UWP-пакетов…</span></div> : filteredUwp.map(item => <article className="uwp-row" key={item.name}>
          <div className="uwp-app">
            <PackageCheck size={16}/>
            <span><b>{item.name.replace(/^Microsoft\./, '').replaceAll('.', ' ')}</b><small>{item.name} · {item.publisher || 'Microsoft'}</small></span>
          </div>
          <span>{item.version || '—'}</span>
          <span className={item.isInstalled ? 'uwp-installed' : 'uwp-staged'}>{item.status}</span>
          <button
            className={item.canRemove ? 'action-secondary' : 'action-primary'}
            disabled={busy || storeBusy || uwpBusy || (!item.canInstall && !item.canRemove && !item.canSearchStore)}
            onClick={() => item.canRemove ? setSelectedUwpRemoval(item) : item.canSearchStore && !item.canInstall ? send('uwpStoreSearch', { packageName: item.name }) : send('uwpAction', { packageName: item.name, action: 'install' })}
          >
            {item.canRemove ? <><Trash2 size={15}/>Удалить</> : item.canInstall ? <><Download size={15}/>Установить</> : item.canSearchStore ? <><Store size={15}/>Найти в Store</> : 'Недоступно'}
          </button>
        </article>)}
        {!uwpBusy && !filteredUwp.length && <div className="empty-workspace"><PackageCheck size={22}/><b>Пакеты не найдены</b><span>Измените фильтр или используйте поиск Microsoft Store выше.</span></div>}
      </section>

      {!!uwpResidues.length && <section className="panel uwp-residues">
        <div className="section-head">
          <div><div className="panel-kicker">Остатки пакета</div><h2>{apps.uwpResiduePackageName}</h2></div>
          <div className="module-actions">
            <button className="text-action" disabled={uwpBusy || storeBusy} onClick={() => setSelectedUwpResidues(new Set(uwpResidueIds))}>Выбрать все</button>
            <button className="text-action" disabled={uwpBusy || storeBusy} onClick={() => setSelectedUwpResidues(new Set())}>Снять выбор</button>
            <button className="action-secondary" disabled={uwpBusy || storeBusy} onClick={() => send('uwpCleanupScan', { packageName: apps.uwpResiduePackageName })}><RefreshCw size={15}/>Пересканировать</button>
            <button className="action-primary" disabled={!selectedUwpResidues.size || busy || uwpBusy || storeBusy} onClick={() => setPendingUwpCleanup(true)}>
              <Trash2 size={15}/>Очистить · {selectedUwpResidues.size}
            </button>
          </div>
        </div>
        <p>Проверь каждый объект. Папки данных перемещаются в Корзину, ключи реестра сначала сохраняются в резервную копию. Служба попадает в список только если её файл находится в каталоге пакета.</p>
        <div className="uwp-residue-list">
          {uwpResidues.map(item => <label className="uwp-residue-row" key={item.id}>
            <input type="checkbox" aria-label={`Выбрать ${item.path}`} checked={selectedUwpResidues.has(item.id)} onChange={event => toggleUwpResidue(item.id, event.target.checked)}/>
            <span><b>{item.kind}</b><small>{item.description}</small><code>{item.path}</code></span>
          </label>)}
        </div>
      </section>}

      {pendingUwpCleanup && <div className="repair-modal-backdrop" role="presentation" onMouseDown={event => { if (event.target === event.currentTarget) setPendingUwpCleanup(false) }}>
        <section className="repair-modal" role="dialog" aria-modal="true" aria-label="Подтверждение очистки остатков UWP">
          <div className="panel-kicker">Подтверждение очистки</div>
          <h2>Удалить выбранные остатки?</h2>
          <p>Будет обработано объектов: {selectedUwpResidues.size} для пакета {apps.uwpResiduePackageName}. Папки данных будут перемещены в Корзину, ключи реестра — удалены после создания резервной копии.</p>
          <div className="repair-confirm-note">Не удаляйте объекты, если не уверены, что они относятся к удалённому пакету.</div>
          <div className="repair-modal-actions">
            <button className="action-secondary" onClick={() => setPendingUwpCleanup(false)}>Отмена</button>
            <button className="action-primary" disabled={busy || uwpBusy || storeBusy} onClick={() => { send('uwpCleanupApply', { packageName: apps.uwpResiduePackageName, ids: [...selectedUwpResidues] }); setPendingUwpCleanup(false) }}>
              <Trash2 size={15}/>Очистить
            </button>
          </div>
        </section>
      </div>}

      {selectedStoreCandidate && <div className="repair-modal-backdrop" role="presentation" onMouseDown={event => { if (event.target === event.currentTarget) setSelectedStoreCandidate(null) }}>
        <section className="repair-modal" role="dialog" aria-modal="true" aria-label="Подтверждение установки из Microsoft Store">
          <div className="panel-kicker">Подтверждение установки</div>
          <h2>{selectedStoreCandidate.name}</h2>
          <p>Приложение будет установлено через официальный источник Microsoft Store.</p>
          <div className="repair-change"><b>Идентификатор Store</b><span>{selectedStoreCandidate.id}</span></div>
          <div className="repair-modal-actions">
            <button className="action-secondary" onClick={() => setSelectedStoreCandidate(null)}>Отмена</button>
            <button className="action-primary" disabled={storeBusy || uwpBusy} onClick={() => { send('uwpStoreInstall', { productId: selectedStoreCandidate.id }); setSelectedStoreCandidate(null) }}>
              {apps.storeInstallBusy ? 'Установка…' : 'Подтвердить установку'}
            </button>
          </div>
        </section>
      </div>}

      {selectedUwpRemoval && <div className="repair-modal-backdrop" role="presentation" onMouseDown={event => { if (event.target === event.currentTarget) setSelectedUwpRemoval(null) }}>
        <section className="repair-modal" role="dialog" aria-modal="true" aria-label="Удаление UWP-пакета">
          <div className="panel-kicker">Удаление UWP-пакета</div>
          <h2>{selectedUwpRemoval.name.replace(/^Microsoft\./, '').replaceAll('.', ' ')}</h2>
          <p>Удалится из текущего профиля{selectedUwpRemoval.isProvisioned ? ' и из образа Windows для новых профилей' : ''}. После этого будет выполнен поиск точных остатков: данных приложения, ключей реестра с точным именем пакета и связанных служб.</p>
          <div className="repair-confirm-note">Данные приложения могут содержать локальные настройки и сохранения. Общие компоненты Windows и службы вне каталога пакета не затрагиваются.</div>
          <div className="repair-modal-actions">
            <button className="action-secondary" onClick={() => setSelectedUwpRemoval(null)}>Отмена</button>
            <button className="action-primary" disabled={busy || uwpBusy || storeBusy} onClick={() => { send('uwpAction', { packageName: selectedUwpRemoval.name, action: 'remove' }); setSelectedUwpRemoval(null) }}>
              <Trash2 size={15}/>Удалить пакет
            </button>
          </div>
        </section>
      </div>}
    </div>}
  </div>
}

function RepairModule({ data }) {
  const repair = data.repair || { profiles: [], isBusy: false }
  const [selected, setSelected] = useState(null)
  const profile = repair.profiles.find(item => item.id === selected)
  return <div className="module-workspace repair-workspace">
    <section className="panel repair-intro"><div className="panel-kicker"><ShieldCheck size={16}/>Восстановление совместимости</div><h2>Вернуть Windows к исходному поведению</h2><p>Выбери сценарий, проверь конкретные изменения и только потом подтверди их. Это помогает откатить параметры HeroTweaker, которые могли повлиять на игру или приложение.</p></section>
    <div className="repair-profile-grid">{repair.profiles.map(item=><article className="panel repair-profile" key={item.id}><div className="repair-profile-icon"><Wrench size={16}/></div><div className="repair-profile-copy"><h3>{item.name}</h3><p>{item.description}</p><small>{item.changes.length ? `${item.changes.length} параметров к восстановлению${item.requiresRestart ? ' · потребуется перезагрузка' : ''}` : 'Изменений не требуется'}</small></div><button className="action-primary" disabled={repair.isBusy || !item.changes.length} onClick={()=>setSelected(item.id)}>{item.changes.length?'Проверить изменения':'Всё восстановлено'}<ArrowRight size={16}/></button></article>)}</div>
    <section className="panel repair-note"><b>Границы восстановления</b><p>Профили управляют только перечисленными твиками HeroTweaker. Они не отменяют изменения других программ или ручные настройки. Для Majestic некоторые оверлеи сами по себе могут мешать запуску, поэтому приложение не будет включать Game Bar или запись экрана автоматически.</p></section>
    {profile && <div className="repair-modal-backdrop" role="presentation" onMouseDown={event=>{if(event.target===event.currentTarget)setSelected(null)}}><section className="repair-modal" role="dialog" aria-modal="true"><div className="panel-kicker">Предпросмотр и подтверждение</div><h2>{profile.name}</h2><p>{profile.description}</p><div className="repair-change-list">{profile.changes.map(change=><article className="repair-change" key={change.id}><div><b>{change.name}</b><small>{change.reason}</small></div><span>{change.currentState?'Включён → отключить':'Ожидание → отменить'}</span></article>)}</div><div className="repair-confirm-note">Будет обработано параметров: {profile.changes.length}.{profile.requiresRestart?' После завершения рекомендуется перезагрузить ПК.':''}</div><div className="repair-modal-actions"><button className="action-secondary" onClick={()=>setSelected(null)}>Отмена</button><button className="action-primary" disabled={repair.isBusy||!profile.changes.length} onClick={()=>{send('repairApply',{profileId:profile.id});setSelected(null)}}>Подтвердить и начать</button></div></section></div>}
  </div>
}

function StartupModule({ data }) {
  const startup = data.startup || { items: [] }
  return <div className="module-workspace service-workspace">
    <section className="panel module-toolbar"><div><div className="panel-kicker">Автозагрузка Windows</div><h2>{startup.count || 0} записей <span className="inline-subtle">· {startup.highImpactCount || 0} с высоким влиянием</span></h2><p className="soft-note">Состояние меняется для выбранной записи в реестре или папке автозагрузки.</p></div><button className="action-secondary" disabled={startup.isScanning} onClick={() => send('moduleAction', { command: 'scanStartup' })}><RefreshCw size={16}/>{startup.isScanning ? 'Сканирование…' : 'Пересканировать'}</button></section>
    <section className="panel startup-list">{startup.items?.length ? startup.items.map(item => <article className="startup-row" key={item.id}><div className={`startup-led ${item.isEnabled ? 'led-on' : ''}`}/><div className="startup-copy"><div className="startup-title"><b>{item.name}</b><span className={`impact-tag ${item.impact?.toLowerCase().includes('высокое') ? 'impact-high' : item.impact?.toLowerCase().includes('среднее') ? 'impact-medium' : ''}`}>{item.impact?.toLowerCase()}</span><small>{item.publisher}</small></div><small className="startup-command">{item.command || item.location}</small></div><label className="toggle-control"><input type="checkbox" checked={item.isEnabled} disabled={startup.isScanning} onChange={event => send('startupTarget', { id: item.id, value: event.target.checked })}/><i/></label></article>) : <div className="empty-workspace"><Activity size={18}/>{startup.isScanning ? 'Собираю записи Run и папок автозагрузки…' : 'Записи автозагрузки не загружены. Запусти пересканирование.'}</div>}</section>
  </div>
}

function DriversModule({ data }) {
  const drivers = data.drivers || { logs: [] }
  const updates = drivers.updates || []
  const selectedCount = drivers.selectedCount ?? updates.filter(item => item.isSelected).length
  const selectedSize = updates.filter(item => item.isSelected).reduce((sum, item) => sum + (item.sizeBytes || 0), 0)
  const formatBytes = bytes => bytes <= 0 ? '' : bytes >= 1024 * 1024 * 1024 ? `${(bytes / 1024 / 1024 / 1024).toFixed(1)} ГБ` : bytes >= 1024 * 1024 ? `${(bytes / 1024 / 1024).toFixed(1)} МБ` : `${Math.max(1, Math.round(bytes / 1024))} КБ`
  const commands = [
    ['driverSearch', 'Поиск в Windows Update', Search], ['driverBackup', 'Экспорт драйверов', Download],
    ['driverRestore', 'Импорт из резервной копии', PackageCheck], ['installVCRuntimes', 'Visual C++ Runtime', PackageOpen],
    ['rescanPnp', 'Пересканировать устройства', RefreshCw], ['installDriverFolder', 'Установка из каталога', Store],
  ]
  return <div className="module-workspace service-workspace">
    <section className="panel module-toolbar"><div><div className="panel-kicker">Драйверы · устройства и пакеты</div><h2>Обслуживание оборудования</h2><p className="soft-note">Обновления поступают через Windows Update. Перед установкой автоматически создаётся точка восстановления и экспортируется резервная копия драйверов.</p></div><div className="driver-toolbar-side"><span className={`device-state ${drivers.isRunning ? 'device-busy' : ''}`}><i/>{drivers.isRunning ? 'Выполняется' : 'Готов'}</span>{drivers.isRunning && <div className="progress-track driver-progress-track"><i style={{ width: `${drivers.progress || 0}%` }}/></div>}</div></section>
    <div className="driver-command-grid">{commands.map(([command, label, Icon]) => <button className="panel driver-command" key={command} disabled={drivers.isRunning} onClick={() => send('moduleAction', { command })}><span><Icon size={16}/></span><b>{label}</b><ArrowRight size={16}/></button>)}</div>
    {drivers.isInstalling && <section className="panel driver-install-panel">
      <div className="section-head"><div><div className="panel-kicker">Установка драйверов · {drivers.phase === 'downloading' ? 'загрузка' : drivers.phase === 'installing' ? 'установка' : 'подготовка'}</div><h2>{drivers.message || 'Выполняется установка…'}</h2></div><div className="driver-install-actions"><b className="driver-install-percent">{Math.round(drivers.progress || 0)}%</b><button className="action-danger" disabled={!drivers.canCancel} onClick={() => send('driverCancel')}><X size={16}/>Отменить установку</button></div></div>
      <div className="progress-track driver-install-track"><i style={{ width: `${drivers.progress || 0}%` }}/></div>
      <p className="soft-note">Отмена запрашивает остановку текущей операции Windows Update; уже установленные драйверы останутся в системе.</p>
    </section>}
    {drivers.rebootRequired && <section className="panel driver-reboot-banner"><div><div className="panel-kicker">Требуется перезагрузка</div><p>Драйверы установлены. Перезагрузите Windows, чтобы завершить установку.</p></div><RotateCcw size={18}/></section>}
    {drivers.hasUpdates && <section className="panel update-driver-list">
      <div className="section-head"><div><div className="panel-kicker">Обновления найдены</div><h2>{updates.length} драйверов · выбрано {selectedCount}{selectedSize > 0 ? ` · ${formatBytes(selectedSize)}` : ''}</h2><p className="soft-note">{drivers.status}</p></div><div className="driver-list-actions"><button className="action-secondary" disabled={drivers.isRunning} onClick={() => send('driverSelectAll', { value: true })}>Выбрать все</button><button className="action-secondary" disabled={drivers.isRunning} onClick={() => send('driverSelectAll', { value: false })}>Снять все</button><button className="action-primary" disabled={drivers.isRunning || selectedCount === 0} onClick={() => send('moduleAction', { command: 'installDriverUpdates' })}><Download size={16}/>Установить отмеченные · {selectedCount}</button></div></div>
      <div className="driver-update-list">{updates.map(item => <article className={`driver-update-row driver-update-${item.statusKind || 'idle'}`} key={item.id}>
        <label className="driver-update-check"><input type="checkbox" checked={!!item.isSelected} disabled={drivers.isRunning} onChange={event => send('driverTarget', { id: item.id, value: event.target.checked })}/></label>
        <div className="driver-update-copy"><b>{item.title}</b>{item.description && <small>{item.description}</small>}
          {(item.statusKind === 'downloading' || item.statusKind === 'installing') && <div className="progress-track driver-update-progress"><i style={{ width: `${item.progress || 0}%` }}/></div>}
        </div>
        <div className="driver-update-meta"><span className="driver-update-size">{item.size}</span><span className={`driver-update-status status-${item.statusKind || 'idle'}`}>{item.statusText || (item.isSelected ? 'Отмечен' : 'Пропущен')}</span></div>
      </article>)}</div>
    </section>}
    {!drivers.hasUpdates && drivers.status && <section className="panel empty-inline update-driver-status"><Info size={16}/><span>{drivers.status}</span></section>}
    <section className="panel log-panel"><div className="section-head"><div><div className="panel-kicker">Журнал выполнения</div><h2>Операции с драйверами</h2></div><span className="quiet-count">{drivers.logs?.length || 0} событий</span></div><div className="module-log">{drivers.logs?.length ? drivers.logs.map((item, index) => <div className={`log-row log-${item.level?.toLowerCase()}`} key={`${item.time}-${index}`}><time>{item.time}</time><b>{item.prefix}</b><span>{item.message}</span></div>) : <div className="empty-workspace">Результаты команд будут отображаться здесь.</div>}</div></section>
  </div>
}

function DeveloperModule({ data }) {
  const dev = data.developer || { components: [], paths: [] }
  return <div className="module-workspace service-workspace">
    <section className="panel module-toolbar"><div><div className="panel-kicker">Среда разработки · PATH</div><h2>Аудит среды разработки</h2><p className="soft-note">Проверка доступности компиляторов, SDK и записей переменной PATH.</p></div><button className="action-secondary" disabled={dev.isScanning} onClick={() => send('moduleAction', { command: 'scanDeveloper' })}><RefreshCw size={16}/>{dev.isScanning ? 'Сканирование…' : 'Пересканировать'}</button></section>
    <div className="dev-component-grid">{dev.components?.map(item => <article className="panel dev-component" key={item.id}><div className={`dev-status dev-${item.statusCode?.toLowerCase()}`}/><div><span className="micro-label">{item.status}</span><h3>{item.name}</h3><b>{item.version}</b><small>{item.path || item.details}</small></div></article>)}</div>
    <section className="panel dev-inspector"><div className="section-head"><div><div className="panel-kicker">Разрешение команды</div><h2>Где находится исполняемый файл?</h2></div><span className="quiet-count">PATH · {dev.paths?.length || 0} записей · {dev.brokenPaths || 0} проблем</span></div><div className="dev-command-form"><label className="module-search"><Command size={16}/><input value={dev.inspectInput || ''} onChange={event => send('inspectInput', { value: event.target.value })} placeholder="Например: python, dotnet, git"/></label><button className="action-primary" disabled={dev.isScanning || !dev.inspectInput} onClick={() => send('moduleAction', { command: 'inspectCommand' })}>Найти в PATH<ArrowRight size={16}/></button></div>
      {dev.inspectResult && <div className={`inspect-result ${dev.inspectResult.found ? 'inspect-found' : 'inspect-missing'}`}><span>{dev.inspectResult.found ? 'Найдено' : 'Не найдено'}</span><b>{dev.inspectResult.path}</b>{dev.inspectResult.version && <small>{dev.inspectResult.version}</small>}</div>}
      <div className="path-list">{dev.paths?.map((item, index) => <div className="path-row" key={`${item.scope}-${item.path}-${index}`}><span className={`path-state ${!item.exists ? 'path-missing' : item.duplicate ? 'path-duplicate' : ''}`}>{item.status}</span><small>{item.scope}</small><code>{item.path}</code></div>)}{!dev.paths?.length && <div className="empty-workspace">Записи PATH загрузятся после аудита окружения.</div>}</div>
      {dev.brokenPaths > 0 && <div className="dev-clean-action"><span>Найдено проблемных записей: <b>{dev.brokenPaths}</b></span><button className="action-secondary" disabled={dev.isScanning} onClick={() => send('moduleAction', { command: 'cleanBrokenPaths' })}><Trash2 size={16}/>Очистить PATH</button></div>}
    </section>
  </div>
}

function ProfilesModule({ data }) {
  const profiles = data.profiles || { presets: [], customProfiles: [], drift: { drifted: [], sessions: [] } }
  const drift = profiles.drift || { drifted: [], sessions: [] }
  const drifted = drift.drifted || []
  const sessions = drift.sessions || []
  const [profileName, setProfileName] = useState('')
  const [confirm, setConfirm] = useState(null)
  const busy = !!data.isGlobalBusy
  const confirmProfile = confirm
  return <div className="module-workspace profiles-workspace">
    <section className="panel profiles-intro">
      <div className="panel-kicker"><Layers3 size={16}/>Профили и защита</div>
      <h2>Готовые наборы настроек</h2>
      <p className="soft-note">Пресет применяет выбранный набор твиков одним действием с подтверждением. Настройки интерфейса и экспериментальные параметры в пресеты не входят.</p>
    </section>
    <div className="preset-grid">{profiles.presets?.map(preset => <article className="panel preset-card" key={preset.id}>
      <div className="preset-card-copy"><div className="panel-kicker">Пресет</div><h3>{preset.name}</h3><p>{preset.description}</p></div>
      <div className="preset-tags">{(preset.categories || []).map(category => <span key={category}>{category}</span>)}</div>
      <div className="preset-card-foot"><span className="quiet-count">{preset.tweakCount} твиков</span><button className="action-primary" disabled={busy} onClick={() => setConfirm({ kind: 'preset', id: preset.id, name: preset.name, description: preset.description, tweakCount: preset.tweakCount, categories: preset.categories || [], tweaks: preset.tweaks || [] })}>Применить<ArrowRight size={16}/></button></div>
    </article>)}</div>

    <section className="panel custom-profiles-panel">
      <div className="section-head"><div><div className="panel-kicker">Пользовательские профили</div><h2>Свои наборы твиков</h2><p className="soft-note">Сохраняет текущие включённые твики. Такой профиль можно применить одним действием позже.</p></div><span className="quiet-count">Включено твиков: {profiles.enabledCount || 0}</span></div>
      <div className="profile-save-row">
        <label className="module-search"><Layers3 size={16}/><input value={profileName} maxLength={60} placeholder="Название профиля" onChange={event => setProfileName(event.target.value)}/></label>
        <button className="action-primary" disabled={busy || !profileName.trim()} onClick={() => { const name = profileName; setProfileName(''); send('profileSaveCurrent', { name }) }}><Plus size={16}/>Сохранить текущие</button>
      </div>
      <div className="custom-profile-list">{profiles.customProfiles?.length ? profiles.customProfiles.map(profile => <article className="custom-profile-row" key={profile.id}>
        <div className="custom-profile-copy"><b>{profile.name}</b><small>{profile.tweakCount} твиков · создан {profile.createdAt}</small>{profile.tweakNames?.length ? <small className="custom-profile-names">{profile.tweakNames.slice(0, 6).join(', ')}{profile.tweakNames.length > 6 ? '…' : ''}</small> : null}</div>
        <div className="custom-profile-actions"><button className="action-secondary" disabled={busy} onClick={() => setConfirm({ kind: 'custom', id: profile.id, name: profile.name, tweakCount: profile.tweakCount, tweaks: profile.tweakNames || [] })}>Применить</button><button className="action-danger" disabled={busy} title="Удалить профиль" onClick={() => send('profileDelete', { id: profile.id })}><Trash2 size={16}/></button></div>
      </article>) : <div className="empty-inline">Пользовательские профили не сохранены.</div>}</div>
    </section>

    <section className="panel settings-transfer-panel">
      <div className="section-head"><div><div className="panel-kicker">Экспорт и импорт</div><h2>Перенос настроек</h2><p className="soft-note">Сохраняет список включённых твиков в JSON-файл и применяет его на другой установке HeroTweaker. Недоступные на редакции и неизвестные твики при импорте пропускаются.</p></div></div>
      <div className="module-actions"><button className="action-secondary" disabled={busy} onClick={() => send('settingsExport')}><Download size={16}/>Экспортировать настройки</button><button className="action-secondary" disabled={busy} onClick={() => send('settingsImport')}><PackageOpen size={16}/>Импортировать настройки</button></div>
    </section>

    <section className="panel settings-transfer-panel">
      <div className="section-head"><div><div className="panel-kicker">История и отчёты</div><h2>Экспорт журнала и дрейфа</h2><p className="soft-note">Сохраните журнал транзакций и историю проверок дрейфа в Markdown или JSON для анализа и хранения.</p></div></div>
      <div className="module-actions"><button className="action-secondary" disabled={busy} onClick={() => send('exportJournal')}><FileText size={16}/>Журнал транзакций</button><button className="action-secondary" disabled={busy} onClick={() => send('exportDrift')}><RefreshCw size={16}/>История дрейфа</button></div>
    </section>

    <section className="panel drift-panel">
      <div className="section-head"><div><div className="panel-kicker">Защита от сброса после обновлений</div><h2>Дрейф настроек</h2><p className="soft-note">Фоновая проверка раз в 5 минут следит, не сбросила ли Windows ранее включённые твики. При обнаружении нажми «Вернуть мои настройки».</p></div><div className="module-actions"><button className="action-secondary" disabled={busy || drift.isChecking} onClick={() => send('checkDrift')}><RefreshCw size={16}/>{drift.isChecking ? 'Проверяю…' : 'Проверить сейчас'}</button><button className="action-primary" disabled={busy || drift.isRestoring || !drifted.length} onClick={() => send('restoreDrift')}><RotateCcw size={16}/>{drift.isRestoring ? 'Восстанавливаю…' : 'Вернуть мои настройки'}</button></div></div>
      <div className="drift-summary"><span>{drift.lastCheck || 'Проверка ещё не выполнялась.'}</span><span>В защите: {drift.baselineCount || 0}</span><span className={drifted.length ? 'drift-alert' : 'drift-ok'}>{drifted.length ? `Сброшено: ${drifted.length}` : 'Сбросов не обнаружено'}</span></div>
      {drifted.length > 0 && <div className="drift-list">{drifted.map(item => <div className="drift-row" key={item.id}><b>{item.name}</b><small>{item.category}</small></div>)}</div>}
      <div className="drift-sessions"><div className="panel-kicker">История сессий</div>{sessions.length ? <div className="drift-session-list">{sessions.map(session => <div className="drift-session-row" key={session.id}><div className="drift-session-head"><time>{session.time}</time><b>{session.status}</b><span>найдено: {session.foundCount} · восстановлено: {session.restoredCount}</span></div>{session.tweakNames?.length ? <small>{session.tweakNames.join(', ')}</small> : null}</div>)}</div> : <div className="empty-inline">Сессий проверки ещё не было.</div>}</div>
    </section>

    {confirmProfile && <div className="repair-modal-backdrop" role="presentation" onMouseDown={event => { if (event.target === event.currentTarget) setConfirm(null) }}><section className="repair-modal" role="dialog" aria-modal="true">
      <div className="panel-kicker">{confirmProfile.kind === 'preset' ? 'Подтверждение пресета' : 'Подтверждение профиля'}</div>
      <h2>{confirmProfile.name}</h2>
      {confirmProfile.description && <p>{confirmProfile.description}</p>}
      <div className="preset-confirm-meta">Твиков: <b>{confirmProfile.tweakCount || 0}</b>{confirmProfile.categories?.length ? ` · разделы: ${confirmProfile.categories.join(', ')}` : ''}</div>
      {confirmProfile.tweaks?.length ? <div className="preset-confirm-list">{confirmProfile.tweaks.map((name, index) => <span key={`${name}-${index}`}>{name}</span>)}</div> : null}
      <div className="repair-modal-actions"><button className="action-secondary" onClick={() => setConfirm(null)}>Отмена</button><button className="action-primary" onClick={() => { const id = confirmProfile.id; setConfirm(null); send('profileApply', { id }) }}>Применить</button></div>
    </section></div>}
  </div>
}

function SettingsModule({ data }) {
  const settings = data.settings || { themes: [], history: [] }
  return <div className="module-workspace service-workspace settings-workspace">
    <section className="panel themes-panel"><div className="section-head"><div><div className="panel-kicker">Внешний вид</div><h2>Цветовой профиль</h2></div><span className="quiet-count">Сохраняется между сеансами</span></div><div className="theme-options">{settings.themes?.map(theme => <button key={theme.id} className={`theme-option ${settings.selectedThemeId === theme.id ? 'theme-selected' : ''}`} onClick={() => send('themeSelect', { id: theme.id })}><i style={{ background: theme.color }}/><span><b>{theme.name}</b><small>{theme.description}</small></span>{settings.selectedThemeId === theme.id && <span className="theme-check">Активен</span>}</button>)}</div></section>
    <section className="panel updates-panel"><div className="section-head"><div><div className="panel-kicker">Обновление программы</div><h2>Обновление HeroTweaker</h2></div><span className="version-chip">{data.version ? `v${data.version}` : '—'}</span></div><div className="update-status">{settings.updateStatus || 'Состояние обновлений пока не проверено.'}</div>{settings.isUpdateInstalling && <div className="progress-track"><i style={{ width: `${settings.updateProgress || 0}%` }}/></div>}<div className="module-actions"><button className="action-secondary" disabled={settings.isUpdateChecking || settings.isUpdateInstalling} onClick={() => send('moduleAction', { command: 'checkUpdates' })}><RefreshCw size={16}/>{settings.updateActionText || 'Проверить обновления'}</button>{settings.hasUpdateAvailable && <><button className="action-primary" disabled={!settings.canInstallUpdate} onClick={() => send('moduleAction', { command: 'installUpdate' })}><Download size={16}/>Скачать и установить</button><button className="action-secondary" disabled={settings.isUpdateInstalling} onClick={() => send('moduleAction', { command: 'skipUpdateVersion' })}>Пропустить версию</button><button className="action-secondary" onClick={() => send('moduleAction', { command: 'openRelease' })}>Открыть релиз</button></>}{settings.hasSkippedVersion && <button className="action-secondary" disabled={settings.isUpdateInstalling} onClick={() => send('moduleAction', { command: 'clearSkippedVersion' })}><RotateCcw size={16}/>Снять пропуск {settings.skippedVersion}</button>}</div>{settings.releaseNotes && <div className="update-changelog"><div className="panel-kicker">Changelog релиза</div><div className="update-changelog-body"><ChangelogDocument text={settings.releaseNotes}/></div></div>}
    <div className="release-history">
      <div className="release-history-head"><div><div className="panel-kicker">История релизов · последние 10 версий</div><p className="soft-note">{settings.releaseHistoryStatus || 'История релизов загрузится автоматически.'}</p></div><button className="action-secondary" disabled={settings.isReleaseHistoryLoading} onClick={() => send('moduleAction', { command: 'refreshReleaseHistory' })}><RefreshCw size={16}/>{settings.isReleaseHistoryLoading ? 'Загружаю…' : 'Обновить историю'}</button></div>
      {settings.releaseHistory?.length ? <div className="release-history-list">{settings.releaseHistory.map(item => <details className="release-history-item" key={item.tag}><summary><span className="release-history-tag">{item.tag}</span><span className="release-history-name">{item.name || item.tag}</span>{item.publishedAt && <time>{String(item.publishedAt).slice(0, 10)}</time>}</summary><div className="release-history-body"><ChangelogDocument text={item.notes || 'Описание релиза не заполнено.'}/></div></details>)}</div> : !settings.isReleaseHistoryLoading && <div className="empty-inline">История релизов пока недоступна.</div>}
    </div>
  </section>
    <section className="panel updates-panel previous-release-panel"><div className="section-head"><div><div className="panel-kicker">Канал «Предыдущая версия»</div><h2>Установка предыдущего релиза</h2></div></div><div className="update-status">{settings.previousVersionStatus || 'Предыдущая версия ещё не проверялась.'}</div><div className="module-actions"><button className="action-secondary" disabled={settings.isPreviousChecking || settings.isUpdateInstalling} onClick={() => send('moduleAction', { command: 'checkPreviousRelease' })}><RefreshCw size={16}/>{settings.isPreviousChecking ? 'Проверяю…' : 'Проверить предыдущую версию'}</button>{settings.canInstallPrevious && <button className="action-primary" disabled={!settings.canInstallPrevious} onClick={() => send('moduleAction', { command: 'installPreviousVersion' })}><Download size={16}/>Установить {settings.previousVersionTag}</button>}</div>{settings.previousVersionNotes && <div className="update-changelog"><div className="panel-kicker">Changelog {settings.previousVersionTag}</div><div className="update-changelog-body"><ChangelogDocument text={settings.previousVersionNotes}/></div></div>}</section>
    <section className="panel maintenance-panel">
      <div className="section-head"><div><div className="panel-kicker">Состояние и восстановление</div><h2>Обслуживание</h2></div><span className="quiet-count">DiskTree кэш · {settings.diskCacheEnabled ? 'включён' : 'отключён'} · {settings.diskCache || '—'}</span></div>
      <div className="cache-setting-row">
        <div><b>Кэширование DiskTree</b><small>Снимки структуры папок хранятся в AppData до 15 минут, чтобы повторно открывать их быстрее. Отключение прекращает чтение и запись кэша; сохранённые файлы можно удалить отдельно.</small></div>
        <label className="toggle-control" title="Кэш DiskTree"><input type="checkbox" aria-label="Кэширование DiskTree" checked={!!settings.diskCacheEnabled} onChange={event => send('diskCacheToggle', { enabled: event.target.checked })}/><i/></label>
      </div>
      <div className="maintenance-actions"><button className="action-secondary" onClick={() => send('moduleAction', { command: 'restorePoint' })}><ShieldCheck size={16}/>Создать точку восстановления</button><button className="action-secondary" onClick={() => send('moduleAction', { command: 'cleanDiskCache' })}><Trash2 size={16}/>Очистить кэш DiskTree</button></div>
    </section>
    <section className="panel audit-panel"><div className="section-head"><div><div className="panel-kicker">Журнал изменений</div><h2>Транзакции конфигурации</h2></div><span className="quiet-count">{settings.history?.length || 0} записей</span></div><div className="audit-history">{settings.history?.map(item => <article className="history-row" key={item.id}><div className={`history-state ${item.isRolledBack ? '' : item.isApplied ? 'history-applied' : ''}`}/><div><b>{item.name}</b><small>{item.time} · {item.category} · {item.details}</small></div>{item.isApplied && !item.isRolledBack && <button className="text-action" disabled={data.isGlobalBusy} onClick={() => send('moduleAction', { command: 'rollback', id: item.id })}>Откатить<ArrowRight size={16}/></button>}</article>)}{!settings.history?.length && <div className="empty-workspace">Здесь появятся применённые изменения и доступные операции отката.</div>}</div></section>
  </div>
}

function pluralizeRu(count, one, few, many) {
  const mod10 = count % 10
  const mod100 = count % 100
  if (mod10 === 1 && mod100 !== 11) return one
  if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return few
  return many
}

function RegistryModule({ data }) {
  const registry = data.registry || { findings: [], notes: [] }
  const findings = registry.findings || []
  const activeFindings = findings.filter(item => !item.isResolved && !item.isDeleted)
  const selectableCount = activeFindings.filter(item => item.autoFixAllowed).length
  const safeSelectableCount = activeFindings.filter(item => item.autoFixAllowed && String(item.risk || '').toLowerCase() === 'safe').length
  const groups = {}
  activeFindings.forEach(item => { const key = item.group || 'Прочие находки'; (groups[key] ||= []).push(item) })
  const riskClass = value => { const normalized = String(value || '').toLowerCase(); return normalized === 'safe' ? 'safe' : normalized === 'experimental' ? 'experimental' : 'advanced' }
  return <div className="module-workspace registry-workspace">
    <section className="panel module-toolbar registry-toolbar">
      <div><div className="panel-kicker">Диагностика реестра и журналов системы</div><h2>Реестр</h2><p className="soft-note">{registry.summary || 'Нажмите «Сканировать», чтобы проверить журналы Windows, отчёты WER и реестр.'}</p></div>
      <div className="module-actions">
        <button className="action-secondary" disabled={registry.isScanning || registry.isCleaning} onClick={() => send('registryScan')}><RefreshCw size={16}/>{registry.isScanning ? 'Сканирую…' : 'Сканировать'}</button>
        <button className="action-secondary" disabled={registry.isScanning || registry.isCleaning || selectableCount === 0} onClick={() => send('registrySelectAll')}><Check size={16}/>Выбрать все</button>
        <button className="action-secondary" disabled={registry.isScanning || registry.isCleaning || safeSelectableCount === 0} onClick={() => send('registrySelectSafe')}><ShieldCheck size={16}/>Выбрать безопасные</button>
        <button className="action-primary" disabled={registry.isScanning || registry.isCleaning || !registry.selectedCount} onClick={() => send('registryClean')}><Trash2 size={16}/>Очистить выбранное · {registry.selectedCount || 0}</button>
        {registry.lastBackupDirectory && <button className="action-secondary" disabled={registry.isScanning || registry.isCleaning} onClick={() => send('registryRestoreBackup')}><RotateCcw size={16}/>Восстановить копию</button>}
      </div>
    </section>
    {(registry.isScanning || registry.isCleaning) && <section className="panel cleanup-progress" role="status" aria-live="polite"><div className="cleanup-progress-head"><span className="loader-ring"/><b>{registry.operationText || 'Выполняется проверка…'}</b><span>{registry.isCleaning ? 'Не закрывайте окно' : 'Читаю журналы и реестр'}</span></div><div className="cleanup-progress-track" aria-hidden="true"><i/></div></section>}
    <section className="registry-summary-grid">
      <div className="panel registry-summary-card"><small>Активных находок</small><b>{activeFindings.length}</b><span>из {findings.length} записей</span></div>
      <div className="panel registry-summary-card"><small>Событий журнала System</small><b>{registry.eventsAnalyzed || 0}</b><span>за период {registry.days || 90} дней</span></div>
      <div className="panel registry-summary-card"><small>Отчётов WER о сбоях</small><b>{registry.werReportsAnalyzed || 0}</b><span>BSOD и критические ошибки</span></div>
      <div className="panel registry-summary-card"><small>Последняя проверка</small><b>{registry.scannedAt || '—'}</b><span>{registry.isScanning ? 'идёт сканирование' : 'готово'}</span></div>
    </section>
    {registry.notes?.length ? <section className="panel registry-notes">{registry.notes.map((note, index) => <p className="soft-note" key={index}>{note}</p>)}</section> : null}
    {activeFindings.length === 0 ? <section className="panel empty-workspace"><ShieldCheck size={18}/><div><b>Проблем реестра и связанных ошибок не найдено</b><p className="soft-note">Запустите сканирование ещё раз после перезагрузки или появления новых ошибок. Реестр не требует регулярной «чистки».</p></div></section> :
      Object.entries(groups).map(([group, items]) => <section className="panel registry-group" key={group}>
        <div className="section-head"><div><div className="panel-kicker">{group}</div><h2>{items.length} {pluralizeRu(items.length, 'находка', 'находки', 'находок')}</h2></div></div>
        <div className="registry-findings">{items.map(item => <article className={`registry-finding ${item.isSelected ? 'registry-finding-selected' : ''}`} key={item.id}>
          <div className="registry-finding-head">
            <label className="registry-check" title={item.autoFixAllowed ? 'Выбрать для очистки с резервной копией' : 'Только диагностика'}>{item.autoFixAllowed && !item.isResolved ? <input type="checkbox" checked={!!item.isSelected} onChange={event => send('registryTarget', { id: item.id, selected: event.target.checked })}/> : <span className="registry-info-dot"/>}</label>
            <div className="registry-finding-copy">
              <div className="tweak-title"><h3>{item.title}</h3><span className={`risk-tag risk-${riskClass(item.risk)}`}>{item.risk === 'Safe' ? 'Безопасно' : item.risk === 'Advanced' ? 'Требует внимания' : item.risk}</span><span className="quiet-count">{item.confidence}</span></div>
              <p>{item.description}</p>
              <small className="registry-path">{item.hive}{item.keyPath ? `\\${item.keyPath}` : ''}{item.valueName ? ` → ${item.valueName}` : ''}</small>
              {item.suggestedAction && <p className="soft-note">{item.suggestedAction}</p>}
            </div>
          </div>
          {item.evidence?.length ? <details className="registry-evidence"><summary>Доказательства ({item.evidence.length})</summary><ul>{item.evidence.map((evidence, index) => <li key={index}><b>{evidence.source}{evidence.eventId ? ` · ${evidence.eventId}` : ''}</b>{evidence.timestamp ? ` · ${evidence.timestamp}` : ''}<span>{evidence.summary}</span>{evidence.details && <small>{evidence.details}</small>}</li>)}</ul></details> : null}
        </article>)}</div>
      </section>)}
  </div>
}

function ModuleSurface({ active, data, openSection }) {
  const icon = navGroups.flatMap(g => g.items).find(i => i.id === active)?.icon || MonitorCog
  const Icon = icon
  return <section className="module-placeholder panel">
    <div className="module-glyph"><Icon size={20}/></div><div className="panel-kicker">Рабочая область</div><h2>{active}</h2><p>Этот раздел пока не подключён. Остальные системные модули остаются доступны из навигации.</p>
    <div className="module-status"><span className="status-dot"/>{data.status || 'Ожидание'}</div>
    <div className="module-actions"><button className="action-primary" onClick={() => openSection('Информация')}>К сводке<ArrowRight size={16}/></button></div>
  </section>
}

export default App;
