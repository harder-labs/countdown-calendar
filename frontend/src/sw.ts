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
  allowlist: [/^\/(?:\?.*)?$/, /^\/years\/\d{4}(?:\/days\/\d{1,2})?(?:\?.*)?$/, /^\/(?:settings|login|auth\/confirm|admin(?:\/login)?)(?:\?.*)?$/]
}))
