<script setup lang="ts">
import { ref } from 'vue'
defineProps<{ still: string; animation: string; alt: string; caption: string }>()
const playing = ref(false)
</script>
<template>
  <figure class="demo-animation">
    <img :src="playing ? animation : still" :alt="alt" loading="lazy" />
    <figcaption>{{ caption }} <button type="button" class="secondary" :aria-pressed="playing" @click="playing = !playing">{{ playing ? 'Stop animation' : 'Play animation' }}</button></figcaption>
  </figure>
</template>
