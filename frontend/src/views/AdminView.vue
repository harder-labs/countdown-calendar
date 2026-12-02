<script setup lang="ts">
import { onMounted, onUnmounted, reactive, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { ApiError, request, errorMessage } from '../api'
import CalendarEditor from '../components/admin/CalendarEditor.vue'
import InvitationDialog from '../components/admin/InvitationDialog.vue'
import WelcomeEditor from '../components/admin/WelcomeEditor.vue'
import PollResults from '../components/admin/PollResults.vue'
import AdministratorEditor from '../components/admin/AdministratorEditor.vue'
import TimeZonePicker from '../components/admin/TimeZonePicker.vue'
import { bindAdminSession, clearAdminSession, readAdminSession, writeAdminSession } from '../components/admin/admin-session'
interface Recipient {
  id: string; email: string; displayName: string; timeZone: string; active: boolean
  isTest: boolean; testNow?: string; automaticEmail: boolean; progressVersion: number; profileRevision: number
}
const router = useRouter()
type AdminTab = 'calendar'|'recipients'|'welcome'|'polls'|'administrators'|'mail'
const studioVisited=ref(false)
const ready = ref(false); const year = ref(2026); const tab = ref<AdminTab>('calendar')
const editor = ref<InstanceType<typeof CalendarEditor>>()
let feedbackTimer: ReturnType<typeof setTimeout> | undefined
const preview = ref(false); const isOwner=ref(false)
const mailbox = ref<{email:string; subject:string; text:string; sentAt:string}[]>([])
async function loadMail() { if(!isOwner.value)return; try { mailbox.value = await request('/admin/preview-mail'); tab.value = 'mail' } catch (e) { handle(e) } }
function signInLink(message: string) {
  const link = message.split(/\s+/).find(word => word.startsWith(location.origin + '/auth/confirm#'))
  return link
}
const recipients = ref<Recipient[]>([]); const loading = ref(false); const error = ref(''); const feedback = ref('')
const input = reactive({ email: '', displayName: '', timeZone: 'America/Chicago', isTest: false, testNow: '2026-12-05T12:00' })
const clocks = reactive<Record<string, string>>({})
const busy = ref(false)
const invitationRecipient = ref<Recipient>()
function invitationSent() {
  const name=invitationRecipient.value?.displayName
  invitationRecipient.value=undefined
  feedback.value=`Invitation sent to ${name}.`
}
function handle(e: unknown) {
  if (e instanceof ApiError && e.status === 401) void router.replace('/admin/login')
  else error.value = errorMessage(e)
}
async function load() {
  loading.value = true; error.value = ''
  try {
    const me = await request<{id:string;year:number;preview:boolean;isOwner:boolean}>('/admin/me'); year.value = me.year; preview.value = me.preview; isOwner.value=me.isOwner
    bindAdminSession(me.id,me.isOwner)
    recipients.value = await request<Recipient[]>('/admin/recipients')
    if (!ready.value) {
      const remembered = readAdminSession<AdminTab>('tab')
      if (remembered === 'recipients' || remembered === 'calendar' || remembered === 'welcome' || remembered === 'polls' || remembered === 'administrators' && isOwner.value || remembered === 'mail' && preview.value && isOwner.value) tab.value = remembered
      if (tab.value === 'mail') void loadMail()
    }
    if (tab.value === 'calendar') studioVisited.value = true
    ready.value = true
    for (const a of recipients.value) clocks[a.id] = a.testNow?.slice(0, 16) ?? ''
  } catch (e) { handle(e) } finally { loading.value = false }
}
async function act(fn: () => Promise<Recipient>, msg: string) {
  if (busy.value) return
  busy.value = true; error.value = ''; feedback.value = ''
  const originalTab = tab.value
  try {
    const updated = await fn()
    const index = recipients.value.findIndex(a => a.id === updated.id)
    // The mutation already returns the updated recipient. No second account
    // list or admin profile request is needed, or replacement of other edits.
    recipients.value = index < 0 ? [...recipients.value, updated] : recipients.value.map(a=>a.id===updated.id?updated:a)
    clocks[updated.id] = updated.testNow?.slice(0,16) ?? ''
    if (tab.value === originalTab) feedback.value = msg
  } catch (e) { handle(e) } finally { busy.value = false }
}
const instant = (value: string) => value ? new Date(value + 'Z').toISOString() : null
async function create(event: SubmitEvent) {
  if (busy.value) return
  // Some mobile autofill implementations update the native inputs without emitting an input event.
  const fields = new FormData(event.currentTarget as HTMLFormElement)
  input.displayName = String(fields.get('displayName') ?? input.displayName).trim()
  input.email = String(fields.get('email') ?? input.email).trim()
  await act(() => request<Recipient>('/admin/recipients', { ...input, testNow: input.isTest ? instant(input.testNow) : null }), 'Recipient created.')
  if (!error.value) { input.email = ''; input.displayName = '' }
}
function save(a: Recipient, event: SubmitEvent) {
  if (busy.value) return
  const fields = new FormData(event.currentTarget as HTMLFormElement)
  a.displayName = String(fields.get('displayName') ?? a.displayName).trim()
  return act(() => request<Recipient>('/admin/recipients/' + a.id, { displayName: a.displayName, timeZone: a.timeZone, active: a.active, automaticEmail: a.automaticEmail, profileRevision:a.profileRevision??0 }, 'PUT'), 'Recipient saved.')
}
async function refreshRecipients() {
  if(busy.value||!window.confirm('Refresh the recipient list? Unsaved recipient settings will be discarded; calendar draft edits are kept.'))return
  busy.value=true;error.value='';feedback.value=''
  try {
    recipients.value=await request<Recipient[]>('/admin/recipients')
    for(const a of recipients.value)clocks[a.id]=a.testNow?.slice(0,16)??''
    feedback.value='Recipient list refreshed.'
  }catch(e){handle(e)}finally{busy.value=false}
}
function clock(a: Recipient) { return act(() => request<Recipient>('/admin/recipients/' + a.id + '/test-clock', { testNow: instant(clocks[a.id] ?? '') }), 'Test clock updated.') }
function action(a: Recipient, name: 'reset' | 'revoke') {
  if (!window.confirm(name === 'reset' ? 'Reset this test calendar’s progress?' : 'Revoke all sign-in links and sessions for this recipient?')) return
  return act(() => request<Recipient>('/admin/recipients/' + a.id + '/' + name, {}), name === 'reset' ? 'Test progress reset.' : 'Sessions revoked.')
}
async function signOut() {
  if ((editor.value?.hasUnsavedChanges() || !studioVisited.value && readAdminSession('draft-'+year.value)) && !window.confirm('Sign out and discard unsaved draft edits from this tab? Save your draft first to keep them.')) return
  try { await request('/auth/logout', { purpose: 'admin' }); editor.value?.discardRecovery(); clearAdminSession(); await router.replace('/admin/login') } catch (e) { handle(e) }
}
watch(tab, value => { if (value === 'calendar') studioVisited.value=true; feedback.value = ''; error.value = ''; writeAdminSession('tab', value) })
watch(feedback, value => {
  clearTimeout(feedbackTimer)
  if (value) feedbackTimer = setTimeout(() => { feedback.value = '' }, 4500)
})
onMounted(load)
onUnmounted(() => clearTimeout(feedbackTimer))
</script>
<template>
  <div class="day-hero"><p class="eyebrow">Private administrator</p><h1>Calendar management</h1><p>Create and manage calendars for the people you love, or try things out with a practice calendar.</p></div>
  <section class="story admin-story">
    <p v-if="loading" class="notice" role="status">Loading recipients…</p>
    <p v-if="error" class="notice" role="alert">{{ error }}</p>
    <p v-if="feedback" class="notice" role="status">{{ feedback }}</p>
    <div class="editor-tabs" aria-label="Administration sections"><button class="primary" :aria-pressed="tab==='calendar'" @click="tab='calendar'">Calendar studio</button><button class="primary" :aria-pressed="tab==='recipients'" @click="tab='recipients'">Recipients &amp; test calendars</button><button class="primary" :aria-pressed="tab==='welcome'" @click="tab='welcome'">Welcome page</button><button class="primary" :aria-pressed="tab==='polls'" @click="tab='polls'">Poll results</button><button v-if="isOwner" class="primary" :aria-pressed="tab==='administrators'" @click="tab='administrators'">Administrators</button><button v-if="preview && isOwner" class="primary" :aria-pressed="tab==='mail'" @click="loadMail">Preview mailbox</button></div>
    <CalendarEditor v-if="ready && studioVisited" ref="editor" v-show="tab==='calendar'" :recipients="recipients" :year="year" :active="tab==='calendar'" @unauthorized="router.replace('/admin/login')"/>
    <AdministratorEditor v-if="tab==='administrators' && ready && isOwner" @unauthorized="router.replace('/admin/login')"/>
    <PollResults v-if="tab==='polls' && ready" @unauthorized="router.replace('/admin/login')"/>
    <WelcomeEditor v-if="tab==='welcome' && ready" @unauthorized="router.replace('/admin/login')"/>
    <template v-if="tab==='mail' && isOwner">
      <article class="block"><h2>Fictional preview mailbox</h2><p>Only the calendar owner can see these captured test emails. No email is sent externally. Use .test addresses for recipients.</p><button class="primary" @click="loadMail">Refresh mailbox</button></article>
      <article v-for="m in mailbox" :key="m.sentAt + m.email" class="block"><h3>{{ m.subject }}</h3><p>{{ m.email }} · {{ new Date(m.sentAt).toLocaleString() }}</p><p style="white-space:pre-wrap;overflow-wrap:anywhere">{{ m.text }}</p><a v-if="signInLink(m.text)" :href="signInLink(m.text)" class="primary">Open test sign-in link</a></article>
    </template>
    <template v-if="tab==='recipients'">
    <article class="block">
      <h2>Create a recipient</h2>
      <button type="button" class="secondary" :disabled="busy" @click="refreshRecipients">Refresh recipient list</button>
      <form class="admin-fields" @submit.prevent="create">
        <label class="input-label" for="recipient-display-name">Display name<input id="recipient-display-name" name="displayName" v-model="input.displayName" type="text" autocomplete="name" autocapitalize="words" enterkeyhint="next" required maxlength="100"/></label>
        <label class="input-label" for="recipient-email">Email address<input id="recipient-email" name="email" v-model="input.email" type="email" autocomplete="email" inputmode="email" autocapitalize="none" autocorrect="off" spellcheck="false" enterkeyhint="next" required maxlength="254"/></label>
        <TimeZonePicker v-model="input.timeZone" />
        <label class="admin-check"><input v-model="input.isTest" type="checkbox"/> Create a practice calendar</label><p class="muted small">A practice calendar lets you pretend it is another day and reset progress without affecting a real recipient.</p>
        <label v-if="input.isTest" class="input-label">Practice date and time (UTC)<input type="datetime-local" v-model="input.testNow"/></label>
        <button type="submit" class="primary" :disabled="busy">{{ busy ? 'Working…' : 'Create recipient' }}</button>
      </form>
    </article>
    <article v-for="a in recipients" :key="a.id" class="block">
      <h2>{{ a.displayName }} <small v-if="a.isTest">· Test</small></h2>
      <p class="muted">{{ a.email }}</p>
      <button type="button" class="primary" :disabled="busy || !a.active" @click="invitationRecipient=a">Send invitation</button>
      <details class="small"><summary>Advanced details</summary><p>Calendar ID: <code class="account-id">{{ a.id }}</code></p></details>
      <form class="admin-fields" @submit.prevent="save(a, $event)">
        <label class="input-label" :for="'recipient-name-' + a.id">Display name<input :id="'recipient-name-' + a.id" name="displayName" type="text" autocomplete="name" autocapitalize="words" v-model="a.displayName" required maxlength="100"/></label>
        <TimeZonePicker v-model="a.timeZone" />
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
    <InvitationDialog v-if="invitationRecipient" :recipient="invitationRecipient" @close="invitationRecipient=undefined" @sent="invitationSent" @unauthorized="router.replace('/admin/login')"/>
  </section>
</template>
