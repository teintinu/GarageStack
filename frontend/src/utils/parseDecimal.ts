/**
 * A number typed by hand, accepting the comma and the dot as the decimal mark.
 * Tariff fields are small amounts, so a separator with both present is treated as the last one
 * (a thousands mark in the other position is removed). Anything not a number falls back.
 */
export function parseDecimalText(text: string, fallback = 0): number {
  let normalized = text.trim().replace(/\s/g, '')
  if (!normalized) return fallback
  const comma = normalized.lastIndexOf(',')
  const dot = normalized.lastIndexOf('.')
  if (comma >= 0 && dot >= 0) {
    if (comma > dot) normalized = normalized.replace(/\./g, '').replace(',', '.')
    else normalized = normalized.replace(/,/g, '')
  } else {
    normalized = normalized.replace(',', '.')
  }
  const value = Number(normalized)
  return Number.isFinite(value) ? value : fallback
}
