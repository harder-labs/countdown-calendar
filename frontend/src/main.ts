import { createApp, createSSRApp, nextTick, ref } from 'vue'
import { createWebHistory } from 'vue-router'
import { registerSW } from 'virtual:pwa-register'
import App from './App.vue'
import { createSiteRouter } from './router'
import { publicPage, publicSiteOrigin } from './public-pages'
import './styles.css'

function updateMetadata(path: string) {
  const page = publicPage(path)
  document.title = page?.title ?? 'DayDropCal'
  document.querySelector('meta[name="robots"]')?.setAttribute('content', page ? 'index, follow' : 'noindex, follow')
  document.querySelector('meta[name="description"]')?.setAttribute('content', page?.description ?? 'A little joy behind every door. A free, open-source countdown calendar.')
  // Mark metadata added by our build so it can be updated on SPA navigation.
  document.querySelectorAll('[data-public-meta]').forEach(element => element.remove())
  if (!page) return
  const canonical = document.createElement('link')
  canonical.rel = 'canonical'
  canonical.href = publicSiteOrigin + (path.replace(/\/$/, '') || '/')
  canonical.setAttribute('data-public-meta', '')
  document.head.append(canonical)
  for (const [property, content] of Object.entries({
    'og:title': page.title, 'og:description': page.description, 'og:type': 'website',
    'og:site_name': 'DayDropCal', 'og:url': canonical.href, 'og:image': publicSiteOrigin + '/icon-512.png'
  })) {
    const meta = document.createElement('meta')
    meta.setAttribute('property', property); meta.content = content; meta.setAttribute('data-public-meta', '')
    document.head.append(meta)
  }
}

async function start() {
  const root = document.getElementById('app')!
  const prerendered = root.hasAttribute('data-prerendered')
  const publicSite = root.hasAttribute('data-public-site') || location.pathname === '/demo'
  const router = createSiteRouter(createWebHistory(), publicSite)
  const app = (prerendered ? createSSRApp(App) : createApp(App)).use(router)
  const updateAvailable = ref(false)
  let updateSW: ReturnType<typeof registerSW> | undefined
  app.provide('updateAvailable', updateAvailable)
  app.provide('updateSW', () => { void updateSW?.(true) })
  router.afterEach((to, from) => {
    if (publicSite) updateMetadata(to.path)
    if (!publicSite || !publicPage(to.path)) {
      const titles:Record<string,string> = { '/demo':'Live demo', '/settings':'Settings', '/admin':'Calendar studio', '/admin/login':'Administrator sign in', '/login':'Sign in', '/auth/confirm':'Confirm sign in' }
      const label = to.params.day ? 'December ' + to.params.day : titles[to.path] ?? (to.params.year || to.path==='/' ? 'Your calendar' : '')
      document.title = label ? label + ' — DayDropCal' : 'DayDropCal'
    }
    if (from.matched.length && from.path !== to.path) void nextTick(() => document.getElementById('main')?.focus({preventScroll:true}))
  })
  await router.isReady()
  app.mount(root)
  if (prerendered) root.setAttribute('data-hydrated', '')
  // Browser-only: never run service worker registration during prerendering.
  // Register after hydration to keep the first DOM render identical.
  if (import.meta.env.PROD) updateSW = registerSW({
    immediate: true,
    onNeedRefresh() { updateAvailable.value = true }
  })
}
void start()
