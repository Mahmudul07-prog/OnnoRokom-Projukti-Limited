/** All money is whole taka. All dates and times are shown in Bangladesh time (Asia/Dhaka) whatever the PC's timezone. */
export const DHAKA_TZ = 'Asia/Dhaka'

export const formatTaka = (n: number): string => `৳${Math.round(n).toLocaleString('en-IN')}`
export const formatNumber = (n: number): string => Math.round(n).toLocaleString('en-IN')

const dateTimeFmt = new Intl.DateTimeFormat('en-GB', {
  timeZone: DHAKA_TZ, day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: true,
})
const dateFmt = new Intl.DateTimeFormat('en-GB', { timeZone: DHAKA_TZ, day: '2-digit', month: 'short', year: 'numeric' })
const timeFmt = new Intl.DateTimeFormat('en-GB', { timeZone: DHAKA_TZ, hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: true })

export const formatDateTime = (iso: string): string => dateTimeFmt.format(new Date(iso)).replace(',', '').replace(/\b(am|pm)\b/i, (m) => m.toUpperCase())
export const formatDate = (iso: string): string => dateFmt.format(new Date(iso))
export const formatTime = (iso: string): string => timeFmt.format(new Date(iso)).replace(/\b(am|pm)\b/i, (m) => m.toUpperCase())

function dhakaParts(date: Date): Record<string, string> {
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone: DHAKA_TZ, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
  }).formatToParts(date)
  return Object.fromEntries(parts.map((p) => [p.type, p.value]))
}

/** Today's calendar date in Bangladesh as YYYY-MM-DD. */
export function todayInDhaka(now: Date = new Date()): string {
  const p = dhakaParts(now)
  return `${p.year}-${p.month}-${p.day}`
}

/** "Now" in Bangladesh formatted for a datetime-local input (YYYY-MM-DDTHH:mm). */
export function nowInDhakaInput(now: Date = new Date()): string {
  const p = dhakaParts(now)
  return `${p.year}-${p.month}-${p.day}T${p.hour}:${p.minute}`
}

/** A value typed into a datetime-local input is Bangladesh time; attach the +06:00 offset so the server reads it unambiguously. */
export function dhakaInputToIso(value: string): string {
  const withSeconds = value.length === 16 ? `${value}:00` : value
  return `${withSeconds}+06:00`
}

export function dhakaInputToDate(value: string): Date {
  return new Date(dhakaInputToIso(value))
}

export function shiftDate(date: string, days: number): string {
  const d = new Date(`${date}T00:00:00Z`)
  d.setUTCDate(d.getUTCDate() + days)
  return d.toISOString().slice(0, 10)
}
