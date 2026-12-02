<script setup lang="ts">
import { computed } from 'vue'
import { marked } from 'marked'
import PublicNav from '../components/PublicNav.vue'
import setup from '../docs/setup.md?raw'
import aiSetup from '../docs/ai-setup.md?raw'
import createCalendar from '../docs/create-calendar.md?raw'
import contentTypes from '../docs/content-types.md?raw'
const props = defineProps<{ guide: 'setup' | 'ai-setup' | 'create-calendar' | 'content-types' }>()
const guides = { setup, 'ai-setup': aiSetup, 'create-calendar': createCalendar, 'content-types': contentTypes }
// These are trusted, checked-in static documentation files, never recipient input.
const html = computed(() => marked.parse(guides[props.guide], { async: false }))
</script>
<template>
  <PublicNav />
  <article class="guide-content" v-html="html"></article>
  <PublicNav />
</template>
