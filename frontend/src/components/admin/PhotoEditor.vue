<script setup lang="ts">
import { ref } from 'vue'
import { ApiError, errorMessage } from '../../api'
export interface PhotoInput { mediaId: string; alt: string; caption?: string | null }
const photo = defineModel<PhotoInput>({required: true})
const props = defineProps<{ disabled?: boolean }>()
const busy = ref(false); const error = ref('')
async function encode(file: File): Promise<Blob> {
  if (!file.type.startsWith('image/') || file.size > 20 * 1024 * 1024) throw new Error('Choose a photo smaller than 20 MB.')
  const bitmap = await createImageBitmap(file)
  try {
    const scale = Math.min(1, 1800 / Math.max(bitmap.width, bitmap.height))
    const canvas = document.createElement('canvas')
    canvas.width = Math.max(1, Math.round(bitmap.width * scale)); canvas.height = Math.max(1, Math.round(bitmap.height * scale))
    const ctx = canvas.getContext('2d')
    if (!ctx) throw new Error('This browser cannot resize the photo.')
    ctx.fillStyle = '#ffffff'; ctx.fillRect(0,0,canvas.width,canvas.height)
    ctx.drawImage(bitmap, 0, 0, canvas.width, canvas.height)
    return await new Promise<Blob>((resolve, reject) => canvas.toBlob(b => b ? resolve(b) : reject(new Error('Could not encode the photo.')), 'image/jpeg', 0.88))
  } finally { bitmap.close() }
}
async function upload(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]; input.value = ''
  if (!file) return
  busy.value = true; error.value = ''
  try {
    const blob = await encode(file)
    const response = await fetch('/api/admin/media', { method:'POST', credentials:'same-origin', cache:'no-store', headers:{'Content-Type':blob.type,'X-Countdown-Request':'1'}, body:blob })
    if (!response.ok) { const problem = await response.json().catch(() => ({})); throw new ApiError(problem.detail || 'Photo upload failed.', response.status) }
    const result = await response.json()
    photo.value = {...photo.value, mediaId: result.mediaId}
  } catch (e) { error.value = errorMessage(e) } finally { busy.value = false }
}
</script>
<template>
  <div class="photo-editor">
    <img v-if="photo.mediaId" :src="'/api/admin/media/' + photo.mediaId" :alt="photo.alt || 'Uploaded photo preview'" class="admin-photo" loading="lazy" />
    <label class="input-label">{{ busy ? 'Uploading…' : 'Choose or replace photo' }}<input type="file" accept="image/*" :disabled="props.disabled || busy" @change="upload"/></label>
    <label class="input-label">Photo description<input v-model="photo.alt" maxlength="300" placeholder="Describe the photo for someone who cannot see it" :disabled="props.disabled"/></label>
    <p class="muted small">A short description helps people using screen readers.</p>
    <label class="input-label">Caption (optional)<input v-model="photo.caption" maxlength="1000" :disabled="props.disabled"/></label>
    <p v-if="error" role="alert">{{ error }}</p>
  </div>
</template>
