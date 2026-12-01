import { createApp } from 'vue'
import { createRouter, createWebHistory } from 'vue-router'
import App from './App.vue'
import CalendarView from './views/CalendarView.vue'
import DayView from './views/DayView.vue'
import SettingsView from './views/SettingsView.vue'
import LoginView from './views/LoginView.vue'
import ConfirmView from './views/ConfirmView.vue'
import './styles.css'

const router = createRouter({ history: createWebHistory(), routes: [
  { path: '/', component: CalendarView },
  { path: '/demo', component: CalendarView },
  ...(['setup', 'create-calendar', 'content-types'] as const).map(guide => ({ path: '/' + guide, component: () => import('./views/GuideView.vue'), props: { guide } })),
  { path: '/years/:year', component: CalendarView },
  { path: '/years/:year/days/:day', component: DayView },
  { path: '/settings', component: SettingsView },
  { path: '/login', component: LoginView },
  { path: '/admin/login', component: LoginView, props: { admin: true } },
  { path: '/auth/confirm', component: ConfirmView },
  { path: '/admin', component: () => import('./views/AdminView.vue') },
  { path: '/:pathMatch(.*)*', redirect: '/' }
], scrollBehavior: () => ({ top: 0 }) })
createApp(App).use(router).mount('#app')
