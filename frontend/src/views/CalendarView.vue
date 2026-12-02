<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ApiError, request, errorMessage, defaultCalendarHero, type Calendar, type Profile } from '../api'
import BrochureView from './BrochureView.vue'
const route = useRoute(); const router = useRouter()
const calendar = ref<Calendar>(); const profile = ref<Profile>(); const error = ref(''); const loading = ref(false)
const hero = computed(() => profile.value?.calendarHero ?? defaultCalendarHero)
const count = computed(() => calendar.value?.items.filter(i => i.state === 'opened').length ?? 0)
const today = computed(() => {
  const c=calendar.value
  return c?.localDate.startsWith(`${c.year}-12-`) ? Number(c.localDate.slice(-2)) : 0
})
async function load() {
  if (loading.value) return
  loading.value = true; error.value = ''
  try {
    profile.value = await request<Profile>('/me')
    if (route.path !== '/' || profile.value.mode !== 'demo')
      calendar.value = await request<Calendar>(`/years/${route.params.year ?? profile.value.year}/calendar`)
  }
  catch (e) { if (e instanceof ApiError && e.status === 401) await router.replace({ path: '/login', query: { returnPath: route.path } }); else error.value = errorMessage(e) } finally { loading.value = false }
}
function resume() { if (document.visibilityState === 'visible') void load() }
onMounted(() => { void load(); document.addEventListener('visibilitychange', resume) })
onUnmounted(() => document.removeEventListener('visibilitychange', resume))
</script>
<template>
  <BrochureView v-if="route.path === '/' && profile?.mode === 'demo'" />
  <template v-else>
  <div class="hero">
    <div class="ornament" aria-hidden="true">✳</div>
    <p v-if="hero.tagline" class="eyebrow">{{hero.tagline}}</p>
    <h1>{{hero.title}}<template v-if="hero.accent"><br/><em>{{hero.accent}}</em></template></h1>
    <p v-if="hero.description" class="welcome-message">{{hero.description}}</p>
  </div>
  <div v-if="loading" class="notice" role="status">Preparing your calendar…</div>
  <div v-else-if="error" class="notice" role="alert">{{ error }} <button class="primary" @click="load">Try again</button></div>
  <template v-else-if="calendar && profile">
    <section class="progress-panel" aria-label="Calendar progress">
      <div><p class="eyebrow">December {{ calendar.year }}</p><h2>Welcome, {{ profile.displayName }}!</h2><p class="muted">{{ count }} of 24 doors opened</p></div>
      <div class="progress-ring" :style="{'--progress': `${count / 24 * 100}%`}" aria-hidden="true"><span>{{ count }}<small>/24</small></span></div>
      <progress class="sr-only" aria-label="Doors opened" :value="count" max="24">{{ count }} of 24</progress>
    </section>
    <div v-if="profile.mode === 'demo'" class="demo-banner"><span class="demo-dot"></span><span><strong>Public demo</strong> · It’s December {{ today }} in this fictional calendar. Explore the first {{ today }} doors! <RouterLink to="/create-calendar">Make your own calendar</RouterLink>.</span></div>
    <div v-else-if="profile.isTest" class="demo-banner"><span class="demo-dot"></span><span><strong>Test calendar</strong> · Simulated date: {{ calendar.localDate }}</span></div>
    <section aria-label="December doors" class="doors">
      <component :is="door.state === 'locked' ? 'div' : 'RouterLink'" v-for="door in calendar.items" :key="door.day"
        :to="door.state === 'locked' ? undefined : `/years/${calendar.year}/days/${door.day}`"
        class="door" :class="[door.state, { today: door.day === today }]" :aria-label="door.state === 'locked' ? undefined : `December ${door.day}, ${door.state}`">
        <span class="door-top" aria-hidden="true">{{ door.state === 'opened' ? '✓' : door.state === 'locked' ? '◇' : '✦' }}</span>
        <span class="door-number">{{ door.day }}</span>
        <span class="door-label">{{ door.day === today && door.state !== 'opened' ? 'Today' : door.state === 'opened' ? 'Opened' : door.state === 'locked' ? 'Locked' : 'Open' }}</span>
      </component>
    </section>
    <p class="calendar-note">New doors open at midnight. Opened doors can be revisited anytime during the season.</p>
  </template>
  </template>
</template>
