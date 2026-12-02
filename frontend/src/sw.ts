/// <reference lib="webworker" />
import { clientsClaim } from 'workbox-core'
import { cleanupOutdatedCaches, createHandlerBoundToURL, precacheAndRoute } from 'workbox-precaching'
import { NavigationRoute, registerRoute } from 'workbox-routing'

declare const self: ServiceWorkerGlobalScope & { __WB_MANIFEST: Array<{ url: string; revision: string | null }> }
// Do not interrupt an open calendar when a new version is installed.
self.addEventListener('message', event => {
  if (event.data?.type === 'SKIP_WAITING') void self.skipWaiting()
})
clientsClaim()
cleanupOutdatedCaches()
precacheAndRoute(self.__WB_MANIFEST, { directoryIndex: '', cleanURLs: false })
// Cache only public app-shell assets; no API responses or private media.
const appShell = createHandlerBoundToURL('/index.html')
// The root can be a static public home page or a private calendar. Prefer the
// network response; use the app shell only if offline. Never replace public
// informational routes with the empty shell after a service worker activates.
registerRoute(new NavigationRoute(async options => {
  try { return await fetch(options.request) }
  catch { return await appShell(options) }
}, { allowlist: [/^\/(?:\?.*)?$/, /^\/(?:login|auth\/confirm|admin(?:\/login)?)(?:\?.*)?$/] }))
registerRoute(new NavigationRoute(appShell, {
  allowlist: [/^\/years\/\d{4}(?:\/days\/\d{1,2})?(?:\?.*)?$/, /^\/(?:demo|settings)(?:\?.*)?$/]
}))

self.addEventListener('push', event => {
  const payload = event.data?.json() ?? {}
  event.waitUntil(self.registration.showNotification('DayDropCal', {
    body: typeof payload.body === 'string' ? payload.body : 'A new door is waiting.',
    tag: typeof payload.tag === 'string' ? payload.tag : 'countdown',
    data: { url: typeof payload.url === 'string' && /^\/years\/\d{4}(?:\/days\/\d{1,2})?$/.test(payload.url) ? payload.url : '/' }
  }))
})
self.addEventListener('notificationclick', event => {
  event.notification.close()
  const target = new URL(event.notification.data?.url || '/', self.location.origin)
  if (target.origin !== self.location.origin) return
  event.waitUntil(self.clients.openWindow(target.href))
})
