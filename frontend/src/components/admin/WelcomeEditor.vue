<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { ApiError, errorMessage, request, defaultWelcome, defaultCalendarHero, type CalendarHero } from '../../api'
type Welcome = {heading:string;message:string;hero:CalendarHero;revision?:string|null}
const defaults:Welcome={...defaultWelcome,hero:defaultCalendarHero}
const emit=defineEmits<{unauthorized:[]}>()
const freshDefaults=()=>({...defaults,hero:{...defaults.hero}})
const welcome=ref<Welcome>(freshDefaults())
const loaded=ref(false),loading=ref(true),saving=ref(false),error=ref(''),feedback=ref('')
function handle(e:unknown) {
  if(e instanceof ApiError&&e.status===401)emit('unauthorized')
  else error.value=errorMessage(e)
}
async function load() {
  loading.value=true;error.value=''
  try{welcome.value=await request<Welcome>('/admin/welcome');loaded.value=true}
  catch(e){handle(e)}
  finally{loading.value=false}
}
async function save() {
  if(saving.value||!welcome.value.heading.trim()||!welcome.value.message.trim()||!welcome.value.hero.title.trim())return
  saving.value=true;error.value='';feedback.value=''
  try{
    welcome.value=await request<Welcome>('/admin/welcome',welcome.value,'PUT',{retryTransient:true})
    feedback.value='Welcome page saved.'
  }catch(e){handle(e)}
  finally{saving.value=false}
}
function reset(){welcome.value={...freshDefaults(),revision:welcome.value.revision};feedback.value='';error.value=''}
function reload(){if(window.confirm('Reload the saved welcome settings and discard your unsaved edits?'))void load()}
onMounted(load)
</script>
<template>
  <article class="block welcome-editor">
    <h2>Welcome & calendar page</h2>
    <p class="muted small">Customize the greeting people see before signing in. This text is visible to anyone who visits your calendar URL. Do not include private family details, gift codes, or other secrets.</p>
    <p v-if="loading" role="status">Loading welcome page…</p>
    <button v-else-if="!loaded" class="secondary" type="button" @click="load">Try again</button>
    <template v-else>
      <form class="admin-fields" @submit.prevent="save">
        <h3>Before signing in</h3>
        <label class="input-label">Welcome heading<input v-model="welcome.heading" maxlength="120" required :disabled="saving"/></label>
        <label class="input-label">Welcome message<textarea v-model="welcome.message" maxlength="2000" rows="5" required :disabled="saving"/></label>
        <div class="welcome-preview">
          <p class="eyebrow">Sign-in page preview</p>
          <h2>{{ welcome.heading }}</h2>
          <p class="welcome-message">{{ welcome.message }}</p>
        </div>
        <h3>After signing in</h3>
        <p class="muted small">These headings appear above the calendar doors and are only shown to signed-in recipients. The season date and door count are handled automatically.</p>
        <label class="input-label">Small heading<input v-model="welcome.hero.tagline" maxlength="120" :disabled="saving"/></label>
        <label class="input-label">Calendar title<input v-model="welcome.hero.title" maxlength="120" required :disabled="saving"/></label>
        <label class="input-label">Second title line (optional)<input v-model="welcome.hero.accent" maxlength="120" :disabled="saving"/></label>
        <label class="input-label">Calendar description<textarea v-model="welcome.hero.description" maxlength="1000" rows="3" :disabled="saving"/></label>
        <div class="welcome-hero-preview">
          <p v-if="welcome.hero.tagline" class="eyebrow">{{welcome.hero.tagline}}</p>
          <h2>{{welcome.hero.title}}<template v-if="welcome.hero.accent"><br/><em>{{welcome.hero.accent}}</em></template></h2>
          <p class="welcome-message">{{welcome.hero.description}}</p>
        </div>
        <div class="editor-toolbar">
          <button class="primary" type="submit" :disabled="saving||!welcome.heading.trim()||!welcome.message.trim()||!welcome.hero.title.trim()">{{saving?'Saving…':'Save welcome page'}}</button>
          <button type="button" class="secondary" :disabled="saving" @click="reset">Restore default text</button>
          <button type="button" class="secondary" :disabled="saving" @click="reload">Reload saved settings</button>
          <a class="secondary media-external" href="/login" target="_blank" rel="noopener">Open sign-in page ↗</a>
        </div>
      </form>
      <p class="muted small">Saving updates both pages immediately. It does not change calendars, send email, or require publishing again.</p>
    </template>
    <p v-if="error" class="editor-error" role="alert">{{error}}</p>
    <p v-if="feedback" class="success" role="status">{{feedback}}</p>
  </article>
</template>
