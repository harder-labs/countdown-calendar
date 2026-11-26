<script setup lang="ts">
import { nextTick, onMounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import { request, errorMessage, type Day, type Attempt, type AttemptResponse } from '../api'
import ChallengeBlock from '../components/ChallengeBlock.vue'
const route = useRoute(); const year = Number(route.params.year); const number = Number(route.params.day)
const day = ref<Day>(); const error = ref(''); const busy = ref(false); const feedback = ref(''); const copied = ref('')
let pending: { id: string; attempt: Attempt } | undefined
const path = `/years/${year}/days/${number}`
async function load() {
  busy.value = true; error.value = ''
  try { day.value = await request<Day>(`${path}/open`, {}) }
  catch (e) { error.value = errorMessage(e) } finally { busy.value = false }
}
async function submit(id: string, answer: { choiceId?: string; textAnswer?: string }) {
  busy.value = true; error.value = ''; feedback.value = ''
  if (!pending || pending.id !== id || pending.attempt.choiceId !== answer.choiceId || pending.attempt.textAnswer !== answer.textAnswer) pending = { id, attempt: { requestId: crypto.randomUUID(), ...answer } }
  let focusId = id
  try {
    const previous = new Set(day.value?.blocks.map(block => block.id))
    const response = await request<AttemptResponse>(`${path}/challenges/${id}/attempts`, pending.attempt)
    day.value = response.day; pending = undefined
    focusId = response.day.blocks.find(block => !previous.has(block.id))?.id ?? id
    feedback.value = response.outcome === 'incorrect' ? 'Not quite! Give it another try.' : 'Wonderful! Your progress has been saved.'
  }
  catch (e) { error.value = errorMessage(e) } finally {
    busy.value = false
    await nextTick()
    document.getElementById(`block-${focusId}`)?.focus()
  }
}
async function copy(code: string) { try { await navigator.clipboard.writeText(code); copied.value = 'Code copied.' } catch { copied.value = 'Select the code to copy it manually.' } }
onMounted(load)
</script>
<template>
  <RouterLink :to="`/years/${year}`" class="back">← All doors</RouterLink>
  <div class="day-hero"><span class="day-ornament" aria-hidden="true">✦</span><p class="eyebrow">December {{ year }}</p><h1>Day {{ number }}</h1><p>A little moment just for you.</p></div>
  <div v-if="busy && !day" class="notice" role="status">Opening your door…</div>
  <div v-if="error" class="notice" role="alert">{{ error }} <button v-if="!day" @click="load" class="primary">Try again</button></div>
  <section v-if="day" class="story" aria-label="Daily surprises">
    <article v-for="block in day.blocks" :key="block.id" :id="`block-${block.id}`" tabindex="-1" class="block" :class="block.type">
      <p v-if="block.type === 'message'" class="message-text">{{ block.text }}</p>
      <a v-else-if="block.type === 'link'" :href="block.url" target="_blank" rel="noopener noreferrer" class="link-button">{{ block.label }} ↗</a>
      <template v-else-if="block.type === 'gift'"><p class="eyebrow">✦ A special surprise</p><h2>{{ block.brand }}</h2><h3>{{ block.amount }}</h3><p>{{ block.text }}</p><code v-if="block.code">{{ block.code }}</code><button v-if="block.code" class="primary" @click="copy(block.code)">Copy code</button><p role="status">{{ copied }}</p></template>
      <template v-else-if="block.type === 'email'"><p class="eyebrow">A little email</p><h2>{{ block.emailSent ? 'Demo email sent' : 'Preparing a demo email' }}</h2><p>No real email is sent in this fictional calendar.</p></template>
      <ChallengeBlock v-else :block="block" :busy="busy" @answer="submit" />
    </article>
    <p v-if="feedback" class="notice" role="status">{{ feedback }}</p>
    <RouterLink class="primary back-button" :to="`/years/${year}`">Back to calendar</RouterLink>
  </section>
</template>
