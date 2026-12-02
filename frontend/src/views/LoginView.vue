<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import { request, errorMessage, defaultWelcome } from '../api'
const props = defineProps<{ admin?: boolean }>()
const route = useRoute()
const welcome=ref({...defaultWelcome})
onMounted(async()=>{
  if(props.admin)return
  try {welcome.value=await request<typeof welcome.value>('/welcome',undefined,'GET',{retryTransient:false})}
  catch { /* The sign-in form still works with its default copy. */ }
})
const email = ref(''); const busy = ref(false); const sent = ref(false); const error = ref('')
async function send(event: SubmitEvent) {
  if (busy.value) return
  email.value = String(new FormData(event.currentTarget as HTMLFormElement).get('email') ?? email.value).trim()
  busy.value = true; error.value = ''
  try {
    await request('/auth/request-link', { email: email.value, purpose: props.admin ? 'admin' : 'recipient', returnPath: typeof route.query.returnPath === 'string' ? route.query.returnPath : '/' })
    sent.value = true
  } catch (e) { error.value = errorMessage(e) } finally { busy.value = false }
}
</script>
<template>
  <div class="day-hero"><p class="eyebrow">Welcome to DayDropCal</p><h1>{{ admin ? 'Administrator sign in' : 'Sign in' }}</h1></div>
  <section class="story">
    <article class="block">
      <h2>{{ sent ? 'Check your inbox' : admin ? 'A little magic to get started' : welcome.heading }}</h2>
      <p v-if="sent" role="status">If that email is allowed, a sign-in link is on its way. Open it within 15 minutes.</p>
      <form v-else @submit.prevent="send" class="challenge">
        <p class="welcome-message">{{ admin ? "Enter your email address to receive a one-time sign-in link. No password needed." : welcome.message }}</p>
        <label class="input-label" for="signin-email">Email address<input id="signin-email" name="email" type="email" v-model="email" autocomplete="email" inputmode="email" autocapitalize="none" autocorrect="off" spellcheck="false" enterkeyhint="go" required maxlength="254" /></label>
        <button class="primary" :disabled="busy" type="submit">{{ busy ? 'Sending…' : 'Email me a sign-in link' }}</button>
      </form>
      <p v-if="error" role="alert">{{ error }}</p>
    </article>
    <p v-if="!sent" class="login-other"><RouterLink :to="admin ? '/login' : '/admin/login'">{{ admin ? 'Recipient sign in' : 'Administrator sign in' }}</RouterLink></p>
  </section>
</template>
