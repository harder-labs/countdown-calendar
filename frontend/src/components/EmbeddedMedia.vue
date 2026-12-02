<script setup lang="ts">
import { computed, ref, watch } from 'vue'
const props = defineProps<{ type:'video'|'spotify'; label:string; url:string; provider:string; embedUrl?:string }>()
const loaded = ref(false); const error = ref('')
watch(() => props.url, () => { loaded.value = false; error.value = '' })
const playLabel = computed(() => props.type === 'spotify' ? 'Load Spotify player' : 'Load video player')
</script>

<template>
  <section class="embedded-media" :class="{ 'spotify-media': type === 'spotify' }" :aria-label="label">
    <p class="eyebrow">{{ type === 'spotify' ? '♫ A song for you' : '▶ A video for you' }}</p>
    <h2>{{ label }}</h2>
    <p class="muted small">Hosted by {{ provider === 'Video file' ? 'an external video host' : provider }}. The player connects to that service only when you load it.</p>
    <div class="player-controls">
      <button v-if="!loaded" class="primary media-load" type="button" @click="loaded=true;error=''">{{ playLabel }}</button>
      <button v-else class="secondary media-load" type="button" @click="loaded=false;error=''">Close player</button>
      <a class="secondary media-external" :href="url" target="_blank" rel="noopener noreferrer">{{ provider === 'Video file' ? 'Open video file' : 'Open on ' + provider }} ↗</a>
    </div>
    <p v-if="type==='spotify'" class="spotify-narrow muted small">This screen is too narrow for the Spotify player. Use the link to listen.</p>
    <div v-if="loaded" class="media-player">
      <iframe v-if="embedUrl" :src="embedUrl" :title="label + ' — ' + provider" :class="type==='spotify' ? 'spotify-frame' : 'video-frame'" referrerpolicy="strict-origin-when-cross-origin" loading="lazy" allow="encrypted-media; fullscreen; picture-in-picture; clipboard-write" allowfullscreen></iframe>
      <video v-else :src="url" class="native-video" :aria-label="label" controls playsinline preload="metadata" @error="error='This video could not be loaded. Try opening the file directly.'">Your browser cannot play this video. Use the video link above.</video>
    </div>
    <p v-if="error" role="alert">{{error}}</p>
    <p v-if="type==='spotify'" class="muted small">Playback depends on Spotify availability, region and account. Open the track in Spotify for the full experience.</p>
  </section>
</template>
