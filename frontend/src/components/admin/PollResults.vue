<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ApiError, errorMessage, request } from '../../api'

type PollResponse = { recipientId:string; displayName:string; choiceIndex?:number | null }
type Poll = { day:number; prompt:string; choices:string[]; isPractice:boolean; responses:PollResponse[] }
const emit = defineEmits<{unauthorized:[]}>()
const polls = ref<Poll[]>([])
const loading = ref(false), loaded = ref(false), error = ref('')
const includePractice = ref(false)
const selectedDay = ref(0)
const days = computed(() => [...new Set(polls.value.map(p => p.day))])
const visible = computed(() => polls.value.filter(p => !selectedDay.value || p.day === selectedDay.value))
function count(poll:Poll, index:number) { return poll.responses.filter(r => r.choiceIndex === index).length }
function answered(poll:Poll) { return poll.responses.filter(r => r.choiceIndex != null).length }
async function load() {
  if (loading.value) return
  loading.value = true; error.value = ''
  try {
    polls.value = await request<Poll[]>('/admin/poll-results?includePractice=' + includePractice.value)
    if (!days.value.includes(selectedDay.value)) selectedDay.value = 0
    loaded.value = true
  } catch(e) {
    loaded.value = false
    if(e instanceof ApiError && e.status === 401) emit('unauthorized')
    else error.value = errorMessage(e)
  } finally { loading.value = false }
}
onMounted(load)
</script>
<template>
  <article class="block">
    <h2>Poll results</h2>
    <p>See how each recipient voted on published polls. Matching questions and choices on the same day are grouped together. Results are visible only to administrators.</p>
    <div class="editor-toolbar poll-controls">
      <label class="admin-check"><input type="checkbox" v-model="includePractice" :disabled="loading" @change="load"/> Include practice calendars</label>
      <button class="secondary" type="button" :disabled="loading" @click="load">{{ loading ? 'Loading…' : 'Refresh results' }}</button>
    </div>
    <label v-if="loaded && days.length > 1" class="input-label">Calendar day<select v-model.number="selectedDay"><option :value="0">All days</option><option v-for="day in days" :key="day" :value="day">December {{day}}</option></select></label>
    <p v-if="error" role="alert" class="notice">{{error}}</p>
    <p v-else-if="loading" role="status">Loading poll results…</p>
    <p v-else-if="loaded && !polls.length" class="muted">No published polls yet. Add a poll to a calendar and publish it to start collecting answers.</p>
  </article>
  <template v-if="loaded && !loading">
    <article v-for="(poll, i) in visible" :key="i" class="block poll-result">
      <p class="eyebrow">December {{poll.day}}<template v-if="poll.isPractice"> · Practice calendars</template></p>
      <h3>{{poll.prompt}}</h3>
      <p class="muted">{{answered(poll)}} of {{poll.responses.length}} answered</p>
      <ul class="poll-totals" aria-label="Vote totals">
        <li v-for="(choice,index) in poll.choices" :key="index">
          <div class="poll-choice"><span>{{choice}}</span><strong>{{count(poll,index)}} {{count(poll,index) === 1 ? 'vote' : 'votes'}}</strong></div>
          <div class="poll-bar" aria-hidden="true"><div :style="{width: (answered(poll) ? 100*count(poll,index)/answered(poll) : 0)+'%'}"></div></div>
        </li>
      </ul>
      <h4>Individual responses</h4>
      <ul class="poll-responses">
        <li v-for="response in poll.responses" :key="response.recipientId">
          <span>{{response.displayName}}</span><strong v-if="response.choiceIndex != null">{{poll.choices[response.choiceIndex]}}</strong><span v-else class="muted">Not answered yet</span>
        </li>
      </ul>
    </article>
  </template>
</template>
