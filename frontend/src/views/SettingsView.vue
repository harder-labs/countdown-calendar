<script setup lang="ts">
import { ref } from 'vue'
import { request, errorMessage } from '../api'
const feedback = ref(''); const busy = ref(false)
async function reset() { busy.value = true; try { await request('/demo/reset', {}); feedback.value = 'Demo progress cleared.' } catch (e) { feedback.value = errorMessage(e) } finally { busy.value = false } }
</script>
<template>
  <RouterLink to="/" class="back">← Calendar</RouterLink>
  <div class="day-hero"><p class="eyebrow">Make it yours</p><h1>Settings</h1></div>
  <section class="story">
    <article class="block"><p class="eyebrow">On your phone</p><h2>Install Countdown Calendar</h2><h3>iPhone and iPad</h3><ol><li>Open this calendar in Safari.</li><li>Tap Share, then Add to Home Screen.</li></ol><h3>Android</h3><ol><li>Open this calendar in Chrome or another compatible browser.</li><li>Open the browser menu and choose Install app or Add to Home screen, if available.</li></ol><p>Open the new Countdown icon whenever you want a little joy. You'll need internet access to open doors and save answers.</p></article>
    <article class="block"><h2>Demo progress</h2><p>Your fictional demo progress is temporary, saved for this browser for up to 24 hours. This demo never sends reminders or real gifts.</p><button class="primary" :disabled="busy" @click="reset">Reset demo progress</button><p role="status">{{ feedback }}</p></article>
  </section>
</template>
