// Tab-local recovery only. Never place private draft content in a service worker
// cache or persistent localStorage. Explicit administrator sign-out clears it.
const prefix = 'daydropcal:admin:'
export function readAdminSession<T>(key: string): T | undefined {
  try { const value = sessionStorage.getItem(prefix + key); return value ? JSON.parse(value) as T : undefined }
  catch { return undefined }
}
export function writeAdminSession(key: string, value: unknown): boolean {
  try { sessionStorage.setItem(prefix + key, JSON.stringify(value)); return true }
  catch { return false }
}
export function removeAdminSession(key: string) {
  try { sessionStorage.removeItem(prefix + key) } catch { /* Storage may be unavailable. */ }
}
export function clearAdminSession() {
  try {
    for (let i = sessionStorage.length - 1; i >= 0; i--) {
      const key = sessionStorage.key(i)
      if (key?.startsWith(prefix)) sessionStorage.removeItem(key)
    }
  } catch { /* Storage may be unavailable. */ }
}

// Preserve legacy owner recovery on the first upgrade, but never restore
// another administrator's tab-local edits after an account switch.
export function bindAdminSession(accountId:string, isOwner:boolean) {
  const previous=readAdminSession<string>('account')
  if (previous ? previous!==accountId : !isOwner) clearAdminSession()
  writeAdminSession('account',accountId)
}
