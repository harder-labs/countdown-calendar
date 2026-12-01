<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import type { VisiblePhoto } from '../api'
const props = defineProps<{ photos: VisiblePhoto[] }>()
const index = ref(0)
const current = computed(() => props.photos[index.value])
watch(() => props.photos.length, length => { index.value = Math.min(index.value, Math.max(0, length - 1)) })
</script>
<template>
  <section v-if="current" class="photo-gallery" aria-label="Photo slideshow">
    <figure class="photo-figure">
      <img :key="current.url" :src="current.url" :alt="current.alt" class="recipient-photo" loading="lazy"/>
      <figcaption v-if="current.caption" aria-live="polite">{{ current.caption }}</figcaption>
    </figure>
    <div v-if="photos.length > 1" class="gallery-controls">
      <button type="button" class="secondary" :disabled="index === 0" aria-label="Previous photo" @click="index--">← Previous</button>
      <span role="status">Photo {{ index + 1 }} of {{ photos.length }}</span>
      <button type="button" class="secondary" :disabled="index === photos.length - 1" aria-label="Next photo" @click="index++">Next →</button>
    </div>
  </section>
</template>
