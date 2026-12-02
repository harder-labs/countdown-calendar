<script setup lang="ts">
import { nextTick, onMounted, onUnmounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ApiError, request, openDay, errorMessage, type Day, type Attempt, type AttemptResponse } from '../api'
import ChallengeBlock from '../components/ChallengeBlock.vue'
import PhotoGallery from '../components/PhotoGallery.vue'
import EmbeddedMedia from '../components/EmbeddedMedia.vue'
import { giftClaimUrl } from '../gift-link'
const route = useRoute(); const router = useRouter(); const year = Number(route.params.year); const number = Number(route.params.day)
const day = ref<Day>(); const error = ref(''); const busy = ref(false); const locked = ref(false)
const challengeFeedback = ref<Record<string,string>>({})
const blockFeedback = ref<Record<string, string>>({})
let pending: { id: string; attempt: Attempt } | undefined
const pendingVideos = new Set<string>()
const revealNotice = ref('')
let disposed = false
const path = `/years/${year}/days/${number}`
function handleError(e: unknown) { if (e instanceof ApiError && e.status === 401) { day.value = undefined; void router.replace({ path: '/login', query: { returnPath: route.path } }) } else error.value = errorMessage(e) }
async function load() {
  busy.value = true; error.value = ''; locked.value=false
  try { day.value = await openDay(path) }
  catch (e) {
    if (e instanceof ApiError && e.status === 423 && !e.message.includes('not quite ready')) {
      locked.value=true
      error.value='This door is locked right now. Return to your calendar to see which doors are available.'
    } else handleError(e)
  } finally { busy.value = false }
}
async function submit(id: string, answer: { choiceId?: string; textAnswer?: string }) {
  busy.value = true; error.value = ''; challengeFeedback.value[id] = ''
  if (!pending || pending.id !== id || pending.attempt.choiceId !== answer.choiceId || pending.attempt.textAnswer !== answer.textAnswer) pending = { id, attempt: { requestId: crypto.randomUUID(), ...answer } }
  let focusId = id
  try {
    const previous = new Set(day.value?.blocks.map(block => block.id))
    const response = await request<AttemptResponse>(`${path}/challenges/${id}/attempts`, pending.attempt, 'POST', { retryTransient: true })
    day.value = response.day; pending = undefined
    focusId = response.day.blocks.find(block => !previous.has(block.id))?.id ?? id
    challengeFeedback.value[id] = response.outcome === 'incorrect' ? (response.attemptsRemaining > 0 ? 'Not quite! Give it another try.' : 'Not quite. No attempts remain.') : ''
  }
  catch (e) { if (e instanceof ApiError && e.status===401) handleError(e); else challengeFeedback.value[id] = errorMessage(e) } finally {
    busy.value = false
    await nextTick()
    document.getElementById(`block-${focusId}`)?.focus()
  }
}
function videoStarted(id:string) {
  if (day.value?.blocks.some(b=>b.id===id && b.type==='video' && b.hasReward && !b.completed)) {
    pendingVideos.add(id)
    if (!busy.value) void flushVideos()
  }
}
async function flushVideos() {
  if (disposed || busy.value || !day.value) return
  const id=pendingVideos.values().next().value
  if (!id) return
  pendingVideos.delete(id)
  busy.value=true
  blockFeedback.value[id]=''
  try {
    const visible=new Set(day.value.blocks.map(b=>b.id))
    day.value=await request<Day>(path+'/videos/'+id+'/started',{},'POST',{retryTransient:true})
    if(day.value.blocks.some(b=>!visible.has(b.id))) revealNotice.value='Another surprise has been revealed below the video.'
  } catch(e) {
    if(e instanceof ApiError && e.status===401) handleError(e)
    else blockFeedback.value[id]=errorMessage(e)
  } finally { busy.value=false }
}
watch(busy,value=>{if(!value)void flushVideos()})
async function sendEmail(id: string) {
  busy.value = true; error.value = ''
  blockFeedback.value[id] = ''
  try {
    const previous = new Set(day.value?.blocks.map(block => block.id))
    day.value = await request<Day>(path + '/emails/' + id + '/send', {}, 'POST', { retryTransient: true })
    const email = day.value.blocks.find(block => block.id === id)
    if (email?.type === 'email' && !email.emailSent) blockFeedback.value[id] = 'Email is pending. Please try again shortly.'
    const reveal = day.value.blocks.find(block => !previous.has(block.id))?.id ?? id
    await nextTick(); document.getElementById('block-' + reveal)?.focus()
  } catch (e) { if(e instanceof ApiError && e.status===401) handleError(e); else blockFeedback.value[id]=errorMessage(e) } finally { busy.value = false }
}
async function sendGift(id: string) {
  busy.value = true; error.value = ''
  blockFeedback.value[id] = ''
  try {
    const result = await request<{state:string}>(path + '/gifts/' + id + '/send', {}, 'POST', { retryTransient: true })
    blockFeedback.value[id] = result.state === 'sent' ? (day.value?.mode === 'demo' ? 'Demo gift email simulated. No real email was sent.' : 'Gift emailed.') : 'Gift email pending; try again shortly.'
  } catch(e) { if(e instanceof ApiError && e.status===401) handleError(e); else blockFeedback.value[id]=errorMessage(e) } finally { busy.value=false }
}
async function copy(id: string, code: string) {
  try { await navigator.clipboard.writeText(code); blockFeedback.value[id] = 'Code copied.' }
  catch { blockFeedback.value[id] = 'Select the code to copy it manually.' }
}
async function resume() {
  if (document.visibilityState !== 'visible' || busy.value || !day.value) return
  busy.value=true
  try { day.value = await request<Day>(path); error.value='' } catch (e) { handleError(e) } finally {busy.value=false}
}
onMounted(() => { void load(); document.addEventListener('visibilitychange', resume) })
onUnmounted(() => {disposed=true;pendingVideos.clear();document.removeEventListener('visibilitychange', resume)})
</script>
<template>
  <RouterLink :to="`/years/${year}`" class="back">← All doors</RouterLink>
  <div class="day-hero"><span class="day-ornament" aria-hidden="true">✦</span><p class="eyebrow">December {{ year }}</p><h1>Day {{ number }}</h1><p>A little moment just for you.</p></div>
  <div v-if="busy && !day" class="notice" role="status">Opening your door…</div>
  <div v-if="error" class="notice" role="alert">{{ error }} <RouterLink v-if="locked" class="primary" :to="`/years/${year}`">Back to calendar</RouterLink><button v-else-if="!day" @click="load" class="primary">Try again</button></div>
  <section v-if="day" class="story" aria-label="Daily surprises">
    <p v-if="revealNotice" class="sr-only" role="status">{{revealNotice}}</p>
    <article v-for="block in day.blocks" :key="block.id" :id="`block-${block.id}`" tabindex="-1" class="block" :class="block.type">
      <template v-if="block.type === 'message'"><div v-if="block.html" class="rich-content" v-html="block.html"/><p v-else class="message-text">{{ block.text }}</p></template>
      <h2 v-else-if="block.type === 'reveal'">{{block.text}}</h2>
      <PhotoGallery v-else-if="block.type === 'gallery'" :photos="block.photos"/>
      <template v-else-if="block.type === 'image'"><figure v-for="photo in block.photos" :key="photo.url" class="photo-figure"><img :src="photo.url" :alt="photo.alt" class="recipient-photo" loading="lazy"/><figcaption v-if="photo.caption">{{photo.caption}}</figcaption></figure></template>
      <a v-else-if="block.type === 'link'" :href="block.url" target="_blank" rel="noopener noreferrer" class="link-button">{{ block.label }} ↗</a>
      <template v-else-if="block.type === 'video' || block.type === 'spotify'">
        <EmbeddedMedia :type="block.type" :label="block.label" :url="block.url" :provider="block.provider" :embed-url="block.embedUrl" :auto-play="block.autoPlay" :completed="block.type==='video'&&block.completed" :has-reward="block.type==='video'&&block.hasReward" :busy="busy" @started="videoStarted(block.id)"/>
        <p v-if="blockFeedback[block.id]" class="muted small" role="status">{{blockFeedback[block.id]}} <button v-if="block.type==='video' && block.hasReward && !block.completed" type="button" class="secondary" :disabled="busy" @click="videoStarted(block.id)">Retry unlock</button></p>
      </template>
      <template v-else-if="block.type === 'gift'"><p class="eyebrow">✦ A special surprise</p><h2>{{ block.brand }}</h2><h3>{{ block.amount }}</h3><p>{{ block.text }}</p><code v-if="block.code">{{ block.code }}</code><div v-if="block.code" class="gift-actions"><a v-if="giftClaimUrl(block.code)" :href="giftClaimUrl(block.code)" target="_blank" rel="noopener noreferrer" referrerpolicy="no-referrer" class="primary">Open link ↗</a><button class="primary" @click="copy(block.id, block.code)">Copy code</button><button class="secondary" :disabled="busy" @click="sendGift(block.id)">{{ day.mode === 'demo' ? 'Simulate emailing my gift' : 'Email my gift' }}</button></div><p role="status">{{ blockFeedback[block.id] }}</p></template>
      <template v-else-if="block.type === 'email'"><p class="eyebrow">A little email</p><h2>{{ block.emailSent ? (day.mode === 'demo' ? 'Demo email sent' : 'Email sent') : 'An email surprise' }}</h2><template v-if="day.mode === 'demo'"><p>No real email is sent in this fictional calendar.</p><div v-if="block.demoEmailSubject" class="demo-email-preview"><p class="eyebrow">Example inbox · not sent</p><p><strong>Subject:</strong> {{ block.demoEmailSubject }}</p><p class="message-text">{{ block.demoEmailText }}</p></div></template><p v-else-if="block.emailSent">Check your inbox when you're ready.</p><button v-else class="primary" :disabled="busy" @click="sendEmail(block.id)">Send this email</button><p v-if="!block.emailSent && blockFeedback[block.id]" role="status">{{ blockFeedback[block.id] }}</p></template>
      <ChallengeBlock v-else :block="block" :busy="busy" :feedback="challengeFeedback[block.id]" @answer="submit" />
    </article>
    <RouterLink class="primary back-button" :to="`/years/${year}`">Back to calendar</RouterLink>
  </section>
</template>
