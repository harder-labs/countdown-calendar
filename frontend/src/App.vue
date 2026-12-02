<script setup lang="ts">
import { inject, ref } from 'vue'
const updateAvailable = inject('updateAvailable', ref(false))
const updateSW = inject<() => void>('updateSW', () => {})
</script>
<template>
  <div class="shell">
    <header class="site-header">
      <RouterLink to="/" class="wordmark"><img src="/icon-192.png" alt="" width="48" height="48"/><span>Day <span class="wordmark-accent">Drop Cal</span></span></RouterLink>
      <RouterLink to="/settings" class="settings" aria-label="Settings and installation">⚙ <span>Settings</span></RouterLink>
    </header>
    <div v-if="updateAvailable" class="notice" role="status">An update is ready. Finish your activity, then <button class="primary" @click="updateSW?.()">Update calendar</button></div>
    <main id="main" tabindex="-1"><RouterView :key="$route.fullPath" /></main>
    <footer>Made with love by <a href="https://harder.dev/">Harder Labs</a> <span>✦</span> <a href="https://github.com/harder-labs/daydropcal">Open source</a></footer>
  </div>
</template>
