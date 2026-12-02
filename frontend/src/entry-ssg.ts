import { createSSRApp } from 'vue'
import { renderToString } from 'vue/server-renderer'
import { createMemoryHistory } from 'vue-router'
import App from './App.vue'
import { createSiteRouter } from './router'
export { publicPages, publicSiteOrigin } from './public-pages'

// Called by the build script, not by the running web server.
export async function renderPage(path: string) {
  const router = createSiteRouter(createMemoryHistory(), true)
  const app = createSSRApp(App).use(router)
  await router.push(path)
  await router.isReady()
  return renderToString(app)
}
