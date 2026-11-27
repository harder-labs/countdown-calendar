<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ApiError, request, errorMessage, type Profile } from '../api'
const router = useRouter()
const profile = ref<Profile>()
const feedback = ref(''); const busy = ref(false)
function handle(e: unknown) { if (e instanceof ApiError && e.status === 401) void router.replace({ path: '/login', query: { returnPath: '/settings' } }); else feedback.value = errorMessage(e) }
onMounted(async () => { try { profile.value = await request<Profile>('/me') } catch (e) { handle(e) } })
async function reset() { busy.value = true; try { await request('/demo/reset', {}); feedback.value = 'Demo progress cleared.' } catch (e) { feedback.value = errorMessage(e) } finally { busy.value = false } }
async function preference() {
  if (!profile.value) return
  busy.value = true
  try { const result = await request<{automaticEmail: boolean}>('/preferences/email', { automaticEmail: !profile.value.automaticEmail }); profile.value.automaticEmail = result.automaticEmail; feedback.value = 'Email preference saved.' } catch (e) { handle(e) } finally { busy.value = false }
}
async function logout() { try { await request('/auth/logout', { purpose: 'recipient' }); await router.replace('/login') } catch (e) { handle(e) } }
</script>
<template>
  <RouterLink to="/" class="back">← Calendar</RouterLink>
  <div class="day-hero"><p class="eyebrow">Make it yours</p><h1>Settings</h1></div>
  <section class="story">
    <article class="block"><p class="eyebrow">On your phone</p><h2>Install Countdown Calendar</h2><h3>iPhone and iPad</h3><ol><li>Open this calendar in Safari.</li><li>Tap Share, then Add to Home Screen.</li></ol><h3>Android</h3><ol><li>Open this calendar in Chrome or another compatible browser.</li><li>Open the browser menu and choose Install app or Add to Home screen, if available.</li></ol><p>Open the new Countdown icon whenever you want a little joy. You'll need internet access to open doors and save answers.</p></article>
    <article v-if="profile?.mode === 'demo'" class="block"><h2>Demo progress</h2><p>Your fictional demo progress is temporary, saved for this browser for up to 24 hours. This demo never sends reminders or real gifts.</p><button class="primary" :disabled="busy" @click="reset">Reset demo progress</button></article>
    <article v-else-if="profile?.mode === 'private'" class="block"><h2>{{ profile.displayName }}</h2><p>Calendar time zone: {{ profile.timeZone }}</p><p>Automatically send email surprises: {{ profile.automaticEmail ? 'On' : 'Off' }}</p><button class="primary" :disabled="busy" @click="preference">{{ profile.automaticEmail ? 'Turn off' : 'Turn on' }} automatic email</button><p>When off, you can choose to send each email surprise yourself.</p><button class="secondary" @click="logout">Sign out</button></article>
    <p v-if="feedback" class="notice" role="status">{{ feedback }}</p>
  </section>
</template>
