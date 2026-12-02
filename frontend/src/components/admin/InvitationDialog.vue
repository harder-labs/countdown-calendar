<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { ApiError, request, errorMessage } from '../../api'
import RichTextEditor from './RichTextEditor.vue'

const props=defineProps<{ recipient:{id:string;email:string;displayName:string} }>()
const emit=defineEmits<{ close:[]; sent:[]; unauthorized:[] }>()
const dialog=ref<HTMLDialogElement>()
const subject=ref('Your Advent calendar is ready! 🎄')
const text=ref(`Hi ${props.recipient.displayName}!

I've made a special Advent calendar just for you! 🎄

There's a new surprise waiting for you each day.

Open your calendar here: ${location.origin}/

Sign in with your email address and follow the sign-in link you receive. You can save the calendar to your home screen and come back every day.

Enjoy your surprises!`)
const format=ref<string|null>('markdown')
const busy=ref(false)
const feedback=ref('')
const error=ref('')
let attempt:{signature:string;id:string}|undefined
function cancel() { if(!busy.value) {dialog.value?.close();emit('close')} }
async function copyInvitation() {
  error.value='';feedback.value=''
  try {await navigator.clipboard.writeText(text.value);feedback.value='Invitation copied.'}
  catch {error.value='Could not copy automatically. Select and copy the invitation from the Write tab.'}
}
async function send() {
  if(busy.value||!subject.value.trim()||!text.value.trim())return
  busy.value=true;error.value='';feedback.value=''
  const payload={subject:subject.value.trim(),text:text.value,format:format.value??null}
  const signature=JSON.stringify(payload)
  if(attempt?.signature!==signature)attempt={signature,id:crypto.randomUUID()}
  try {
    const result=await request<{state:string}>(`/admin/recipients/${props.recipient.id}/invitation`,{...payload,requestId:attempt.id},'POST',{retryTransient:true})
    if(result.state==='sent') {dialog.value?.close();emit('sent')}
    else error.value=result.state==='pending'?'Email submission could not be confirmed yet. Wait two minutes and try again without changing the invitation.':'The invitation could not be sent. Check your email configuration.'
  } catch(e) {
    if(e instanceof ApiError&&e.status===401)emit('unauthorized')
    else error.value=errorMessage(e)
  } finally {busy.value=false}
}
onMounted(()=>dialog.value?.showModal())
</script>
<template>
  <dialog ref="dialog" class="invitation-dialog" aria-labelledby="invitation-title" @cancel.prevent="cancel">
    <h2 id="invitation-title" tabindex="-1" autofocus>Send invitation</h2>
    <p class="muted small">To: {{ recipient.displayName }} · {{ recipient.email }}</p>
    <p class="muted small">Personalize this invitation before sending it, or copy the message to share yourself. The calendar link does not expire.</p>
    <label class="input-label">Email subject<input v-model="subject" :disabled="busy" maxlength="200" required/></label>
    <RichTextEditor v-model:text="text" v-model:format="format" label="Invitation message" :disabled="busy" invitation/>
    <p v-if="feedback" class="success" role="status">{{feedback}}</p>
    <p v-if="error" class="editor-error" role="alert">{{error}}</p>
    <div class="editor-toolbar invitation-actions">
      <button class="primary" type="button" :disabled="busy||!subject.trim()||!text.trim()" @click="send">{{busy?'Sending…':'Send Email'}}</button>
      <button class="secondary" type="button" :disabled="busy||!text.trim()" @click="copyInvitation">Copy Invitation</button>
      <button class="secondary" type="button" :disabled="busy" @click="cancel">Cancel</button>
    </div>
  </dialog>
</template>
