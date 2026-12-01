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
precacheAndRoute(self.__WB_MANIFEST)
// Cache only public app-shell assets; no API responses or private media.
registerRoute(new NavigationRoute(createHandlerBoundToURL('/index.html'), {
  allowlist: [/^\/(?:\?.*)?$/, /^\/years\/\d{4}(?:\/days\/\d{1,2})?(?:\?.*)?$/, /^\/(?:demo|setup|create-calendar|content-types|settings|login|auth\/confirm|admin(?:\/login)?)(?:\?.*)?$/]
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
