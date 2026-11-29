const inr = new Intl.NumberFormat('en-IN', {
  style: 'currency',
  currency: 'INR',
  maximumFractionDigits: 0,
})

const inrPrecise = new Intl.NumberFormat('en-IN', {
  style: 'currency',
  currency: 'INR',
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
})

const dateFormat = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  timeZone: 'UTC',
})

const dateTimeFormat = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
  timeZone: 'UTC',
})

const numberFormat = new Intl.NumberFormat('en-IN')

export const DASH = '—'

/** INR with Indian digit grouping; null and NaN render as a dash. */
export function money(value: number | null | undefined, precise = false): string {
  if (value === null || value === undefined || Number.isNaN(value)) return DASH
  return (precise ? inrPrecise : inr).format(value)
}

export function ratio(value: number | null | undefined): string {
  if (value === null || value === undefined || Number.isNaN(value)) return DASH
  return `${value.toFixed(2)}×`
}

/** The API returns fractions (0.0512), the UI shows percentages. */
export function percent(value: number | null | undefined, digits = 2): string {
  if (value === null || value === undefined || Number.isNaN(value)) return DASH
  return `${(value * 100).toFixed(digits)}%`
}

export function change(value: number | null | undefined): string {
  if (value === null || value === undefined || Number.isNaN(value)) return DASH
  const sign = value > 0 ? '+' : ''
  return `${sign}${value.toFixed(1)}%`
}

export function changeTone(value: number | null | undefined): 'up' | 'down' | 'flat' {
  if (value === null || value === undefined || Number.isNaN(value) || value === 0) return 'flat'
  return value > 0 ? 'up' : 'down'
}

export function count(value: number | null | undefined): string {
  if (value === null || value === undefined || Number.isNaN(value)) return DASH
  return numberFormat.format(value)
}

export function date(value: string | null | undefined): string {
  if (!value) return DASH
  const parsed = new Date(`${value}T00:00:00Z`)
  return Number.isNaN(parsed.getTime()) ? DASH : dateFormat.format(parsed)
}

export function dateTime(value: string | null | undefined): string {
  if (!value) return DASH
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime()) ? DASH : `${dateTimeFormat.format(parsed)} UTC`
}

export function todayUtc(): string {
  return new Date().toISOString().slice(0, 10)
}

export function daysAgoUtc(days: number): string {
  const value = new Date()
  value.setUTCDate(value.getUTCDate() - days)
  return value.toISOString().slice(0, 10)
}

export function titleCase(value: string): string {
  return value.replace(/(^|[\s-])([a-z])/g, (_, prefix: string, letter: string) =>
    `${prefix}${letter.toUpperCase()}`,
  )
}
