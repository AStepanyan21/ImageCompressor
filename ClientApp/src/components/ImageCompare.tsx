import { useEffect, useRef, useState, type KeyboardEvent, type MouseEvent, type PointerEvent } from 'react'
import { useI18n } from '../i18n/I18nContext'
import { formatPercent } from '../utils/format'

interface ImageCompareProps {
  beforeSrc: string
  afterSrc: string
  beforeLabel: string
  afterLabel: string
  /** Initial divider position in percent (0 = all "after", 100 = all "before"). */
  initialPosition?: number
}

const KEYBOARD_STEP = 5
const MAX_SCALE = 8
const ZOOM_STEP = 1.5
const DOUBLE_CLICK_SCALE = 2
/** Caps one wheel event: a mouse wheel notch reports a far bigger delta than a trackpad pinch. */
const MAX_WHEEL_DELTA = 30

const clamp = (value: number, min = 0, max = 100) => Math.min(max, Math.max(min, value))

interface Point {
  x: number
  y: number
}

/** Zoom level and image offset; the offset is in percent of the widget size, like all points here. */
interface View extends Point {
  scale: number
}

const INITIAL_VIEW: View = { scale: 1, x: 0, y: 0 }

/** Limits the zoom and keeps the image covering the whole widget. */
function clampView({ scale: rawScale, x, y }: View): View {
  const scale = clamp(rawScale, 1, MAX_SCALE)
  const minOffset = 100 * (1 - scale)
  return { scale, x: clamp(x, minOffset, 0), y: clamp(y, minOffset, 0) }
}

/** Changes the zoom so that the image point under `at` stays in place. */
function zoomAt(view: View, rawScale: number, at: Point): View {
  const scale = clamp(rawScale, 1, MAX_SCALE)
  const ratio = scale / view.scale
  return clampView({ scale, x: at.x - (at.x - view.x) * ratio, y: at.y - (at.y - view.y) * ratio })
}

const panBy = (view: View, dx: number, dy: number) => clampView({ ...view, x: view.x + dx, y: view.y + dy })

const CENTER: Point = { x: 50, y: 50 }

type Gesture = 'divider' | 'pan' | 'pinch'

/**
 * Before/after comparison slider: the "before" image is shown left of the divider,
 * the "after" image right of it. The divider can be dragged with mouse/touch or moved with the keyboard.
 * Both images zoom and move together; the divider stays where it is on the screen.
 */
export function ImageCompare({ beforeSrc, afterSrc, beforeLabel, afterLabel, initialPosition = 50 }: ImageCompareProps) {
  const { t, language } = useI18n()
  const containerRef = useRef<HTMLDivElement>(null)
  const handleRef = useRef<HTMLDivElement>(null)
  /** Pressed pointers (client coordinates): two of them make a pinch. */
  const pointersRef = useRef(new Map<number, Point>())
  const [position, setPosition] = useState(clamp(initialPosition))
  const [view, setView] = useState(INITIAL_VIEW)
  const [gesture, setGesture] = useState<Gesture | null>(null)
  const isZoomed = view.scale > 1

  /** Client coordinates → percent of the widget; null when it has no size. */
  const toPercent = (clientX: number, clientY: number): Point | null => {
    const rect = containerRef.current?.getBoundingClientRect()
    if (!rect || rect.width === 0 || rect.height === 0) return null
    return { x: ((clientX - rect.left) / rect.width) * 100, y: ((clientY - rect.top) / rect.height) * 100 }
  }

  // React registers wheel listeners as passive, so preventing the page zoom needs a native one.
  useEffect(() => {
    const container = containerRef.current
    if (!container) return
    const handleWheel = (e: WheelEvent) => {
      // Trackpad pinches arrive as Ctrl + wheel too; a plain wheel keeps scrolling the page.
      if (!e.ctrlKey && !e.metaKey) return
      e.preventDefault()
      const at = toPercent(e.clientX, e.clientY)
      const factor = Math.exp(-clamp(e.deltaY, -MAX_WHEEL_DELTA, MAX_WHEEL_DELTA) / 100)
      if (at) setView((prev) => zoomAt(prev, prev.scale * factor, at))
    }
    container.addEventListener('wheel', handleWheel, { passive: false })
    return () => container.removeEventListener('wheel', handleWheel)
  }, [])

  const moveDivider = (e: PointerEvent) => {
    const point = toPercent(e.clientX, e.clientY)
    if (point) setPosition(clamp(point.x))
  }

  const handlePointerDown = (e: PointerEvent<HTMLDivElement>) => {
    if (e.button !== 0) return
    // Keep receiving moves even when the pointer leaves the image while dragging.
    e.currentTarget.setPointerCapture?.(e.pointerId)
    const pointers = pointersRef.current
    pointers.set(e.pointerId, { x: e.clientX, y: e.clientY })

    if (pointers.size > 1) {
      setGesture('pinch')
    } else if (isZoomed && !handleRef.current?.contains(e.target as Node)) {
      setGesture('pan')
    } else {
      setGesture('divider')
      moveDivider(e)
    }
  }

  const handlePointerMove = (e: PointerEvent<HTMLDivElement>) => {
    const pointers = pointersRef.current
    const previous = pointers.get(e.pointerId)
    if (!previous) return
    const current = { x: e.clientX, y: e.clientY }
    pointers.set(e.pointerId, current)

    if (gesture === 'divider') {
      moveDivider(e)
    } else if (gesture === 'pan') {
      const from = toPercent(previous.x, previous.y)
      const to = toPercent(current.x, current.y)
      if (from && to) setView((prev) => panBy(prev, to.x - from.x, to.y - from.y))
    } else if (gesture === 'pinch') {
      const other = [...pointers].find(([id]) => id !== e.pointerId)?.[1]
      if (!other) return
      const distance = (p: Point) => Math.hypot(p.x - other.x, p.y - other.y)
      const from = toPercent((previous.x + other.x) / 2, (previous.y + other.y) / 2)
      const to = toPercent((current.x + other.x) / 2, (current.y + other.y) / 2)
      if (!from || !to || distance(previous) === 0) return
      const factor = distance(current) / distance(previous)
      setView((prev) => panBy(zoomAt(prev, prev.scale * factor, from), to.x - from.x, to.y - from.y))
    }
  }

  const handlePointerEnd = (e: PointerEvent<HTMLDivElement>) => {
    pointersRef.current.delete(e.pointerId)
    // After a pinch the remaining finger does nothing until it is lifted too.
    setGesture(null)
  }

  const handleDoubleClick = (e: MouseEvent) => {
    const at = toPercent(e.clientX, e.clientY)
    if (at) setView(isZoomed ? INITIAL_VIEW : zoomAt(view, DOUBLE_CLICK_SCALE, at))
  }

  const zoomBy = (factor: number) => setView((prev) => zoomAt(prev, prev.scale * factor, CENTER))
  const resetZoom = () => setView(INITIAL_VIEW)

  const handleKeyDown = (e: KeyboardEvent) => {
    // Leave browser shortcuts such as Ctrl + "+" alone.
    if (e.ctrlKey || e.metaKey || e.altKey) return

    const pan: Record<string, [number, number]> = {
      ArrowLeft: [KEYBOARD_STEP, 0],
      ArrowRight: [-KEYBOARD_STEP, 0],
      ArrowUp: [0, KEYBOARD_STEP],
      ArrowDown: [0, -KEYBOARD_STEP],
    }
    const next: Record<string, number> = {
      ArrowLeft: position - KEYBOARD_STEP,
      ArrowDown: position - KEYBOARD_STEP,
      ArrowRight: position + KEYBOARD_STEP,
      ArrowUp: position + KEYBOARD_STEP,
      Home: 0,
      End: 100,
    }
    const zoom: Record<string, () => void> = {
      '+': () => zoomBy(ZOOM_STEP),
      '=': () => zoomBy(ZOOM_STEP),
      '-': () => zoomBy(1 / ZOOM_STEP),
      '0': resetZoom,
    }

    if (e.shiftKey && isZoomed && e.key in pan) {
      const [dx, dy] = pan[e.key]
      setView((prev) => panBy(prev, dx, dy))
    } else if (e.key in next) {
      setPosition(clamp(next[e.key]))
    } else if (e.key in zoom) {
      zoom[e.key]()
    } else {
      return
    }
    e.preventDefault()
  }

  const transform = isZoomed ? `translate(${view.x}%, ${view.y}%) scale(${view.scale})` : undefined
  // The clip is applied before the transform, so the divider position is converted to image coordinates.
  const clipRight = 100 - clamp((position - view.x) / view.scale)

  return (
    <div className="image-compare-widget">
      <div
        ref={containerRef}
        className={`image-compare${isZoomed ? ' zoomed' : ''}${gesture ? ' dragging' : ''}`}
        onPointerDown={handlePointerDown}
        onPointerMove={handlePointerMove}
        onPointerUp={handlePointerEnd}
        onPointerCancel={handlePointerEnd}
        onDoubleClick={handleDoubleClick}
        data-testid="image-compare"
      >
        {/* The "after" image defines the box size; "before" is laid exactly on top of it. */}
        <img src={afterSrc} alt={afterLabel} className="image-compare-img" style={{ transform }} draggable={false} />
        <img
          src={beforeSrc}
          alt={beforeLabel}
          className="image-compare-img image-compare-before"
          style={{ clipPath: `inset(0 ${clipRight}% 0 0)`, transform }}
          draggable={false}
        />

        <span className="image-compare-label image-compare-label-before" aria-hidden="true">{beforeLabel}</span>
        <span className="image-compare-label image-compare-label-after" aria-hidden="true">{afterLabel}</span>

        <div
          ref={handleRef}
          className="image-compare-handle"
          style={{ left: `${position}%` }}
          role="slider"
          tabIndex={0}
          aria-label={t('compare.label')}
          aria-valuemin={0}
          aria-valuemax={100}
          aria-valuenow={Math.round(position)}
          aria-valuetext={t('compare.valueText', { percent: Math.round(position) })}
          onKeyDown={handleKeyDown}
        >
          <span className="image-compare-knob" aria-hidden="true">‹ ›</span>
        </div>
      </div>

      <div className="image-compare-zoom" role="group" aria-label={t('compare.zoom')}>
        <button
          type="button"
          className="btn-secondary btn-small"
          onClick={() => zoomBy(1 / ZOOM_STEP)}
          disabled={!isZoomed}
          aria-label={t('compare.zoomOut')}
        >
          −
        </button>
        <button
          type="button"
          className="btn-secondary btn-small image-compare-zoom-level"
          onClick={resetZoom}
          disabled={!isZoomed}
          title={t('compare.zoomReset')}
        >
          {formatPercent(view.scale, language)}
          <span className="visually-hidden"> {t('compare.zoomReset')}</span>
        </button>
        <button
          type="button"
          className="btn-secondary btn-small"
          onClick={() => zoomBy(ZOOM_STEP)}
          disabled={view.scale >= MAX_SCALE}
          aria-label={t('compare.zoomIn')}
        >
          +
        </button>
      </div>
      <p className="hint">{t(isZoomed ? 'compare.panHint' : 'compare.zoomHint')}</p>
    </div>
  )
}
