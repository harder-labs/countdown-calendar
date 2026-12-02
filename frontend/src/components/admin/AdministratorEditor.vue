<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import { ApiError, errorMessage, request } from '../../api'
interface Administrator {id:string;email:string;displayName:string;active:boolean;isOwner:boolean}
const emit=defineEmits<{unauthorized:[]}>()
const administrators=ref<Administrator[]>([])
const input=reactive({displayName:'',email:''})
const loading=ref(true),busy=ref(false),error=ref(''),feedback=ref('')
function handle(e:unknown){
  if(e instanceof ApiError&&e.status===401)emit('unauthorized')
  else error.value=errorMessage(e)
}
async function load(){
  loading.value=true;error.value='';feedback.value=''
  try{administrators.value=await request<Administrator[]>('/admin/administrators')}
  catch(e){handle(e)}
  finally{loading.value=false}
}
async function create(event:SubmitEvent){
  if(busy.value)return
  const form=new FormData(event.currentTarget as HTMLFormElement)
  busy.value=true;error.value='';feedback.value=''
  try{
    const added=await request<Administrator>('/admin/administrators',{email:String(form.get('email')??input.email).trim(),displayName:String(form.get('displayName')??input.displayName).trim()})
    administrators.value=[...administrators.value,added]
    input.email='';input.displayName=''
    feedback.value='Administrator added. Share the sign-in link below.'
  }catch(e){handle(e)}finally{busy.value=false}
}
async function access(a:Administrator){
  if(busy.value||a.isOwner)return
  if(a.active&&!window.confirm('Remove this administrator’s access and sign them out on every device?'))return
  busy.value=true;error.value='';feedback.value=''
  try{
    const updated=await request<Administrator>('/admin/administrators/'+a.id+'/access',{active:!a.active},'PUT')
    administrators.value=administrators.value.map(x=>x.id===updated.id?updated:x)
    feedback.value=updated.active?'Administrator access restored.':'Administrator access removed.'
  }catch(e){handle(e)}finally{busy.value=false}
}
async function copyLink(){
  try{await navigator.clipboard.writeText(location.origin+'/admin/login');feedback.value='Administrator sign-in link copied.'}
  catch{error.value='Copy the administrator sign-in address manually.'}
}
onMounted(load)
</script>
<template>
  <article class="block">
    <h2>Administrators</h2>
    <p>Invite another person to help manage your calendars. Each administrator signs in using their own email address. Only the owner can manage administrator access.</p>
    <form class="admin-fields" @submit.prevent="create">
      <label class="input-label">Display name<input v-model="input.displayName" name="displayName" autocomplete="name" maxlength="100" required :disabled="busy"/></label>
      <label class="input-label">Email address<input v-model="input.email" name="email" type="email" autocomplete="email" inputmode="email" autocapitalize="none" maxlength="254" required :disabled="busy"/></label>
      <button type="submit" class="primary" :disabled="busy||loading">Add administrator</button>
    </form>
    <p class="muted small">Share this link privately with the new administrator: they request their own sign-in email.</p>
    <div class="editor-toolbar"><a href="/admin/login" class="secondary media-external" target="_blank" rel="noopener">Administrator sign-in ↗</a><button class="secondary" type="button" @click="copyLink">Copy sign-in link</button></div>
    <p v-if="error" role="alert" class="editor-error">{{error}}</p>
    <p v-if="feedback" role="status" class="success">{{feedback}}</p>
    <p v-if="loading" role="status">Loading administrators…</p>
    <div v-else class="administrator-list">
      <div v-for="a in administrators" :key="a.id" class="administrator-row">
        <div><strong>{{a.displayName}} <small v-if="a.isOwner">· Owner</small></strong><p class="muted small">{{a.email}}</p><small>{{a.active?'Access enabled':'Access removed'}}</small></div>
        <button v-if="!a.isOwner" class="secondary" type="button" :disabled="busy" @click="access(a)">{{a.active?'Remove access':'Restore access'}}</button>
      </div>
    </div>
    <button type="button" class="secondary" :disabled="loading||busy" @click="load">Refresh administrators</button>
  </article>
</template>
