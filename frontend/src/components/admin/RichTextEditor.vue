<script setup lang="ts">
import { computed, ref, nextTick, onUnmounted } from 'vue'
import { request, errorMessage } from '../../api'
const text = defineModel<string>('text', { required: true })
const format = defineModel<string | null>('format')
const props = defineProps<{ label: string; disabled?: boolean; invitation?: boolean }>()
const tab = ref<'write'|'preview'>('write')
const area = ref<HTMLTextAreaElement>()
const html = ref('')
const loading = ref(false)
const error = ref('')
let controller: AbortController | undefined
let cached: string | undefined
const selectedFormat = computed({ get: () => format.value === 'markdown' ? 'markdown' : 'plain', set: value => {
  showWrite()
  format.value = value === 'markdown' ? 'markdown' : null
} })
function showWrite() {
  controller?.abort()
  controller = undefined
  loading.value = false
  error.value = ''
  tab.value = 'write'
}
async function showPreview() {
  tab.value = 'preview'
  if (format.value !== 'markdown' || cached === text.value) return
  controller?.abort()
  const active = new AbortController()
  controller = active
  loading.value = true
  error.value = ''
  const value = text.value
  const timer = setTimeout(() => active.abort(), 10000)
  try {
    // Render only this message with the same sanitizer as the recipient calendar.
    const result = await request<{html:string}>('/admin/format-preview', {text:value, ...(props.invitation ? {invitation:true} : {})}, 'POST', {signal:active.signal})
    if (controller === active) { html.value = result.html; cached = value }
  } catch (e) {
    if (controller === active) error.value = active.signal.aborted ? 'Preview timed out. Your text is still here.' : errorMessage(e)
  } finally {
    clearTimeout(timer)
    if (controller === active) { controller = undefined; loading.value = false }
  }
}
function replaceSelection(transform: (selection:string) => {value:string; start:number; end:number}) {
  const el = area.value
  if (!el || props.disabled) return
  const start = el.selectionStart, end = el.selectionEnd
  const selected = text.value.slice(start, end)
  const replacement = transform(selected)
  if (text.value.length - selected.length + replacement.value.length > 8000) return
  format.value = 'markdown'
  text.value = text.value.slice(0,start) + replacement.value + text.value.slice(end)
  void nextTick(() => { el.focus(); el.setSelectionRange(start+replacement.start,start+replacement.end) })
}
function wrap(before:string, after:string, placeholder='text') {
  replaceSelection(selection => {
    const value = selection || placeholder
    return {value:before+value+after,start:before.length,end:before.length+value.length}
  })
}
function lines(prefix:string, numbered=false) {
  const start = area.value?.selectionStart ?? 0
  const needsNewline = start > 0 && text.value[start-1] !== '\n'
  replaceSelection(selection => {
    const value = (needsNewline?'\n':'') + (selection || 'text').split('\n').map((line,index)=>(numbered ? String(index+1)+'. ' : prefix)+line).join('\n')
    return {value,start:(needsNewline?1:0)+(numbered?3:prefix.length),end:value.length}
  })
}
function shortcut(event:KeyboardEvent) {
  if (format.value !== 'markdown' || !(event.metaKey || event.ctrlKey) || event.altKey) return
  if (event.key.toLowerCase()==='b') { event.preventDefault(); wrap('**','**') }
  if (event.key.toLowerCase()==='i') { event.preventDefault(); wrap('*','*') }
}
onUnmounted(()=>controller?.abort())
</script>
<template>
  <div class="rich-editor">
    <label class="input-label">Text style<select v-model="selectedFormat" :disabled="props.disabled"><option value="plain">Plain text</option><option value="markdown">Formatted text (Markdown)</option></select></label>
    <div class="rich-editor-box">
      <div class="rich-editor-tabs" role="group" :aria-label="label + ' editor mode'">
        <button type="button" :aria-pressed="tab==='write'" @click="showWrite">Write</button>
        <button type="button" :aria-pressed="tab==='preview'" @click="showPreview">Preview</button>
      </div>
      <div v-if="tab==='write'">
        <div class="rich-tools" v-if="format === 'markdown'" aria-label="Text formatting">
          <button type="button" class="secondary" title="Bold (Ctrl/Cmd+B)" :disabled="props.disabled" @click="wrap('**','**')"><strong>Bold</strong></button>
          <button type="button" class="secondary" title="Italic (Ctrl/Cmd+I)" :disabled="props.disabled" @click="wrap('*','*')"><em>Italic</em></button>
          <button type="button" class="secondary" :disabled="props.disabled" @click="lines('## ')">Heading</button>
          <button type="button" class="secondary" :disabled="props.disabled" @click="lines('- ')">List</button>
          <button type="button" class="secondary" :disabled="props.disabled" @click="lines('',true)">Numbered list</button>
          <button type="button" class="secondary" :disabled="props.disabled" @click="lines('> ')">Quote</button>
          <button type="button" class="secondary" :disabled="props.disabled" @click="wrap('`','`','code')">Code</button>
        </div>
        <label class="input-label rich-editor-field">{{ label }}<textarea ref="area" v-model="text" rows="6" maxlength="8000" :disabled="props.disabled" @keydown="shortcut"/></label>
      </div>
      <div v-else class="rich-editor-preview" :aria-label="label + ' preview'">
        <p v-if="loading" class="muted small" role="status">Preparing preview…</p>
        <p v-else-if="error" class="editor-error" role="alert">{{error}} <button type="button" class="secondary" @click="showPreview">Try again</button></p>
        <p v-else-if="!text.trim()" class="muted">Nothing to preview yet.</p>
        <div v-else-if="format==='markdown'" class="rich-content" v-html="html"/>
        <p v-else class="message-text">{{text}}</p>
      </div>
    </div>
    <p v-if="format === 'markdown'" class="muted small">Use the toolbar or type Markdown. Preview shows exactly how the formatting will look. {{invitation ? 'Paste a website URL to include a clickable link in the invitation.' : 'Use separate photo and website link items for images and links.'}}</p>
  </div>
</template>
