import { createRouter, type RouterHistory } from 'vue-router'
import BrochureView from './views/BrochureView.vue'
import CalendarView from './views/CalendarView.vue'
import DayView from './views/DayView.vue'
import SettingsView from './views/SettingsView.vue'
import LoginView from './views/LoginView.vue'
import ConfirmView from './views/ConfirmView.vue'

export function createSiteRouter(history: RouterHistory, publicSite: boolean) {
  const router=createRouter({ history, routes: [
    { path: '/', component: publicSite ? BrochureView : CalendarView },
    { path: '/demo', component: CalendarView },
    ...(['setup', 'ai-setup', 'create-calendar', 'content-types'] as const).map(guide => ({ path: '/' + guide, component: () => import('./views/GuideView.vue'), props: { guide } })),
    { path: '/years/:year', component: CalendarView },
    { path: '/years/:year/days/:day', component: DayView },
    { path: '/settings', component: SettingsView },
    { path: '/login', component: LoginView },
    { path: '/admin/login', component: LoginView, props: { admin: true } },
    { path: '/auth/confirm', component: ConfirmView },
    { path: '/admin', component: () => import('./views/AdminView.vue') },
    { path: '/:pathMatch(.*)*', redirect: '/' }
  ], scrollBehavior: () => ({ top: 0 }) })
  if(publicSite) router.beforeEach(to => /^\/(?:admin(?:\/login)?|login|auth\/confirm)\/?$/.test(to.path) ? '/demo' : true)
  return router
}
