<script setup lang="ts">
import { computed, ref, watch, onMounted, onUnmounted } from 'vue'
const props = defineProps<{
  type:'video'|'spotify'; label:string; url:string; provider:string; embedUrl?:string
  autoPlay?:boolean; completed?:boolean; hasReward?:boolean; busy?:boolean
}>()
const emit = defineEmits<{started:[]}>()
const loaded = ref(!!props.autoPlay)
const externalOpened = ref(false)
const error = ref('')
const frame = ref<HTMLIFrameElement>()
const section = ref<HTMLElement>()
const embedAllowed = ref(props.type !== 'spotify')
let resizeObserver: ResizeObserver | undefined
let handshake: ReturnType<typeof setInterval> | undefined
let handshakeCount = 0
let reported = false
let spotifyRequested = false
const needsStart = computed(() => props.type==='video' && props.hasReward && !props.completed)
const frameUrl = computed(() => {
  if (!props.embedUrl) return undefined
  const url = new URL(props.embedUrl)
  if (props.autoPlay) url.searchParams.set('autoplay','1')
  if (props.provider==='YouTube') {
    url.searchParams.set('playsinline','1')
    if (props.hasReward) {
      url.searchParams.set('enablejsapi','1')
      url.searchParams.set('origin',window.location.origin)
    }
  }
  return url.toString()
})
const playLabel = computed(() => props.type === 'spotify' ? 'Load Spotify player' : 'Load video player')
function stopHandshake() { if(handshake!==undefined) clearInterval(handshake); handshake=undefined }
function resetPlayer() { stopHandshake(); reported=false; spotifyRequested=false; error.value=''; externalOpened.value=false }
watch(() => props.url, () => { resetPlayer(); loaded.value=!!props.autoPlay })
function closePlayer() { loaded.value=false; resetPlayer() }
function start() {
  if (needsStart.value && !reported) { reported=true; emit('started') }
}
function confirmStarted() { if(needsStart.value) emit('started') }
// Communicate only with the known provider's iframe, never arbitrary windows.
// The provider protocols are best-effort: no third-party scripts run in the
// calendar's origin, and blocked embeds retain an explicit continue option.
function post(message:object, stringify=false) {
  if (!frame.value?.contentWindow || !props.embedUrl) return
  frame.value.contentWindow.postMessage(stringify?JSON.stringify(message):message,new URL(props.embedUrl).origin)
}
function subscribe() {
  if(props.provider==='YouTube' && needsStart.value) {
    post({event:'listening'},true)
    post({event:'command',func:'addEventListener',args:['onStateChange']},true)
  } else if(props.provider==='Vimeo' && needsStart.value) {
    post({method:'ping'})
    post({method:'addEventListener',value:'playing'})
  }
}
function frameLoaded() {
  if(!needsStart.value) return
  stopHandshake()
  handshakeCount=0
  subscribe()
  handshake=setInterval(()=>{
    if(++handshakeCount>=20 || !needsStart.value || reported) { stopHandshake(); return }
    subscribe()
  },500)
}
function received(event:MessageEvent) {
  if (!loaded.value || !props.embedUrl || event.source!==frame.value?.contentWindow || event.origin!==new URL(props.embedUrl).origin) return
  let data=event.data
  if(typeof data==='string') {
    if(data.length>100_000) return
    try { data=JSON.parse(data) } catch { return }
  }
  if(!data || typeof data!=='object') return
  if(props.provider==='YouTube') {
    if(data.event==='onStateChange' && data.info===1 || (data.event==='infoDelivery'||data.event==='initialDelivery') && data.info?.playerState===1) { stopHandshake(); start() }
  } else if(props.provider==='Vimeo') {
    if(data.event==='ready' || data.method==='ping') post({method:'addEventListener',value:'playing'})
    if(data.event==='playing') { stopHandshake(); start() }
  } else if(props.provider==='Spotify' && data.type==='ready') {
    post({command:'load_complete_ack'})
    if(props.autoPlay && !spotifyRequested) {
      spotifyRequested=true
      post({command:'play'})
    }
  }
}
function measure() {
  if (props.type !== 'spotify') return
  embedAllowed.value = (section.value?.clientWidth ?? 0) >= 280
  if (!embedAllowed.value) spotifyRequested=false
}
onMounted(()=>{
  window.addEventListener('message',received)
  if(props.type==='spotify' && section.value) {
    measure()
    if(typeof ResizeObserver!=='undefined') {
      resizeObserver=new ResizeObserver(measure)
      resizeObserver.observe(section.value)
    }
  }
})
onUnmounted(()=>{stopHandshake();resizeObserver?.disconnect();window.removeEventListener('message',received)})
</script>

<template>
  <section ref="section" class="embedded-media" :class="{ 'spotify-media': type === 'spotify' }" :aria-label="label">
    <p class="eyebrow">{{ type === 'spotify' ? '♫ A song for you' : '▶ A video for you' }}</p>
    <h2>{{ label }}</h2>
    <p class="muted small">Hosted by {{ provider === 'Video file' ? 'an external video host' : provider }}. {{autoPlay?'The player loads automatically and tries to play. Tap Play if your browser blocks it.':'The player connects to that service only when you load it.'}}</p>
    <div class="player-controls">
      <button v-if="!loaded" class="primary media-load" type="button" @click="loaded=true;error=''">{{ playLabel }}</button>
      <button v-else class="secondary media-load" type="button" @click="closePlayer">Close player</button>
      <a class="secondary media-external" :href="url" target="_blank" rel="noopener noreferrer" @click="externalOpened=true">{{ provider === 'Video file' ? 'Open video file' : 'Open on ' + provider }} ↗</a>
    </div>
    <p v-if="type==='spotify'" class="spotify-narrow muted small">This screen is too narrow for the Spotify player. Use the link to listen.</p>
    <div v-if="loaded && embedAllowed" class="media-player">
      <iframe v-if="frameUrl" ref="frame" :src="frameUrl" :title="label + ' — ' + provider" :class="type==='spotify' ? 'spotify-frame' : 'video-frame'" referrerpolicy="strict-origin-when-cross-origin" :loading="autoPlay?'eager':'lazy'" allow="autoplay; encrypted-media; fullscreen; picture-in-picture; clipboard-write" allowfullscreen @load="frameLoaded"></iframe>
      <video v-else :src="url" class="native-video" :aria-label="label" controls playsinline :autoplay="!!autoPlay" preload="metadata" @playing="start" @error="error='This video could not be loaded. Try opening the file directly.'">Your browser cannot play this video. Use the video link above.</video>
    </div>
    <p v-if="error" role="alert">{{error}}</p>
    <div v-if="needsStart" class="media-reveal">
      <p class="muted small">There is another surprise after this video starts playing.</p>
      <details v-if="externalOpened || (loaded && (embedUrl || error))">
        <summary>Playback not detected?</summary>
        <button type="button" class="secondary" :disabled="busy" @click="confirmStarted">Continue after playing</button>
      </details>
    </div>
    <p v-if="type==='spotify'" class="muted small">Playback depends on Spotify availability, region and account. Open the track in Spotify for the full experience.</p>
  </section>
</template>
