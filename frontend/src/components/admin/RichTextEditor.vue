<script setup lang="ts">
import { computed, ref, nextTick } from 'vue'
const text = defineModel<string>('text', { required: true })
const format = defineModel<string | null>('format')
const props = defineProps<{ label: string; disabled?: boolean }>()
const selectedFormat = computed({ get: () => format.value === 'markdown' ? 'markdown' : 'plain', set: value => { format.value = value === 'markdown' ? 'markdown' : null } })
const area = ref<HTMLTextAreaElement>()
function decorate(before: string, after = '') {
  const el = area.value
  if (!el) return
  format.value = 'markdown'
  const start = el.selectionStart; const end = el.selectionEnd
  const selection = text.value.slice(start, end) || 'text'
  text.value = text.value.slice(0, start) + before + selection + after + text.value.slice(end)
  void nextTick(() => { el.focus(); el.setSelectionRange(start + before.length, start + before.length + selection.length) })
}
</script>
<template>
  <div class="rich-editor">
    <label class="input-label">Formatting<select v-model="selectedFormat" :disabled="props.disabled"><option value="plain">Plain text</option><option value="markdown">Rich text</option></select></label>
    <div class="editor-toolbar" v-if="format === 'markdown'" aria-label="Text formatting">
      <button type="button" class="secondary" :disabled="props.disabled" @click="decorate('**','**')"><strong>Bold</strong></button>
      <button type="button" class="secondary" :disabled="props.disabled" @click="decorate('*','*')"><em>Italic</em></button>
      <button type="button" class="secondary" :disabled="props.disabled" @click="decorate('\n## ')">Heading</button>
      <button type="button" class="secondary" :disabled="props.disabled" @click="decorate('\n- ')">List</button>
      <button type="button" class="secondary" :disabled="props.disabled" @click="decorate('\n> ')">Quote</button>
    </div>
    <label class="input-label">{{ label }}<textarea ref="area" v-model="text" rows="5" maxlength="8000" :disabled="props.disabled"/></label>
    <p v-if="format === 'markdown'" class="muted small">Formatting is rendered in the calendar preview. Use a separate link or photo block for those items.</p>
  </div>
</template>
