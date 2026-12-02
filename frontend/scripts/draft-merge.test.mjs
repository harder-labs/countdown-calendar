import {test} from 'node:test'
import assert from 'node:assert/strict'
import {draftChanges,mergeDraft,same} from '../src/components/admin/draft-merge.ts'
const date=n=>'2026-12-'+String(n).padStart(2,'0')
const calendar=recipientId=>({recipientId,days:Object.fromEntries(Array.from({length:24},(_,i)=>[date(i+1),{blocks:[]}]))})
const draft=()=>({season:{schemaVersion:1,year:2026,calendars:[calendar('one'),calendar('two')]},gifts:{}})
const clone=x=>JSON.parse(JSON.stringify(x))
const edit=(d,recipient,n,text)=>d.season.calendars.find(c=>c.recipientId===recipient).days[date(n)]={blocks:[{id:'message',type:'message',requires:null,text}]}
const text=(d,recipient,n)=>d.season.calendars.find(c=>c.recipientId===recipient).days[date(n)].blocks[0]?.text
test('different doors by different administrators merge without overwriting',()=>{
 const base=draft(),a=clone(base),b=clone(base)
 edit(a,'one',2,'A');edit(b,'one',3,'B')
 const result=mergeDraft(base,a,b)
 assert.equal(result.conflicts.length,0)
 assert.equal(text(result.content,'one',2),'A')
 assert.equal(text(result.content,'one',3),'B')
 assert.equal(text(b,'one',2),undefined)
 assert.equal(draftChanges(b,result.content).days.length,1)
})
test('two admins creating the same calendar on different days merge',()=>{
 const base=draft(),a=clone(base),b=clone(base)
 a.season.calendars.push(calendar('three'));b.season.calendars.push(calendar('three'))
 edit(a,'three',1,'A');edit(b,'three',2,'B')
 const result=mergeDraft(base,a,b)
 assert.equal(result.conflicts.length,0)
 assert.equal(text(result.content,'three',1),'A')
 assert.equal(text(result.content,'three',2),'B')
})
test('same door conflicts, with no destructive merge',()=>{
 const base=draft(),a=clone(base),b=clone(base)
 edit(a,'one',2,'A');edit(b,'one',2,'B')
 const result=mergeDraft(base,a,b)
 assert.equal(result.content,undefined)
 assert.deepEqual(result.conflicts.map(c=>[c.recipientId,c.day]),[['one',2]])
 assert.equal(text(a,'one',2),'A')
 assert.equal(text(b,'one',2),'B')
})
test('an identical retry is already applied',()=>{
 const base=draft(),a=clone(base)
 edit(a,'one',4,'A')
 const latest=clone(a)
 assert.ok(same(mergeDraft(base,a,latest).content,latest))
})
test('private gifts merge independently but conflicting gift edits are rejected',()=>{
 const base=draft(),a=clone(base),b=clone(base)
 a.gifts.gift1={recipientId:'one',date:date(2),blockId:'gift',code:'fictional-a'}
 b.gifts.gift2={recipientId:'two',date:date(3),blockId:'gift',code:'fictional-b'}
 assert.equal(Object.keys(mergeDraft(base,a,b).content.gifts).length,2)
 b.gifts.gift1={...a.gifts.gift1,code:'fictional-conflict'}
 assert.equal(mergeDraft(base,a,b).content,undefined)
})
test('newly frozen days and whole-calendar removal never auto-merge',()=>{
 const base=draft(),a=clone(base),b=clone(base)
 edit(a,'one',2,'A')
 assert.equal(mergeDraft(base,a,b,{one:[2]}).content,undefined)
 a.season.calendars.pop()
 assert.equal(mergeDraft(base,a,b).content,undefined)
})

test('a gift edit cannot be merged into a removed recipient calendar',()=>{
 const base=draft(),a=clone(base),b=clone(base)
 a.gifts.gift1={recipientId:'one',date:date(2),blockId:'gift',code:'fictional-a'}
 b.season.calendars=b.season.calendars.filter(c=>c.recipientId!=='one')
 assert.equal(mergeDraft(base,a,b).content,undefined)
})
