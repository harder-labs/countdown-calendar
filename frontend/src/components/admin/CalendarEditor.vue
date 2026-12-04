<script setup lang="ts">
import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue'
import { ApiError, request, errorMessage, type Day } from '../../api'
import RichTextEditor from './RichTextEditor.vue'
import PhotoEditor, { type PhotoInput } from './PhotoEditor.vue'
import PhotoGallery from '../PhotoGallery.vue'
import EmbeddedMedia from '../EmbeddedMedia.vue'
import { readAdminSession, removeAdminSession, writeAdminSession } from './admin-session'
import { draftChanges, mergeDraft, same } from './draft-merge'

type BlockType = 'message' | 'image' | 'gallery' | 'link' | 'video' | 'spotify' | 'trivia' | 'poll' | 'riddle' | 'gift' | 'email' | 'reveal'
type Choice = { id: string; label: string }
type Hint = { afterAttempts: number; text: string }
type Base = { id: string; type: BlockType; requires: string | null }
type Block = Base & (
  | {type:'message'; text:string;format?:string|null}
  | {type:'reveal'; text:string}
  | {type:'image';photo:PhotoInput}
  | {type:'gallery';photos:PhotoInput[]}
  | {type:'link';label:string;url:string}
  | {type:'video';label:string;url:string;autoPlay?:boolean}
  | {type:'spotify';label:string;url:string;autoPlay?:boolean}
  | {type:'trivia';prompt:string;choices:Choice[];correctChoiceId:string;maxAttempts:number;hints?:Hint[]|null}
  | {type:'poll';prompt:string;choices:Choice[]}
  | {type:'riddle';prompt:string;acceptedAnswers:string[];maxAttempts:number;hints?:Hint[]|null}
  | {type:'gift';brand:string;message:string;amount:string;giftRef:string}
  | {type:'email';subject:string;text:string;format?:string|null}
)
type Calendar = {recipientId:string;days:Record<string,{blocks:Block[]}>}
type Content = {season:{schemaVersion:number;year:number;calendars:Calendar[]};gifts:Record<string,{recipientId:string;date:string;blockId:string;code:string}>}
type DraftMetadata = {revision?:string;publishedRevision?:string;frozenDays:Record<string,number[]>}
type Snapshot = DraftMetadata & {content:Content}
type ProgressSummary = {openedDays:number;completedChallenges:number;sentEmails:number}
const props = defineProps<{ recipients:{id:string;displayName:string;isTest:boolean}[]; year:number; active:boolean }>()
const emit = defineEmits<{ unauthorized: [] }>()
const snapshot = ref<Snapshot>(); const draft = ref<Content>(); const dirty = ref(false)
const selected = ref(''); const day = ref(1); const newType = ref<BlockType>('message')
const cloneRecipient = ref(''); const cloneDay = ref(1)
const busy = ref(false); const error = ref(''); const feedback = ref('')
const preview = ref<Day>(); const completed = ref<string[]>([]); const sent = ref<string[]>([]); const startedVideos = ref<string[]>([])
const progress = ref<ProgressSummary>(); const progressBusy = ref(false)
const dragIndex = ref<number>()
const previewBusy = ref(false); const previewError = ref('')
let previewController: AbortController | undefined
let recoveryTimer: ReturnType<typeof setTimeout> | undefined
const recoveryStatus = ref('')
const concurrentNotice=ref('')
let checkingVersions=false
let checkTimer:ReturnType<typeof setInterval>|undefined
let lastCheck=0
let lastSaveRebased=false
let disposed=false
const recoveryKey = () => 'draft-' + props.year
const locationKey = () => 'location-' + props.year
type RecoveredDraft = { content: Content; revision: string | null; base?:Content; fullSave?:boolean }
type EditorLocation = { recipient: string; day: number; scrollY: number }
let restored = false
let recoveryEnabled = true
let fullSaveRequired = false
const types: {type:BlockType;label:string}[] = [
  {type:'message',label:'Message'}, {type:'image',label:'Photo'}, {type:'gallery',label:'Photo slideshow'},
  {type:'link',label:'Website link'}, {type:'video',label:'Video'}, {type:'spotify',label:'Spotify track'}, {type:'trivia',label:'Trivia question'}, {type:'poll',label:'Poll'},
  {type:'riddle',label:'Riddle'}, {type:'gift',label:'Gift card or code'}, {type:'email',label:'Email surprise'}, {type:'reveal',label:'Surprise reveal'}
]
const date = (n:number) => props.year + '-12-' + String(n).padStart(2,'0')
const id = () => crypto.randomUUID().replaceAll('-','')
const copy = <T,>(value:T):T => JSON.parse(JSON.stringify(value))
const current = computed(() => draft.value?.season.calendars.find(c => c.recipientId === selected.value))
const blocks = computed(() => current.value?.days[date(day.value)]?.blocks ?? [])
const frozen = computed(() => snapshot.value?.frozenDays[selected.value]?.includes(day.value) ?? false)
const allDays = Array.from({length:24},(_,i)=>i+1)
function fail(e:unknown) { if (e instanceof ApiError && e.status===401) emit('unauthorized'); else error.value=errorMessage(e) }
function discardRecovery() {
  clearTimeout(recoveryTimer)
  removeAdminSession(recoveryKey())
  recoveryStatus.value = ''
}
function persistRecovery() {
  clearTimeout(recoveryTimer)
  if (!recoveryEnabled || !dirty.value || !draft.value || !snapshot.value) return
  const recovered={content:draft.value,revision:snapshot.value.revision??null,fullSave:fullSaveRequired}
  const ok=writeAdminSession(recoveryKey(),{...recovered,base:snapshot.value.content})||writeAdminSession(recoveryKey(),recovered)
  recoveryStatus.value = ok ? recoveryStatus.value || 'Unsaved edits are kept in this browser tab. Save your draft for durable storage.' : 'Browser recovery storage is unavailable. Save your draft before leaving.'
}
function rememberLocation() {
  if (!restored || !recoveryEnabled) return
  const previous = readAdminSession<EditorLocation>(locationKey())
  writeAdminSession(locationKey(), { recipient: selected.value, day: day.value, scrollY: props.active ? window.scrollY : previous?.scrollY ?? 0 })
}
function checkpoint() { rememberLocation(); persistRecovery() }
function onVisibility() { if (document.visibilityState === 'hidden') checkpoint(); else void checkVersions() }
function clearPreview() {
  previewController?.abort()
  previewController = undefined
  previewBusy.value = false
  preview.value = undefined
  previewError.value = ''
}
function apply(s:Snapshot) {
  draft.value=copy(s.content)
  for(const c of draft.value.season.calendars)for(const d of Object.values(c.days))for(const b of d.blocks)b.requires??=null
  snapshot.value={...s,content:copy(draft.value)}
  fullSaveRequired=false
  concurrentNotice.value=''
  dirty.value=false
  discardRecovery()
  clearPreview()
}
async function load(initial = !restored) {
  if (!initial && dirty.value && !window.confirm('Discard unsaved draft changes?')) return
  busy.value=true; error.value=''; feedback.value=''
  try {
    const saved = await request<Snapshot>('/admin/season/draft')
    const recovered = initial ? readAdminSession<RecoveredDraft>(recoveryKey()) : undefined
    const location = initial ? readAdminSession<EditorLocation>(locationKey()) : undefined
    apply(saved)
    if (recovered?.content?.season?.year === props.year && Array.isArray(recovered.content.season.calendars)) {
      draft.value = recovered.content
      dirty.value = true
      const conflict = (saved.revision ?? null) !== recovered.revision
      if(conflict&&recovered.base&&!recovered.fullSave) {
        const merged=mergeDraft(recovered.base,recovered.content,snapshot.value!.content,saved.frozenDays)
        if(merged.content) {
          draft.value=merged.content
          dirty.value=!same(draft.value,snapshot.value!.content)
          recoveryStatus.value='Recovered your unsaved edits and merged other administrators’ non-overlapping changes.'
        }else{
          snapshot.value={...snapshot.value!,revision:recovered.revision??undefined,content:recovered.base}
          recoveryStatus.value='Recovered your edits. Another administrator changed the same items; save will check for conflicts.'
        }
      }else{
        snapshot.value={...snapshot.value!,revision:recovered.revision??undefined}
        fullSaveRequired=!!recovered.fullSave||conflict
        recoveryStatus.value=conflict
          ? 'Recovered unsaved edits; the shared draft has changed. Download a backup before reloading if saving reports a conflict.'
          : 'Recovered unsaved edits from this tab.'
      }
      persistRecovery()
    }
    if(initial) {
      selected.value = props.recipients.some(a => a.id === location?.recipient) ? location!.recipient : props.recipients[0]?.id ?? ''
      day.value = Number.isInteger(location?.day) && location!.day >= 1 && location!.day <= 24 ? location!.day : 1
    } else if (!props.recipients.some(a => a.id === selected.value)) selected.value = props.recipients[0]?.id ?? ''
    cloneRecipient.value ||= selected.value
    restored = true
    await nextTick()
    if(initial && props.active && location?.scrollY) requestAnimationFrame(() => window.scrollTo(0, location.scrollY))
  } catch(e){fail(e)} finally{busy.value=false}
}
function conflictMessage(conflicts:{recipientId?:string;day?:number;reason:string}[]) {
  const labels=conflicts.slice(0,4).map(c=>{
    const name=props.recipients.find(a=>a.id===c.recipientId)?.displayName
    return name&&c.day?name+' · December '+c.day:c.reason
  })
  return 'Another administrator changed '+labels.join(', ')+(conflicts.length>4?' and more':'')+'. Your edits are still here. Download a draft backup, reload the shared draft, and copy the conflicting content manually. Do not restore the whole backup over the shared draft.'
}
async function saveChanges(signal:AbortSignal):Promise<Snapshot> {
  const original=snapshot.value!
  let base=original.content, next=draft.value!, revision=original.revision??null
  const full=()=>request<Snapshot>('/admin/season/draft',{content:next,revision},'PUT',{signal,retryTransient:true})
  if(fullSaveRequired||!draftChanges(base,next))return full()
  for(let attempt=0;attempt<3;attempt++) {
    const changes=draftChanges(base,next)!
    try {
      const metadata=await request<DraftMetadata>('/admin/season/draft',{revision,...changes},'PATCH',{signal,retryTransient:true})
      return {...metadata,content:next}
    }catch(e) {
      if(!(e instanceof ApiError)||e.status!==409||signal.aborted)throw e
      const latest=await request<Snapshot>('/admin/season/draft',undefined,'GET',{signal,retryTransient:false})
      const merged=mergeDraft(base,next,latest.content,latest.frozenDays)
      if(!merged.content)throw new Error(conflictMessage(merged.conflicts))
      if(!same(next,latest.content))lastSaveRebased=true
      if(same(merged.content,latest.content))return latest
      base=latest.content;next=merged.content;revision=latest.revision??null
    }
  }
  throw new Error('The shared draft is changing rapidly. Your edits are still here; please try saving again.')
}
async function checkVersions() {
  if(disposed||!restored||!props.active||document.visibilityState!=='visible'||busy.value||checkingVersions||!snapshot.value||Date.now()-lastCheck<10000)return
  lastCheck=Date.now();checkingVersions=true
  try {
    const latest=await request<{revision?:string;publishedRevision?:string}>('/admin/season/versions',undefined,'GET',{retryTransient:false})
    const changed=(latest.revision??null)!==(snapshot.value.revision??null)||(latest.publishedRevision??null)!==(snapshot.value.publishedRevision??null)
    if(changed&&!busy.value&&props.active) {
      if(dirty.value) concurrentNotice.value='Another administrator saved changes. Non-overlapping edits will merge when you save; overlapping edits will be protected.'
      else {
        const before=snapshot.value
        const fresh=await request<Snapshot>('/admin/season/draft',undefined,'GET',{retryTransient:false})
        // Do not disable the editor or steal focus while loading. If the
        // administrator started editing or saving, preserve their work.
        if(!disposed&&props.active&&!busy.value&&!dirty.value&&snapshot.value===before) {
          apply(fresh);concurrentNotice.value='Updated to the latest shared draft.'
        }else if(!disposed&&dirty.value)concurrentNotice.value='Another administrator saved changes. Your unsaved edits will be checked when you save.'
      }
    }
  }catch(e){if(e instanceof ApiError&&e.status===401)emit('unauthorized')}
  finally{checkingVersions=false}
}
async function save():Promise<boolean> {
  if (!draft.value || busy.value) return false
  lastSaveRebased=false
  if (!dirty.value && snapshot.value?.revision) { feedback.value='Draft saved.';return true }
  persistRecovery()
  busy.value=true; error.value=''
  const controller = new AbortController()
  let timer: ReturnType<typeof setTimeout> | undefined
  const deadline = new Promise<never>((_, reject) => {
    timer = setTimeout(() => { controller.abort(); reject(new Error('Save timed out.')) }, 15000)
  })
  try {
    const saving = saveChanges(controller.signal)
    apply(await Promise.race([saving, deadline]))
    feedback.value=lastSaveRebased?'Draft saved. Other administrators’ non-overlapping changes were merged.':'Draft saved.'
    return true
  } catch(e) {
    if(controller.signal.aborted) error.value='Saving timed out. Your edits are still here. Try Save draft again when connected.'
    else if(e instanceof ApiError && e.status === 409) error.value='The shared draft has changed. Download your draft backup, reload, and manually copy your edits. Do not restore the whole backup over the shared draft.'
    else fail(e)
    return false
  } finally{clearTimeout(timer);busy.value=false}
}
async function publish(recipientId?:string) {
  const name=props.recipients.find(a=>a.id===recipientId)?.displayName
  const scope=recipientId ? "Publish only "+(name??'this recipient')+"’s calendar? Other recipients’ drafts will remain unpublished." : 'Publish all calendars so recipients can view their available doors?'
  if (busy.value || !window.confirm(scope+' Empty future doors can be filled later. You can update opened doors too. You may increase the maximum tries for a question; otherwise keep items that recipients have interacted with unchanged. New email surprises may be sent when published.')) return
  lastSaveRebased=false
  if ((dirty.value || !snapshot.value?.revision) && !await save()) return
  if(lastSaveRebased){lastSaveRebased=false;feedback.value='Draft merged. Review the shared draft, then click Publish again.';return}
  busy.value=true;error.value=''
  try {
    const metadata=await request<DraftMetadata>('/admin/season/publish?metadataOnly=true',{revision:snapshot.value?.revision??null,publishedRevision:snapshot.value?.publishedRevision??null,recipientId})
    apply({...metadata,content:draft.value!})
    feedback.value=recipientId ? 'Calendar published for '+(name??'this recipient')+'. Other recipients’ drafts were not published.' : 'Calendars published.'
  } catch(e){if(e instanceof ApiError&&e.status===409)error.value='Another administrator saved or published changes. Reload and review the shared draft before publishing.';else fail(e)} finally {busy.value=false}
}
async function discardSelectedDraft() {
  const recipientId=selected.value
  const name=props.recipients.find(a=>a.id===recipientId)?.displayName
  if(!recipientId || busy.value || !window.confirm('Discard only '+(name??'this recipient')+'’s unpublished calendar changes and restore their last published calendar? Other recipients’ edits will be kept. No published content or progress will change.'))return
  lastSaveRebased=false
  // Save other unsaved edits first, so restoring one recipient cannot lose them.
  if(dirty.value && !await save())return
  if(lastSaveRebased){feedback.value='Draft merged. Review the shared draft, then try discarding again.';return}
  busy.value=true;error.value=''
  try {
    apply(await request<Snapshot>('/admin/season/discard-recipient',{recipientId,revision:snapshot.value?.revision??null,publishedRevision:snapshot.value?.publishedRevision??null}))
    feedback.value='Unpublished changes discarded for '+(name??'this recipient')+'. Other calendars were not changed.'
  }catch(e){if(e instanceof ApiError&&e.status===409)error.value='The shared draft changed. Reload and try again.';else fail(e)}
  finally{busy.value=false}
}
function markCardInput(event:Event) {
  // Native selects and checkboxes update their v-model on change, not input.
  // Marking the draft on input can trigger a render before change fires and
  // reset the user's selection to the old model value.
  const target=event.target
  if(target instanceof HTMLSelectElement || target instanceof HTMLInputElement && ['checkbox','radio','file'].includes(target.type))return
  mark()
}
function mark() {
  dirty.value=true
  feedback.value=''
  clearPreview()
  clearTimeout(recoveryTimer)
  recoveryTimer = setTimeout(persistRecovery, 250)
}
function ensureCalendar() {
  if(!draft.value || !selected.value || current.value) return
  draft.value.season.calendars.push({recipientId:selected.value,days:Object.fromEntries(allDays.map(n=>[date(n),{blocks:[]}]))})
  mark()
}
const blankPhoto=():PhotoInput=>({mediaId:'',alt:'',caption:''})
const blankChoice=():Choice=>({id:id(),label:''})
function add() {
  if(!current.value || frozen.value || blocks.value.length>=40) return
  const base={id:id(),requires:null}
  let block:Block
  switch(newType.value){
    case 'message':block={...base,type:'message',text:'',format:'markdown'};break
    case 'reveal':block={...base,type:'reveal',text:''};break
    case 'image':block={...base,type:'image',photo:blankPhoto()};break
    case 'gallery':block={...base,type:'gallery',photos:[blankPhoto()]};break
    case 'link':block={...base,type:'link',label:'',url:'https://'};break
    case 'video':case 'spotify':block={...base,type:newType.value,label:'',url:'https://',autoPlay:false};break
    case 'trivia': {const choices=[blankChoice(),blankChoice()];block={...base,type:'trivia',prompt:'',choices,correctChoiceId:choices[0]!.id,maxAttempts:5,hints:[]};break}
    case 'poll':block={...base,type:'poll',prompt:'',choices:[blankChoice(),blankChoice()]};break
    case 'riddle':block={...base,type:'riddle',prompt:'',acceptedAnswers:[''],maxAttempts:5,hints:[]};break
    case 'gift':block={...base,type:'gift',brand:'',message:'',amount:'',giftRef:'gift-'+id()};break
    case 'email':block={...base,type:'email',subject:'',text:'',format:'markdown'};break
  }
  blocks.value.push(block);mark()
}
function remove(i:number) {
  const block=blocks.value[i]; if(!block || frozen.value || !draft.value)return
  if(blocks.value.some(b=>b.requires===block.id) && !window.confirm('Other items unlock after this one. Remove it? Choose new unlock conditions before publishing.'))return
  if(block.type==='gift')delete draft.value.gifts[block.giftRef]
  blocks.value.splice(i,1);mark()
}
function move(from:number,to:number) {
  if(frozen.value || from===to || to<0 || to>=blocks.value.length)return
  const block=blocks.value.splice(from,1)[0];if(block)blocks.value.splice(to,0,block);mark()
}
function duplicate(i:number) {
  if(frozen.value || blocks.value.length>=40 || !blocks.value[i])return
  const item=copy(blocks.value[i]!);item.id=id()
  if(item.type==='gift')item.giftRef='gift-'+id()
  blocks.value.splice(i+1,0,item);mark()
}
function clone() {
  if(!current.value || frozen.value || !draft.value)return
  const source=draft.value.season.calendars.find(c=>c.recipientId===cloneRecipient.value)?.days[date(cloneDay.value)]
  if(!source)return
  if(cloneRecipient.value===selected.value && cloneDay.value===day.value)return
  if(blocks.value.length && !window.confirm('Replace the selected day with a copy of the source day?'))return
  for(const block of blocks.value)if(block.type==='gift')delete draft.value.gifts[block.giftRef]
  const replacement=copy(source.blocks)
  for(const block of replacement)if(block.type==='gift')block.giftRef='gift-'+id()
  current.value.days[date(day.value)]={blocks:replacement};mark()
}
function cloneSeason() {
  if(!draft.value || !selected.value || cloneRecipient.value===selected.value)return
  const source=draft.value.season.calendars.find(c=>c.recipientId===cloneRecipient.value)
  if(!source || !window.confirm('Copy all editable days from the source calendar? Existing draft blocks on those days will be replaced; gift codes will not be copied.'))return
  ensureCalendar()
  if(!current.value)return
  for(const n of allDays) {
    if(snapshot.value?.frozenDays[selected.value]?.includes(n))continue
    for(const block of current.value.days[date(n)]?.blocks??[])if(block.type==='gift')delete draft.value.gifts[block.giftRef]
    const replacement=copy(source.days[date(n)]?.blocks??[])
    for(const block of replacement)if(block.type==='gift')block.giftRef='gift-'+id()
    current.value.days[date(n)]={blocks:replacement}
  }
  mark()
}
function fillEmpty() {
  if(!current.value || !draft.value)return
  if(!window.confirm('Fill all currently empty, unfrozen days with copies of this day? Gift codes will not be copied.'))return
  const source=copy(blocks.value)
  for(const n of allDays)if(n!==day.value && !snapshot.value?.frozenDays[selected.value]?.includes(n) && !current.value.days[date(n)]?.blocks.length){
    const replacement=copy(source);for(const block of replacement)if(block.type==='gift')block.giftRef='gift-'+id()
    current.value.days[date(n)]={blocks:replacement}
  }
  mark()
}
function prerequisites(i:number) { return blocks.value.slice(0,i).filter(b=>['trivia','poll','riddle','email','video'].includes(b.type)) }
function giftCode(block:Extract<Block,{type:'gift'}>) { return draft.value?.gifts[block.giftRef]?.code??'' }
function setGift(block:Extract<Block,{type:'gift'}>,event:Event) {
  if(!draft.value)return
  const code=(event.target as HTMLInputElement).value
  if(code)draft.value.gifts[block.giftRef]={recipientId:selected.value,date:date(day.value),blockId:block.id,code}
  else delete draft.value.gifts[block.giftRef]
  mark()
}
async function showPreview() {
  if (!blocks.value.length || previewBusy.value) return
  clearPreview()
  const controller = new AbortController()
  previewController = controller
  previewBusy.value=true
  const timer = setTimeout(() => {
    if (previewController !== controller) return
    previewController = undefined
    previewBusy.value = false
    previewError.value = 'Preview timed out. Your draft is still here. Please try again.'
    controller.abort()
  }, 10000)
  try {
    const result = await request<Day>('/admin/season/preview', {
      recipientId:selected.value, day:day.value, completed:completed.value, sentEmails:sent.value, startedVideos:startedVideos.value,
      definition:{blocks:blocks.value}
    }, 'POST', { signal:controller.signal, retryTransient:false })
    if (previewController === controller) preview.value = result
  } catch(e) {
    if (previewController !== controller) return
    if (controller.signal.aborted) previewError.value='Preview timed out. Your draft is still here. Please try again.'
    else if (e instanceof ApiError && e.status === 401) emit('unauthorized')
    else previewError.value=errorMessage(e)
  } finally {
    clearTimeout(timer)
    if (previewController === controller) { previewController=undefined; previewBusy.value=false }
  }
}
async function loadProgress() {
  if(!selected.value || progressBusy.value)return
  const recipient=selected.value
  progressBusy.value=true
  try { const result=await request<ProgressSummary>('/admin/recipients/'+recipient+'/progress?summary=true');if(selected.value===recipient)progress.value=result } catch(e) {fail(e)}
  finally {progressBusy.value=false}
}
function exportDraft() {
  if(!draft.value)return
  const url=URL.createObjectURL(new Blob([JSON.stringify(draft.value,null,2)],{type:'application/json'}))
  const link=document.createElement('a');link.href=url;link.download='daydropcal-private-draft-'+props.year+'.json';link.click();URL.revokeObjectURL(url)
}
async function importDraft(event:Event) {
  const input=event.target as HTMLInputElement; const file=input.files?.[0];input.value=''
  if(!file)return
  if(!window.confirm('Restore this file over the entire shared draft, including other administrators’ saved changes? This is not a merge. Nothing is published until you explicitly publish.'))return
  error.value=''
  busy.value=true
  try {if(file.size>4_000_000)throw new Error('Import is too large.');const value=JSON.parse(await file.text()) as Content
    if(value.season?.year!==props.year || !Array.isArray(value.season.calendars) || typeof value.gifts!=='object')throw new Error('Expected a private draft export for this year.')
    apply(await request<Snapshot>('/admin/season/draft',{content:value,revision:snapshot.value?.revision??null},'PUT'));feedback.value='Private draft imported. Nothing has been published.'
  }catch(e){fail(e)}finally{busy.value=false}
}
function beginDrag(event:DragEvent,index:number) { dragIndex.value=index; event.dataTransfer?.setData('text/plain',String(index)); if(event.dataTransfer)event.dataTransfer.effectAllowed='move' }
function beforeUnload(e:BeforeUnloadEvent){checkpoint();if(dirty.value){e.preventDefault();e.returnValue=''}}
watch(()=>props.recipients,()=>{if(restored && !props.recipients.some(a=>a.id===selected.value))selected.value=props.recipients[0]?.id??'';if(!cloneRecipient.value)cloneRecipient.value=selected.value})
watch(selected,()=>{progress.value=undefined})
watch([selected,day],()=>{clearPreview();completed.value=[];sent.value=[];startedVideos.value=[];rememberLocation()})
watch([completed,sent,startedVideos],clearPreview,{deep:true})
watch(()=>props.active,active=>{if(!active)checkpoint();else void checkVersions()})
onMounted(()=>{
  checkTimer=setInterval(checkVersions,30000)
  void load(true)
  window.addEventListener('beforeunload',beforeUnload)
  window.addEventListener('pagehide',checkpoint)
  document.addEventListener('visibilitychange',onVisibility)
})
onUnmounted(()=>{
  checkpoint()
  disposed=true
  clearInterval(checkTimer)
  clearTimeout(recoveryTimer)
  clearPreview()
  window.removeEventListener('beforeunload',beforeUnload)
  window.removeEventListener('pagehide',checkpoint)
  document.removeEventListener('visibilitychange',onVisibility)
})
defineExpose({hasUnsavedChanges:()=>dirty.value,discardRecovery:()=>{recoveryEnabled=false;discardRecovery()}})
</script>
<template>
  <section class="editor-panel">
    <div class="block editor-top">
      <div><p class="eyebrow">Create your calendar · {{ year }}</p><h2>Calendar studio</h2><p class="muted small">{{ dirty ? 'Unsaved draft changes' : snapshot?.publishedRevision ? 'Calendars published · edit your draft' : 'Draft saved privately · not yet published' }}</p></div>
      <div class="editor-toolbar"><button class="primary" :disabled="busy || !draft" @click="save">Save draft</button><button class="primary" :disabled="busy || !draft" @click="publish()">Publish calendars</button><button class="secondary" :disabled="busy" @click="load()">Reload draft</button></div>
      <p v-if="error" role="alert" class="editor-error">{{ error }}</p><p v-if="feedback" role="status" class="success">{{ feedback }}</p>
      <p v-if="concurrentNotice" class="muted small" role="status">{{concurrentNotice}}</p>
      <p v-if="recoveryStatus" class="muted small" role="status">{{ recoveryStatus }}</p>
      <div class="editor-toolbar field-toolbar"><button class="secondary" :disabled="!draft" @click="exportDraft">Download draft backup</button><label class="input-label small">Restore draft backup (.json)<input type="file" accept=".json,application/json" @change="importDraft"/></label></div>
      <p class="muted small">Draft exports contain private gifts and content. Keep them out of public source control.</p>
    </div>
    <div v-if="draft" class="block">
      <label class="input-label">Recipient<select v-model="selected" :disabled="busy"><option v-for="a in recipients" :key="a.id" :value="a.id">{{ a.displayName }}{{ a.isTest?' · Test':'' }}</option></select></label>
      <div v-if="current" class="editor-toolbar">
        <button class="primary" :disabled="busy" @click="publish(selected)">Publish selected calendar</button>
        <button class="secondary" :disabled="busy" @click="discardSelectedDraft">Discard selected draft changes</button>
      </div>
      <div v-if="selected" class="editor-progress"><p v-if="progress" class="muted small">Progress: {{progress.openedDays}} of 24 opened · {{progress.completedChallenges}} challenges complete · {{progress.sentEmails}} email surprises sent</p><button class="secondary" :disabled="progressBusy" @click="loadProgress">{{ progressBusy ? 'Loading progress…' : progress ? 'Refresh progress' : 'Show progress' }}</button></div>
      <button v-if="!current && selected" class="primary" @click="ensureCalendar">Create 24-day calendar</button>
      <p v-else-if="!selected" class="muted">Create a recipient in the Recipients tab first.</p>
      <template v-if="current">
        <p class="muted small">Start with just a few days. Add or edit content and publish again at any time.</p><div class="editor-days" aria-label="Select calendar day"><button type="button" v-for="n in allDays" :key="n" :class="{selected:n===day}" :aria-pressed="n===day" :disabled="busy" @click="day=n">{{n}}<small>{{snapshot?.frozenDays[selected]?.includes(n)?'Read-only':current.days[date(n)]?.blocks.length?'Filled':'Empty'}}</small></button></div>
        <h2>December {{day}}</h2><p class="muted small">You can edit a door even after it has been opened. You can increase the maximum tries for questions even after someone has run out. Other changes to previously attempted questions, started videos, sent emails and revealed gift codes are protected.</p>
        <fieldset class="editor-fieldset" :disabled="frozen || busy">
          <div class="editor-toolbar field-toolbar"><label class="input-label">Content type<select v-model="newType"><option v-for="t in types" :value="t.type">{{t.label}}</option></select></label><button type="button" class="primary" @click="add" :disabled="blocks.length>=40">Add item</button></div>
          <details class="clone-tools"><summary>Copy or repeat calendar content</summary><label class="input-label">From recipient<select v-model="cloneRecipient"><option v-for="a in recipients" :value="a.id">{{a.displayName}}</option></select></label><label class="input-label">From day<select v-model.number="cloneDay"><option v-for="n in allDays" :value="n">{{n}}</option></select></label><button class="secondary" type="button" @click="clone">Copy to this day</button><button class="secondary" type="button" @click="fillEmpty" :disabled="!blocks.length">Fill empty days from this day</button><button class="secondary" type="button" @click="cloneSeason" :disabled="cloneRecipient===selected">Copy all editable days</button><p class="muted small">Gift codes are never copied.</p></details>
          <p v-if="!blocks.length" class="muted">Add a message, photo or other item to start this door.</p>
          <article v-for="(block,i) in blocks" :key="block.id" class="editor-card" @dragover.prevent @drop.prevent="dragIndex!==undefined && move(dragIndex,i); dragIndex=undefined" @input="markCardInput" @change="mark">
            <div class="editor-card-head"><strong><span v-if="!frozen" class="drag-handle" draggable="true" @dragstart="beginDrag($event,i)" @dragend="dragIndex=undefined" title="Drag to reorder">⠿ </span>{{i+1}} · {{types.find(t=>t.type===block.type)?.label}}</strong><div class="editor-toolbar"><button type="button" class="secondary" :disabled="i===0" @click="move(i,i-1)" :aria-label="'Move block '+(i+1)+' up'">↑</button><button type="button" class="secondary" :disabled="i===blocks.length-1" @click="move(i,i+1)" :aria-label="'Move block '+(i+1)+' down'">↓</button><button type="button" class="secondary" @click="duplicate(i)">Copy</button><button type="button" class="secondary" @click="remove(i)">Remove</button></div></div>
            <label v-if="block.requires || prerequisites(i).length" class="input-label">Show after<select v-model="block.requires"><option :value="null">When the door opens</option><option v-if="block.requires&&!prerequisites(i).some(p=>p.id===block.requires)" :value="block.requires">Earlier item missing — choose another</option><option v-for="p in prerequisites(i)" :value="p.id">{{types.find(t=>t.type===p.type)?.label}} · {{blocks.indexOf(p)+1}}{{p.type==='video'?' starts playing':''}}</option></select></label>
            <RichTextEditor v-if="block.type==='message'" v-model:text="block.text" v-model:format="block.format" label="Message" @update:text="mark" @update:format="mark"/>
            <label v-else-if="block.type==='reveal'" class="input-label">Heading<input v-model="block.text"/></label>
            <PhotoEditor v-else-if="block.type==='image'" v-model="block.photo" @update:model-value="mark"/>
            <template v-else-if="block.type==='gallery'"><div v-for="(_,p) in block.photos" :key="p"><PhotoEditor v-model="block.photos[p]" @update:model-value="mark"/><button type="button" class="secondary" @click="block.photos.splice(p,1);mark()">Remove photo</button></div><button type="button" class="secondary" :disabled="block.photos.length>=10" @click="block.photos.push(blankPhoto());mark()">Add photo</button></template>
            <template v-else-if="block.type==='link'"><label class="input-label">Link label<input v-model="block.label"/></label><label class="input-label">Website address (https://)<input type="url" v-model="block.url"/></label></template>
            <template v-else-if="block.type==='video'||block.type==='spotify'"><label class="input-label">{{block.type==='video'?'Video title':'Song title'}}<input v-model="block.label" maxlength="200"/></label><label class="input-label">{{block.type==='video'?'Video sharing or file link (HTTPS)':'Spotify song sharing link'}}<input type="url" v-model="block.url" maxlength="2000" inputmode="url" autocapitalize="none" spellcheck="false"/></label><p class="muted small">{{block.type==='video'?'Paste a YouTube or Vimeo share link, or an HTTPS link to an MP4, WebM or other supported video file. The video remains on its host.':'In Spotify, choose Share → Copy song link and paste it here.'}}</p><label class="admin-check"><input type="checkbox" v-model="block.autoPlay"/> Automatically load and try to play</label><p class="muted small">If enabled, the external player loads when the item appears and attempts playback. Browsers may require the recipient to tap Play, particularly for sound. Leave this off to load only when requested.</p></template>
            <template v-else-if="block.type==='gift'"><label class="input-label">Gift name or store<input v-model="block.brand"/></label><label class="input-label">Amount or gift description<input v-model="block.amount"/></label><label class="input-label">Message<textarea v-model="block.message" rows="3"/></label><label class="input-label">Private code or claim link<input :value="giftCode(block)" @input="setGift(block,$event)" autocomplete="off"/></label></template>
            <template v-else-if="block.type==='email'"><label class="input-label">Email subject<input v-model="block.subject" maxlength="200"/></label><RichTextEditor v-model:text="block.text" v-model:format="block.format" label="Email message" @update:text="mark" @update:format="mark"/></template>
            <template v-else>
              <label class="input-label">Question<textarea v-model="block.prompt" rows="2"/></label>
              <template v-if="block.type==='trivia'||block.type==='poll'">
                <div class="choice-editor" v-for="(choice,c) in block.choices" :key="choice.id"><label class="input-label">Choice {{c+1}}<input v-model="choice.label"/></label><button type="button" class="secondary" :disabled="block.choices.length<=2" @click="block.choices.splice(c,1);mark()">Remove</button></div>
                <button type="button" class="secondary" :disabled="block.choices.length>=10" @click="block.choices.push(blankChoice());mark()">Add choice</button>
                <label v-if="block.type==='trivia'" class="input-label">Correct answer<select v-model="block.correctChoiceId"><option v-for="(choice,c) in block.choices" :value="choice.id">{{choice.label||'Choice '+(c+1)}}</option></select></label>
              </template>
              <template v-if="block.type==='riddle'"><div class="choice-editor" v-for="(_,a) in block.acceptedAnswers" :key="a"><label class="input-label">Correct answer {{a+1}}<input v-model="block.acceptedAnswers[a]"/></label><button type="button" class="secondary" :disabled="block.acceptedAnswers.length<=1" @click="block.acceptedAnswers.splice(a,1);mark()">Remove</button></div><button type="button" class="secondary" :disabled="block.acceptedAnswers.length>=20" @click="block.acceptedAnswers.push('');mark()">Add another correct answer</button></template>
              <template v-if="block.type==='trivia'||block.type==='riddle'"><label class="input-label">Maximum tries<input type="number" min="1" max="20" v-model.number="block.maxAttempts"/></label><div v-for="(hint,h) in (block.hints??[])" :key="h" class="hint-editor"><label class="input-label">Show hint after this many tries<input type="number" min="1" :max="block.maxAttempts" v-model.number="hint.afterAttempts"/></label><label class="input-label">Hint<input v-model="hint.text"/></label><button type="button" class="secondary" @click="block.hints?.splice(h,1);mark()">Remove hint</button></div><button type="button" class="secondary" :disabled="(block.hints?.length??0)>=20" @click="(block.hints??=[]).push({afterAttempts:1,text:''});mark()">Add hint</button></template>
            </template>
          </article>
        </fieldset>
        <div class="preview-tools"><h2>Preview for recipient</h2><p class="muted small">See what this door looks like. Check the questions, videos and emails below to pretend they are completed, started or sent; this does not change anyone’s progress or send real email. Players do not autoplay in this preview. Preview uses your current edits without saving or publishing them.</p>
          <label class="admin-check" v-for="(block,i) in blocks.filter(b=>['trivia','poll','riddle'].includes(b.type))" :key="block.id"><input type="checkbox" :value="block.id" v-model="completed"/> Pretend {{types.find(t=>t.type===block.type)?.label.toLowerCase()}} {{i+1}} is completed</label>
          <label class="admin-check" v-for="(block,i) in blocks.filter(b=>b.type==='email')" :key="block.id"><input type="checkbox" :value="block.id" v-model="sent"/> Pretend email {{i+1}} was sent</label>
          <label class="admin-check" v-for="block in blocks.filter(b=>b.type==='video')" :key="block.id"><input type="checkbox" :value="block.id" v-model="startedVideos"/> Pretend video {{blocks.indexOf(block)+1}} has started playing</label>
          <div class="editor-toolbar"><button class="primary" :disabled="previewBusy || busy || !blocks.length" @click="showPreview">{{ previewBusy ? 'Preparing preview…' : 'Preview this door' }}</button><button v-if="previewBusy" class="secondary" @click="clearPreview">Cancel preview</button></div>
          <p v-if="previewError" class="editor-error" role="alert">{{ previewError }}</p>
          <div v-if="preview" class="preview-paper"><article v-for="b in preview.blocks" :key="b.id" class="preview-block"><p class="eyebrow">{{b.type}}</p><div v-if="b.type==='message'&&b.html" v-html="b.html" class="rich-content"/><p v-else-if="b.type==='message'||b.type==='reveal'">{{b.text}}</p><PhotoGallery v-else-if="b.type==='gallery'" :photos="b.photos"/><template v-else-if="b.type==='image'"><figure v-for="p in b.photos" :key="p.url"><img :src="p.url" :alt="p.alt" class="recipient-photo"/><figcaption>{{p.caption}}</figcaption></figure></template><p v-else-if="b.type==='link'">{{b.label}}</p><EmbeddedMedia v-else-if="b.type==='video'||b.type==='spotify'" :type="b.type" :label="b.label" :url="b.url" :provider="b.provider" :embed-url="b.embedUrl" :auto-play="false"/><template v-else-if="b.type==='gift'"><h3>{{b.brand}} · {{b.amount}}</h3><p>{{b.text}}</p><p>Gift code hidden in preview</p></template><p v-else-if="b.type==='email'">{{b.emailSent?'Pretend email sent':'Waiting for email'}}</p><template v-else><h3>{{b.prompt}}</h3><p v-for="c in b.choices" :key="c.id">{{c.label}}</p><p v-if="b.completed">Completed</p></template></article></div>
        </div>
      </template>
    </div>
  </section>
</template>
