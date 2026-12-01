<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ApiError, request, errorMessage } from '../api'
import CalendarEditor from '../components/admin/CalendarEditor.vue'
interface Recipient {
  id: string; email: string; displayName: string; timeZone: string; active: boolean
  isTest: boolean; testNow?: string; automaticEmail: boolean; progressVersion: number
}
const router = useRouter()
const ready = ref(false); const year = ref(2026); const tab = ref<'calendar'|'recipients'|'mail'>('calendar')
const preview = ref(false)
const mailbox = ref<{email:string; subject:string; text:string; sentAt:string}[]>([])
async function loadMail() { try { mailbox.value = await request('/admin/preview-mail'); tab.value = 'mail' } catch (e) { handle(e) } }
function signInLink(message: string) {
  const link = message.split(/\s+/).find(word => word.startsWith(location.origin + '/auth/confirm#'))
  return link
}
const recipients = ref<Recipient[]>([]); const loading = ref(false); const error = ref(''); const feedback = ref('')
const input = reactive({ email: '', displayName: '', timeZone: 'America/Chicago', isTest: false, testNow: '2026-12-05T12:00' })
const clocks = reactive<Record<string, string>>({})
const busy = ref(false)
const timeZones = typeof Intl.supportedValuesOf === 'function' ? Intl.supportedValuesOf('timeZone') : ['America/Chicago','America/New_York','America/Los_Angeles','Europe/London','Europe/Berlin','Asia/Tokyo','Australia/Sydney']
function handle(e: unknown) {
  if (e instanceof ApiError && e.status === 401) void router.replace('/admin/login')
  else error.value = errorMessage(e)
}
async function load() {
  loading.value = true; error.value = ''
  try {
    const me = await request<{year:number;preview:boolean}>('/admin/me'); year.value = me.year; preview.value = me.preview
    recipients.value = await request<Recipient[]>('/admin/recipients'); ready.value = true
    for (const a of recipients.value) clocks[a.id] = a.testNow?.slice(0, 16) ?? ''
  } catch (e) { handle(e) } finally { loading.value = false }
}
async function act(fn: () => Promise<unknown>, msg: string) {
  busy.value = true; error.value = ''; feedback.value = ''
  try { await fn(); feedback.value = msg; await load() } catch (e) { handle(e) } finally { busy.value = false }
}
const instant = (value: string) => value ? new Date(value + 'Z').toISOString() : null
async function create() {
  await act(() => request('/admin/recipients', { ...input, testNow: input.isTest ? instant(input.testNow) : null }), 'Recipient created.')
  if (!error.value) { input.email = ''; input.displayName = '' }
}
function save(a: Recipient) { return act(() => request('/admin/recipients/' + a.id, { displayName: a.displayName, timeZone: a.timeZone, active: a.active, automaticEmail: a.automaticEmail }, 'PUT'), 'Recipient saved.') }
function clock(a: Recipient) { return act(() => request('/admin/recipients/' + a.id + '/test-clock', { testNow: instant(clocks[a.id] ?? '') }), 'Test clock updated.') }
function action(a: Recipient, name: 'reset' | 'revoke') {
  if (!window.confirm(name === 'reset' ? 'Reset this test calendar’s progress?' : 'Revoke all sign-in links and sessions for this recipient?')) return
  return act(() => request('/admin/recipients/' + a.id + '/' + name, {}), name === 'reset' ? 'Test progress reset.' : 'Sessions revoked.')
}
async function signOut() {
  try { await request('/auth/logout', { purpose: 'admin' }); await router.replace('/admin/login') } catch (e) { handle(e) }
}
onMounted(load)
</script>
<template>
  <div class="day-hero"><p class="eyebrow">Private administrator</p><h1>Calendar management</h1><p>Create and manage calendars for the people you love, or try things out with a practice calendar.</p></div>
  <section class="story admin-story">
    <p v-if="loading" class="notice" role="status">Loading recipients…</p>
    <p v-if="error" class="notice" role="alert">{{ error }}</p>
    <p v-if="feedback" class="notice" role="status">{{ feedback }}</p>
    <div class="editor-tabs" aria-label="Administration sections"><button class="primary" :aria-pressed="tab==='calendar'" @click="tab='calendar'">Calendar studio</button><button class="primary" :aria-pressed="tab==='recipients'" @click="tab='recipients'">Recipients &amp; test calendars</button><button v-if="preview" class="primary" :aria-pressed="tab==='mail'" @click="loadMail">Preview mailbox</button></div>
    <CalendarEditor v-if="ready" v-show="tab==='calendar'" :recipients="recipients" :year="year" @unauthorized="router.replace('/admin/login')"/>
    <template v-if="tab==='mail'">
      <article class="block"><h2>Fictional preview mailbox</h2><p>Only this administrator can see these captured test emails. No email is sent externally. Use .test addresses for recipients.</p><button class="primary" @click="loadMail">Refresh mailbox</button></article>
      <article v-for="m in mailbox" :key="m.sentAt + m.email" class="block"><h3>{{ m.subject }}</h3><p>{{ m.email }} · {{ new Date(m.sentAt).toLocaleString() }}</p><p style="white-space:pre-wrap;overflow-wrap:anywhere">{{ m.text }}</p><a v-if="signInLink(m.text)" :href="signInLink(m.text)" class="primary">Open test sign-in link</a></article>
    </template>
    <template v-if="tab==='recipients'">
    <article class="block">
      <h2>Create a recipient</h2>
      <form class="admin-fields" @submit.prevent="create">
        <label class="input-label">Display name<input v-model="input.displayName" required maxlength="100"/></label>
        <label class="input-label">Email address<input v-model="input.email" type="email" required maxlength="254"/></label>
        <label class="input-label">Time Zone<input v-model="input.timeZone" required list="time-zones" placeholder="America/Chicago" aria-describedby="create-time-zone-help"/></label>
        <p id="create-time-zone-help" class="muted small">Choose a city in their time zone. Doors open at midnight where they live.</p>
        <datalist id="time-zones"><option v-for="zone in timeZones" :key="zone" :value="zone"/></datalist>
        <label class="admin-check"><input v-model="input.isTest" type="checkbox"/> Create a practice calendar</label><p class="muted small">A practice calendar lets you pretend it is another day and reset progress without affecting a real recipient.</p>
        <label v-if="input.isTest" class="input-label">Practice date and time (UTC)<input type="datetime-local" v-model="input.testNow"/></label>
        <button type="submit" class="primary" :disabled="busy">Create recipient</button>
      </form>
    </article>
    <article v-for="a in recipients" :key="a.id" class="block">
      <h2>{{ a.displayName }} <small v-if="a.isTest">· Test</small></h2>
      <p class="muted">{{ a.email }}</p>
      <details class="small"><summary>Advanced details</summary><p>Calendar ID: <code class="account-id">{{ a.id }}</code></p></details>
      <form class="admin-fields" @submit.prevent="save(a)">
        <label class="input-label">Display name<input v-model="a.displayName" required maxlength="100"/></label>
        <label class="input-label">Time Zone<input v-model="a.timeZone" required list="time-zones"/></label>
        <label class="admin-check"><input type="checkbox" v-model="a.active"/> Allow this person to sign in</label>
        <label class="admin-check"><input type="checkbox" v-model="a.automaticEmail"/> Send email surprises automatically</label>
        <p class="muted small">When a door is opened or a challenge unlocks an email surprise, send it right away. Turn this off to let the recipient press “Send this email” themselves. This does not control daily reminders or the gift email button.</p>
        <button class="primary" :disabled="busy" type="submit">Save recipient</button>
      </form>
      <form v-if="a.isTest" class="admin-fields" @submit.prevent="clock(a)">
        <label class="input-label">Practice date and time (UTC)<input v-model="clocks[a.id]" type="datetime-local"/></label>
        <button class="primary" :disabled="busy" type="submit">Set practice date and time</button>
        <button class="secondary" :disabled="busy" type="button" @click="action(a, 'reset')">Reset test progress</button>
      </form>
      <button class="secondary" :disabled="busy" @click="action(a, 'revoke')">Sign this person out everywhere</button>
    </article>
    </template>
    <button class="primary back-button" @click="signOut">Sign out</button>
  </section>
</template>
