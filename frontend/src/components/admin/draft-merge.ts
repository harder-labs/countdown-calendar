// Three-way merge at door/gift granularity. Never guess how to merge two
// administrators' edits to the same door or to the same private gift.
type Day<B> = {blocks:B[]}
type Calendar<B> = {recipientId:string;days:Record<string,Day<B>>}
export type DraftContent<B,G> = {
  season:{schemaVersion:number;year:number;calendars:Calendar<B>[]}
  gifts:Record<string,G>
}
type Conflict = {recipientId?:string;day?:number;reason:string}
const clone=<T,>(value:T):T=>JSON.parse(JSON.stringify(value))
const empty=<B,>():Day<B>=>({blocks:[]})
const date=(year:number,n:number)=>year+'-12-'+String(n).padStart(2,'0')
const days=Array.from({length:24},(_,i)=>i+1)
// JSON object ordering and omitted optional null properties are not edits.
function normalized(value:unknown):unknown {
  if(Array.isArray(value))return value.map(normalized)
  if(value && typeof value==='object') return Object.fromEntries(Object.entries(value)
    .filter(([k,v])=>v!==null&&v!==undefined&&!(k==='autoPlay'&&v===false))
    .sort(([a],[b])=>a.localeCompare(b)).map(([k,v])=>[k,normalized(v)]))
  return value
}
export function same(a:unknown,b:unknown){return JSON.stringify(normalized(a))===JSON.stringify(normalized(b))}

export function draftChanges<B,G>(base:DraftContent<B,G>,next:DraftContent<B,G>) {
  const previous=new Map(base.season.calendars.map(c=>[c.recipientId,c]))
  const addedRecipients:string[]=[]
  const changedDays:{recipientId:string;day:number;definition:Day<B>}[]=[]
  const gifts:Record<string,G|null>=Object.create(null)
  for(const calendar of next.season.calendars) {
    const old=previous.get(calendar.recipientId)
    if(!old)addedRecipients.push(calendar.recipientId)
    for(const n of days) {
      const key=date(next.season.year,n)
      const definition=calendar.days[key]!
      if(!same(definition,old?.days[key]??empty()))changedDays.push({recipientId:calendar.recipientId,day:n,definition})
    }
    previous.delete(calendar.recipientId)
  }
  // Full imports/removals intentionally require the exact original revision.
  if(previous.size)return undefined
  for(const key of new Set([...Object.keys(base.gifts),...Object.keys(next.gifts)]))
    if(!same(base.gifts[key],next.gifts[key]))gifts[key]=next.gifts[key]??null
  return {addedRecipients,days:changedDays,gifts}
}
export function mergeDraft<B,G extends {recipientId:string;date:string}>(base:DraftContent<B,G>,next:DraftContent<B,G>,latest:DraftContent<B,G>,frozen:Record<string,number[]>={}) {
  const changes=draftChanges(base,next)
  if(!changes)return {conflicts:[{reason:'an imported or removed calendar'}] as Conflict[]}
  const result=clone(latest)
  result.gifts=Object.assign(Object.create(null),result.gifts)
  const conflicts:Conflict[]=[]
  const oldCalendars=new Map(base.season.calendars.map(c=>[c.recipientId,c]))
  const calendars=new Map(result.season.calendars.map(c=>[c.recipientId,c]))
  for(const id of changes.addedRecipients)if(!calendars.has(id)) {
    const calendar={recipientId:id,days:Object.fromEntries(days.map(n=>[date(latest.season.year,n),empty<B>()]))}
    result.season.calendars.push(calendar);calendars.set(id,calendar)
  }
  for(const change of changes.days) {
    const {recipientId,day,definition}=change
    const key=date(latest.season.year,day), calendar=calendars.get(recipientId)
    if(!calendar){conflicts.push({recipientId,day,reason:'calendar removed'});continue}
    if(same(calendar.days[key],definition))continue // lost response or identical edit
    if(frozen[recipientId]?.includes(day)||!same(calendar.days[key],oldCalendars.get(recipientId)?.days[key]??empty())) {
      conflicts.push({recipientId,day,reason:'door changed or is now read-only'});continue
    }
    calendar.days[key]=clone(definition)
  }
  for(const [key,value] of Object.entries(changes.gifts)) {
    const current=result.gifts[key]
    if(same(current,value??undefined))continue
    const gift=value??base.gifts[key]
    const day=Number(gift?.date.slice(-2))
    if(!same(current,base.gifts[key])||(gift&&(!calendars.has(gift.recipientId)||frozen[gift.recipientId]?.includes(day)))) {
      conflicts.push({recipientId:gift?.recipientId,day,reason:'gift changed or is now read-only'});continue
    }
    if(value===null)delete result.gifts[key];else result.gifts[key]=clone(value)
  }
  return conflicts.length?{conflicts}:{content:result,conflicts}
}
