<script setup lang="ts">
import { ref } from 'vue'
import { registerSW } from 'virtual:pwa-register'

const updateAvailable = ref(false)
const updateSW = import.meta.env.PROD ? registerSW({
  immediate: true,
  onNeedRefresh() { updateAvailable.value = true }
}) : undefined
</script>
<template>
  <div class="shell">
    <header class="site-header">
      <RouterLink to="/" class="wordmark"><img src="/icon.svg" alt="" width="38" height="38"/><span>Countdown <span class="wordmark-accent">Calendar</span></span></RouterLink>
      <RouterLink to="/settings" class="settings" aria-label="Settings and installation">⚙ <span>Settings</span></RouterLink>
    </header>
    <div v-if="updateAvailable" class="notice" role="status">An update is ready. Finish your activity, then <button class="primary" @click="updateSW?.(true)">Update calendar</button></div>
    <main id="main"><RouterView :key="$route.fullPath" /></main>
    <footer>Made for moments that matter. <span>✦</span> <a href="https://github.com/harder-labs/countdown-calendar">Open source</a></footer>
  </div>
</template>
