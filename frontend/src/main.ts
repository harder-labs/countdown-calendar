import { createApp } from 'vue'
import { createRouter, createWebHistory } from 'vue-router'
import App from './App.vue'
import CalendarView from './views/CalendarView.vue'
import DayView from './views/DayView.vue'
import SettingsView from './views/SettingsView.vue'
import './styles.css'

const router = createRouter({ history: createWebHistory(), routes: [
  { path: '/', component: CalendarView },
  { path: '/years/:year', component: CalendarView },
  { path: '/years/:year/days/:day', component: DayView },
  { path: '/settings', component: SettingsView },
  { path: '/:pathMatch(.*)*', redirect: '/' }
], scrollBehavior: () => ({ top: 0 }) })
createApp(App).use(router).mount('#app')
