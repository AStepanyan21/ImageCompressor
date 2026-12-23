import type { Language } from '../i18n/translations'
import type { TranslateFn } from '../i18n/I18nContext'

const UNITS = ['units.b', 'units.kb', 'units.mb', 'units.gb'] as const

export function formatBytes(bytes: number, language: Language, t: TranslateFn): string {
  let value = Math.max(0, bytes)
  let unit = 0
  while (value >= 1024 && unit < UNITS.length - 1) {
    value /= 1024
    unit++
  }
  const number = new Intl.NumberFormat(language, { maximumFractionDigits: unit === 0 ? 0 : 1 }).format(value)
  return `${number} ${t(UNITS[unit])}`
}

/** Share of bytes saved, from 0 to 1. Returns null when sizes are unknown. */
export function savingsRatio(originalSize: number, compressedSize: number): number | null {
  if (originalSize <= 0) return null
  return Math.max(0, 1 - compressedSize / originalSize)
}

export function formatPercent(ratio: number, language: Language): string {
  return new Intl.NumberFormat(language, { style: 'percent', maximumFractionDigits: 0 }).format(ratio)
}

export function formatDate(iso: string, language: Language): string {
  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) return ''
  return new Intl.DateTimeFormat(language, { dateStyle: 'medium', timeStyle: 'short' }).format(date)
}

/** "1:02:03", or "2:03" under an hour. */
export function formatDuration(seconds: number): string {
  const total = Math.round(seconds)
  const pad = (value: number) => String(value).padStart(2, '0')
  const [hours, minutes, rest] = [Math.floor(total / 3600), Math.floor(total / 60) % 60, total % 60]
  return hours > 0 ? `${hours}:${pad(minutes)}:${pad(rest)}` : `${minutes}:${pad(rest)}`
}

const FORMAT_LABELS: Record<string, string> = { 'svg+xml': 'SVG', 'x-icon': 'ICO', 'vnd.microsoft.icon': 'ICO' }

/** Short format name for a MIME type: "image/webp" → "WEBP". */
export function formatLabel(contentType: string | null | undefined): string {
  const subtype = contentType?.split('/')[1]?.toLowerCase()
  if (!subtype) return ''
  return FORMAT_LABELS[subtype] ?? subtype.toUpperCase()
}

/** Formats most browsers cannot display (Safari can show TIFF, Chromium and Firefox cannot). */
const NON_PREVIEWABLE = new Set(['image/tiff', 'image/heic', 'image/heif'])

/** Whether an image of this MIME type can be shown in an <img>. */
export function canPreview(contentType: string | null | undefined): boolean {
  return !!contentType && !NON_PREVIEWABLE.has(contentType.toLowerCase())
}
