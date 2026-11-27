<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { request, errorMessage } from '../api'
const router = useRouter()
const fragment = new URLSearchParams(window.location.hash.slice(1))
const token = ref(fragment.get('token') ?? '')
const purpose = fragment.get('purpose') === 'admin' ? 'admin' : 'recipient'
// The bearer token must not remain in browser history or reach the server as a URL.
window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search)
const busy = ref(false); const error = ref('')
async function confirm() {
  busy.value = true; error.value = ''
  try {
    const result = await request<{role: string; returnPath: string}>('/auth/exchange', { token: token.value, purpose })
    token.value = ''
    await router.replace(result.returnPath)
  } catch (e) { error.value = errorMessage(e) } finally { busy.value = false }
}
</script>
<template>
  <div class="day-hero"><p class="eyebrow">Your private calendar awaits</p><h1>Confirm sign in</h1></div>
  <section class="story"><article class="block">
    <p v-if="token">Tap below to sign in on this device.</p>
    <p v-else>This sign-in link is missing or has already been used.</p>
    <button v-if="token" class="primary" :disabled="busy" @click="confirm">{{ busy ? 'Signing in…' : 'Sign in to Countdown Calendar' }}</button>
    <p v-if="error" role="alert">{{ error }}</p>
    <p><RouterLink :to="purpose === 'admin' ? '/admin/login' : '/login'">Request a new sign-in link</RouterLink></p>
  </article></section>
</template>
