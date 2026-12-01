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
async function reminder(email: boolean, push: boolean) {
  if (!profile.value) return
  const result = await request<{reminderEmail:boolean; reminderPush:boolean}>('/preferences/reminders', { email, push })
  Object.assign(profile.value, result)
}
async function emailReminder() {
  if (!profile.value) return
  busy.value = true
  try { await reminder(!profile.value.reminderEmail, !!profile.value.reminderPush); feedback.value = 'Reminder preference saved.' } catch(e) { handle(e) } finally { busy.value=false }
}
async function pushReminder() {
  if (!profile.value?.pushPublicKey) return
  busy.value = true
  try {
    if (!('Notification' in window) || !('PushManager' in window) || !('serviceWorker' in navigator)) throw new Error('Install the calendar on your home screen and use a browser that supports notifications.')
    const enable = !profile.value.reminderPush
    if (enable && await Notification.requestPermission() !== 'granted') throw new Error('Notification permission was not granted.')
    const registration = await navigator.serviceWorker.ready
    let sub = await registration.pushManager.getSubscription()
    if (enable) {
      const key = profile.value.pushPublicKey.replace(/-/g, '+').replace(/_/g, '/')
      const bytes = Uint8Array.from(atob(key.padEnd(Math.ceil(key.length / 4) * 4, '=')), c => c.charCodeAt(0))
      sub ??= await registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: bytes })
      const json = sub.toJSON()
      await request('/push/subscribe', {endpoint:json.endpoint, p256dh:json.keys?.p256dh, auth:json.keys?.auth})
    } else if(sub) { await request('/push/unsubscribe', {endpoint:sub.endpoint}); await sub.unsubscribe() }
    await reminder(!!profile.value.reminderEmail, enable)
    feedback.value = 'Push reminder preference saved.'
  } catch(e) { handle(e) } finally { busy.value = false }
}
async function testPush() { busy.value=true; try { await request('/push/test', {}); feedback.value='Test notification requested.' } catch(e) { handle(e) } finally { busy.value=false } }
async function logout() { try { await request('/auth/logout', { purpose: 'recipient' }); await router.replace('/login') } catch (e) { handle(e) } }
</script>
<template>
  <RouterLink :to="profile?.mode === 'demo' ? '/demo' : '/'" class="back">← Calendar</RouterLink>
  <div class="day-hero"><p class="eyebrow">Make it yours</p><h1>Settings</h1></div>
  <section class="story">
    <article class="block"><p class="eyebrow">On your phone</p><h2>Install DayDropCal</h2><h3>iPhone and iPad</h3><ol><li>Open this calendar in Safari.</li><li>Tap Share, then Add to Home Screen.</li></ol><h3>Android</h3><ol><li>Open this calendar in Chrome or another compatible browser.</li><li>Open the browser menu and choose Install app or Add to Home screen, if available.</li></ol><p>Open the new DayDropCal icon whenever you want a little joy. You'll need internet access to open doors and save answers.</p></article>
    <article v-if="profile?.mode === 'demo'" class="block"><h2>Demo progress</h2><p>Your fictional demo progress is temporary, saved for this browser for up to 24 hours. This demo never sends reminders or real gifts.</p><button class="primary" :disabled="busy" @click="reset">Reset demo progress</button></article>
    <article v-else-if="profile?.mode === 'private'" class="block"><h2>{{ profile.displayName }}</h2><p>Calendar time zone: {{ profile.timeZone }}</p><p>Automatically send email surprises: {{ profile.automaticEmail ? 'On' : 'Off' }}</p><button class="primary" :disabled="busy" @click="preference">{{ profile.automaticEmail ? 'Turn off' : 'Turn on' }} automatic email</button><p>When on, email surprises are sent when you open a door or unlock one by answering a question. When off, you can press the send button yourself. This does not affect daily reminders or gift emails.</p><h3>Daily reminders</h3><p>Choose a reminder around 8 am in your calendar time zone.</p><button class="primary" :disabled="busy" @click="emailReminder">{{ profile.reminderEmail ? 'Turn off' : 'Turn on' }} email reminders</button><p v-if="profile.preview">Preview emails are captured in the administrator mailbox.</p><template v-if="profile.pushPublicKey"><button class="primary" :disabled="busy" @click="pushReminder">{{ profile.reminderPush ? 'Turn off' : 'Turn on' }} push reminders</button><button v-if="profile.reminderPush" class="secondary" :disabled="busy" @click="testPush">Send a test notification</button></template><button class="secondary" @click="logout">Sign out</button></article>
    <p v-if="feedback" class="notice" role="status">{{ feedback }}</p>
  </section>
</template>
