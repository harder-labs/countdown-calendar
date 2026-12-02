// A gift value can be an ordinary code or a claim URL. Only explicit web
// URLs become navigable; never turn arbitrary text or other schemes into links.
export function giftClaimUrl(code?: string): string | undefined {
  const value = code?.trim()
  if (!value || !/^https?:\/\/[^/?#]/i.test(value) || /[\s\x00-\x1f\x7f\\]/.test(value)) return
  try {
    const url = new URL(value)
    if ((url.protocol === 'https:' || url.protocol === 'http:') && url.hostname && !url.username && !url.password)
      return value
  } catch {
    // A malformed URL is still a copyable code.
  }
}
