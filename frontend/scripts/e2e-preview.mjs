// Run against a fictional Preview deployment only. No real recipient content or credentials belong here.
import assert from 'node:assert/strict'
import { readFile, writeFile } from 'node:fs/promises'
import { chromium, webkit, firefox, devices } from 'playwright'

const demo = process.env.COUNTDOWN_DEMO_URL
const preview = process.env.COUNTDOWN_PREVIEW_URL
const linkFile = process.env.COUNTDOWN_ADMIN_LINK_FILE
const stateFile = process.env.COUNTDOWN_ADMIN_STATE
const publishedFile = process.env.COUNTDOWN_PUBLISHED_SNAPSHOT
const browserType = { chromium, webkit, firefox }[process.env.COUNTDOWN_BROWSER || 'chromium']
assert.ok(demo || preview, 'Set COUNTDOWN_DEMO_URL or COUNTDOWN_PREVIEW_URL.')
assert.ok(browserType, 'COUNTDOWN_BROWSER must be chromium, webkit or firefox.')
const browser = await browserType.launch(process.env.COUNTDOWN_CHROME_PATH
  ? { executablePath: process.env.COUNTDOWN_CHROME_PATH } : {})
const year = 2026
const base = `/api/years/${year}`
const date = day => `${year}-12-${String(day).padStart(2, '0')}`
const url = (origin, endpoint) => new URL(endpoint, origin).href
const log = message => console.log(message)
const mailKey = message => JSON.stringify([message.email, message.subject, message.text, message.sentAt])

async function api(context, origin, endpoint, { method = 'GET', data, expected = 200, contentType = 'application/json' } = {}) {
  const response = await context.request.fetch(url(origin, endpoint), {
    method, ...(data === undefined ? {} : { data, headers: { Origin: origin, 'X-Countdown-Request': '1', 'Content-Type': contentType } })
  })
  assert.equal(response.status(), expected, `${method} ${endpoint}: expected ${expected}, got ${response.status()}`)
  if (endpoint.startsWith('/api/')) assert.equal(response.headers()['cache-control'], 'no-store')
  return response.headers()['content-type']?.startsWith('application/json') ? response.json() : response.body()
}
const post = (context, origin, endpoint, data, expected = 200) => api(context, origin, endpoint, { method: 'POST', data, expected })
function normalize(value) {
  if (Array.isArray(value)) return value.map(normalize)
  if (value && typeof value === 'object') return Object.fromEntries(Object.entries(value).filter(([k, v]) => v !== null && !(k==='autoPlay' && v===false)).map(([k, v]) => [k, normalize(v)]))
  return value
}
function track(page) {
  page.on('pageerror', error => { throw new Error(`Browser exception: ${error.message}`) })
}
async function confirm(page, link, target) {
  await page.goto(link)
  await page.getByRole('button', { name: 'Sign in to DayDropCal' }).click()
  await page.waitForURL(target)
}
async function blockIds(page, expected, label) {
  try {
    await page.waitForFunction(ids => JSON.stringify([...document.querySelectorAll('article[id^="block-"]')].map(x => x.id.slice(6))) === JSON.stringify(ids), expected, { timeout: 15000 })
  } catch {
    const actual = await page.locator('article[id^="block-"]').evaluateAll(nodes => nodes.map(x => x.id.slice(6)))
    const alerts = await page.getByRole('alert').allTextContents()
    throw new Error(`${label}: expected blocks ${expected}, got ${actual}; alerts ${alerts.join(' | ')}`)
  }
  assert.equal(await page.getByRole('alert').count(), 0, label)
}

async function checkPhotos(page, blockId, count) {
  const article = page.locator('#block-'+blockId)
  const previous = article.getByRole('button', {name:'Previous photo'})
  const next = article.getByRole('button', {name:'Next photo'})
  if (count > 1) while (await previous.isEnabled()) await previous.click()
  for (let i=0;i<count;i++) {
    assert.equal(await article.getByRole('img').count(),1,blockId)
    if (count > 1) await article.getByText(`Photo ${i+1} of ${count}`, {exact:true}).waitFor()
    await article.locator('img').scrollIntoViewIfNeeded()
    await page.waitForFunction(id => {
      const img=document.querySelector('#block-'+id+' img')
      return img?.complete && img.naturalWidth>0
    },blockId,{timeout:15000})
    if (i < count-1) await next.click()
  }
  if (count > 1) {
    assert.equal(await next.isDisabled(),true)
    await previous.click()
    await article.getByText(`Photo ${count-1} of ${count}`,{exact:true}).waitFor()
  }
}

async function checkGiftClaimLink(context,page) {
  const code=page.locator('#block-movie-card')
  await code.getByText('DEMO-MOVIE-NIGHT',{exact:true}).waitFor()
  assert.equal(await code.getByRole('link',{name:/Open link/}).count(),0)
  assert.equal(await code.getByRole('button',{name:'Copy code'}).count(),1)
  const gift=page.locator('#block-movie-link')
  const link=gift.getByRole('link',{name:/Open link/})
  await link.waitFor()
  assert.equal(await link.getAttribute('href'),'https://example.com/')
  assert.equal(await link.getAttribute('target'),'_blank')
  assert.equal(await link.getAttribute('rel'),'noopener noreferrer')
  assert.equal(await gift.getByRole('button',{name:'Copy code'}).count(),1)
  assert.equal(await gift.getByRole('button',{name:'Simulate emailing my gift'}).count(),1)
  const size=page.viewportSize()
  await page.setViewportSize({width:320,height:740})
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth),320)
  let navigated=false
  await context.route('https://example.com/',async route=>{
    navigated=true
    assert.equal(route.request().headers()['referer'],undefined)
    await route.fulfill({contentType:'text/html',body:'<!doctype html><title>Example gift site</title><h1>Example gift site</h1>'})
  })
  assert.equal(navigated,false)
  const opening=context.waitForEvent('page')
  await link.click()
  const popup=await opening
  try {
    await popup.getByRole('heading',{name:'Example gift site'}).waitFor()
    assert.equal(popup.url(),'https://example.com/')
    assert.equal(await popup.evaluate(()=>window.opener===null),true)
    assert.equal(await popup.evaluate(()=>document.referrer),'')
    assert.equal(navigated,true)
  } finally {
    await popup.close()
    await context.unroute('https://example.com/')
    if(size)await page.setViewportSize(size)
  }
  log('Gift claim link: plain code remains text, URL opens a separate tab without referrer, and mobile controls fit.')
}

async function testDemo() {
  if (!demo) return
  const context = await browser.newContext()
  await context.route('https://www.youtube-nocookie.com/embed/**',route=>route.fulfill({contentType:'text/html',body:`<!doctype html><title>Fictional video player</title><button id="play">Play fictional video</button><script>document.getElementById('play').onclick=()=>parent.postMessage(JSON.stringify({event:'onStateChange',info:1}),${JSON.stringify(demo)})</script>`}))
  await context.route('https://open.spotify.com/embed/track/**',route=>route.fulfill({contentType:'text/html',body:'<!doctype html><title>Fictional song player</title>'}))
  const page = await context.newPage()
  track(page)
  const openBodies = []
  const openStatuses = []
  page.on('request', request => {
    if (request.method() === 'POST' && /\/api\/years\/2026\/days\/\d+\/open$/.test(new URL(request.url()).pathname))
      openBodies.push(request.postData())
  })
  page.on('response', response => {
    if (response.request().method() === 'POST' && /\/api\/years\/2026\/days\/\d+\/open$/.test(new URL(response.url()).pathname))
      openStatuses.push(response.status())
  })
  const hydrationErrors = []
  const marketingConsoleErrors = []
  const recordMarketingConsole = message => {
    if (message.type() === 'error') marketingConsoleErrors.push(message.text())
    if (/hydrat/i.test(message.text()) && ['error','warning'].includes(message.type())) hydrationErrors.push(message.text())
  }
  page.on('console', recordMarketingConsole)
  const marketingApi = []
  const recordMarketingApi = request => { if (new URL(request.url()).pathname.startsWith('/api/')) marketingApi.push(request.url()) }
  page.on('request', recordMarketingApi)
  // Content must be readable even when scripts are disabled.
  const crawler = await browser.newContext({ javaScriptEnabled: false })
  const raw = await crawler.newPage()
  for (const [path, heading] of [['/', 'A little joy. Every day.'], ['/setup', 'Set up your own DayDropCal instance'], ['/ai-setup', 'AI-assisted DayDropCal setup'], ['/create-calendar', 'Create your first calendar'], ['/content-types', 'Content types and ideas']]) {
    await raw.goto(url(demo, path))
    await raw.getByRole('heading', { name: heading, exact: true }).waitFor()
    assert.ok(await raw.locator('meta[property="og:description"]').getAttribute('content'))
  }
  await crawler.close()
  await page.goto(demo)
  await page.locator('#app[data-hydrated]').waitFor({state:'attached'})
  await page.getByRole('heading', { name: 'A little joy. Every day.' }).waitFor()
  const originalViewport=page.viewportSize()
  await page.setViewportSize({width:320,height:720})
  const gear=await page.getByRole('link',{name:'Settings and installation'}).boundingBox()
  assert.ok(gear.width>=44 && gear.height>=44,'Mobile settings must have a usable tap target')
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth),320)
  await page.setViewportSize(originalViewport)
  const animations = page.locator('.demo-animation')
  assert.equal(await animations.count(), 2)
  for (const animation of await animations.all()) {
    await animation.getByRole('button', { name: 'Play animation' }).click()
    await animation.locator('img').evaluate(img => img.decode())
    assert.ok((await animation.locator('img').getAttribute('src')).endsWith('.gif'))
    await animation.getByRole('button', { name: 'Stop animation' }).click()
  }
  for (const [path, heading] of [['setup', 'Set up your own DayDropCal instance'], ['ai-setup', 'AI-assisted DayDropCal setup'], ['create-calendar', 'Create your first calendar'], ['content-types', 'Content types and ideas']]) {
    await page.goto(url(demo, '/' + path))
    await page.locator('#app[data-hydrated]').waitFor({state:'attached'})
    await page.getByRole('heading', { name: heading, exact: true }).waitFor()
    if (path === 'content-types') assert.equal(await page.locator('.guide-content img').count(), 12)
    for (const img of await page.locator('.guide-content img').all()) {
      await img.scrollIntoViewIfNeeded()
      await img.evaluate(img => img.decode())
    }
  }
  // Public navigation remains SPA navigation after hydration and has
  // route-specific metadata. A reload after service-worker installation must
  // still get prerendered HTML, not a cached empty shell.
  await page.evaluate(() => { window.__publicNavigationCheck = true })
  await page.locator('.public-nav').first().getByRole('link', {name:'Home',exact:true}).click()
  await page.getByRole('heading', { name: 'A little joy. Every day.' }).waitFor()
  assert.equal(await page.evaluate(() => window.__publicNavigationCheck),true)
  await page.getByRole('link',{name:/Explore content types/}).click()
  await page.getByRole('heading',{name:'Content types and ideas',exact:true}).waitFor()
  assert.ok((await page.title()).includes('Content Types'))
  assert.equal(await page.evaluate(() => window.__publicNavigationCheck),true)
  await page.evaluate(() => navigator.serviceWorker.ready.then(() => true))
  await page.reload()
  await page.locator('#app[data-hydrated]').waitFor({state:'attached'})
  await page.locator('.public-nav').first().getByRole('link',{name:'Home',exact:true}).click()
  await page.getByRole('heading',{name:'A little joy. Every day.'}).waitFor()
  assert.deepEqual(hydrationErrors,[])
  assert.deepEqual(marketingConsoleErrors,[])
  assert.deepEqual(marketingApi,[])
  page.off('console',recordMarketingConsole)
  page.off('request',recordMarketingApi)
  await page.getByRole('link', { name: 'Try the live demo' }).click()
  await page.waitForURL('**/demo')
  await page.getByRole('link', { name: 'December 1, available' }).waitFor()
  assert.equal(await page.locator('.door.locked').count(), 12)
  await page.getByText(/December 12 in this fictional calendar/).waitFor()
  await page.evaluate(() => navigator.serviceWorker.ready.then(() => true))
  await page.reload()
  for (const day of [2, 1, 4, 3, 5, 6, 7, 8, 9, 10, 11, 12]) {
    await page.getByRole('link', { name: `December ${day}, available` }).click()
    await page.locator('article[id^="block-"]').first().waitFor()
    if (day === 2) {
      await checkPhotos(page,'cocoa-photo',1)
      const video=page.locator('#block-flower-video')
      assert.equal(await video.getByText(/Hosted by|The player connects to that service/).count(),0)
      assert.equal(await video.locator('video').count(),0)
      await video.getByRole('button',{name:'Load video player'}).click()
      await video.locator('video[controls]').waitFor()
      assert.ok((await video.locator('video').getAttribute('src')).endsWith('flower.mp4'))
      assert.equal(await page.locator('#block-flower-reveal').count(),0,'Loading a video must not unlock the next item')
      if (browserType === chromium) {
        await video.locator('video').evaluate(media=>media.play())
        await page.locator('#block-flower-reveal').waitFor()
        assert.equal(await video.locator('video').count(),1)
      }
      await video.getByRole('button',{name:'Close player'}).click()
      assert.equal(await video.locator('video').count(),0)
    }
    else if (day === 3) {
      await page.locator('#block-winter-choice').getByRole('radio').first().check()
      await page.locator('#block-winter-choice').getByRole('button', { name: 'Submit answer' }).click()
      const riddle=page.locator('#block-riddle')
      await riddle.getByRole('textbox').fill('not snow')
      await riddle.getByRole('button',{name:'Submit answer'}).click()
      await riddle.getByText('Not quite! Give it another try.',{exact:true}).waitFor()
      assert.ok((await page.title()).includes('December 3'))
      await page.locator('#block-riddle').getByRole('textbox').fill('Snowflkae!')
      await page.locator('#block-riddle').getByRole('button', { name: 'Submit answer' }).click()
      await page.locator('#block-surprise').waitFor()
    } else if (day === 4) {
      await page.locator('#block-after-email').waitFor()
      await page.locator('#block-demo-email').getByText(/DEMO-TRACKING-0004/).waitFor()
    }
    else if (day === 5) {
      await page.locator('#block-trivia').getByRole('radio', { name: 'Four' }).check()
      await page.locator('#block-trivia').getByRole('button', { name: 'Submit answer' }).click()
      await page.getByText('4 attempts left', { exact: true }).waitFor()
      await page.locator('#block-trivia').getByRole('radio', { name: 'Six' }).check()
      await page.locator('#block-trivia').getByRole('button', { name: 'Submit answer' }).click()
      await page.locator('#block-gift').getByText('DEMO-NOT-REDEEMABLE').waitFor()
      await page.locator('#block-gift').getByRole('button',{name:'Simulate emailing my gift'}).click()
      await page.locator('#block-gift').getByText('Demo gift email simulated. No real email was sent.').waitFor()
    } else if (day === 6) {
      await checkPhotos(page,'winter-gallery',3)
      assert.equal(await page.locator('#block-winter-poll-reveal').count(),0)
      await page.locator('#block-winter-memory-poll').getByRole('radio',{name:'Snowy forest walk'}).check()
      await page.locator('#block-winter-memory-poll').getByRole('button',{name:'Submit answer'}).click()
      await page.locator('#block-winter-poll-reveal').waitFor()
    } else if (day === 7) {
      assert.equal(await page.locator('#block-snowman-memory').count(),0)
      await page.locator('#block-snowman-trivia').getByRole('radio',{name:'Carrot'}).check()
      await page.locator('#block-snowman-trivia').getByRole('button',{name:'Submit answer'}).click()
      await page.locator('#block-snowman-memory').waitFor()
      await checkPhotos(page,'snowman-memory',1)
    } else if (day === 8) {
      assert.equal(await page.locator('#block-book-mail').count(),0)
      await page.locator('#block-book-riddle').getByRole('textbox').fill('a book')
      await page.locator('#block-book-riddle').getByRole('button',{name:'Submit answer'}).click()
      await page.locator('#block-book-mail').getByText(/DEMO-BOOK-ONLY/).waitFor()
      await page.locator('#block-book-reveal').waitFor()
    } else if (day === 9) {
      await checkPhotos(page,'baking-gallery',3)
      await page.locator('#block-baking-trivia').getByRole('radio',{name:'Ginger',exact:true}).check()
      await page.locator('#block-baking-trivia').getByRole('button',{name:'Submit answer'}).click()
      await page.locator('#block-baking-reveal').waitFor()
    } else if (day === 10) {
      await checkGiftClaimLink(context,page)
      await page.locator('#block-movie-card').getByRole('button',{name:'Simulate emailing my gift'}).click()
      await page.locator('#block-movie-card').getByText('Demo gift email simulated. No real email was sent.').waitFor()
      const video=page.locator('#block-youtube-video')
      assert.equal(await video.locator('iframe').count(),0)
      await video.getByRole('button',{name:'Load video player'}).click()
      await video.locator('iframe').waitFor()
      const embed=new URL(await video.locator('iframe').getAttribute('src'))
      assert.equal(embed.origin+embed.pathname,'https://www.youtube-nocookie.com/embed/M7lc1UVf-VE')
      assert.equal(embed.searchParams.get('enablejsapi'),'1')
      assert.equal(embed.searchParams.get('origin'),demo)
      assert.equal(await page.locator('#block-youtube-reveal').count(),0)
      await video.frameLocator('iframe').getByRole('button',{name:'Play fictional video'}).click()
      await page.locator('#block-youtube-reveal').waitFor()
      assert.equal(await video.locator('iframe').getAttribute('src'),embed.href,'Unlocking must not reload the playing video')
      await video.getByRole('button',{name:'Close player'}).click()
    } else if (day === 11) {
      assert.equal(await page.locator('#block-hidden-gift-location').count(),0)
      await page.locator('#block-hidden-gift-riddle').getByRole('textbox').fill('bookcase')
      await page.locator('#block-hidden-gift-riddle').getByRole('button',{name:'Submit answer'}).click()
      await page.locator('#block-hidden-gift-location').getByText(/blue book/).waitFor()
    } else if (day === 12) {
      assert.equal(await page.locator('#block-cozy-mail').count(),0)
      await page.locator('#block-cozy-poll').getByRole('radio',{name:'A board game'}).check()
      await page.locator('#block-cozy-poll').getByRole('button',{name:'Submit answer'}).click()
      await page.locator('#block-cozy-mail').getByText(/Example inbox/).waitFor()
      await page.locator('#block-cozy-trivia').getByRole('radio',{name:'Sugar'}).check()
      await page.locator('#block-cozy-trivia').getByRole('button',{name:'Submit answer'}).click()
      await page.locator('#block-cozy-card').getByText('DEMO-COZY-NIGHT').waitFor()
      const song=page.locator('#block-cozy-song')
      assert.equal(await song.getByText(/Hosted by|Playback depends on Spotify/).count(),0)
      assert.equal(await song.locator('iframe').count(),0)
      await song.getByRole('button',{name:'Load Spotify player'}).click()
      await song.locator('iframe').waitFor()
      assert.equal(await song.locator('iframe').getAttribute('src'),'https://open.spotify.com/embed/track/0Lr4kGOYn9l83EjuK6cZFQ')
      await song.getByRole('button',{name:'Close player'}).click()
    }
    assert.equal(await page.getByRole('alert').count(), 0, `Demo day ${day}`)
    await page.getByRole('link', { name: 'All doors' }).click()
    await page.getByRole('link', { name: `December ${day}, opened` }).waitFor()
  }
  assert.deepEqual(openStatuses, Array(12).fill(200), 'Every normal open should receive its POST response directly')
  await page.getByRole('link', { name: 'Settings and installation' }).click()
  await page.getByRole('button', { name: 'Reset demo progress' }).click()
  await page.getByText('Demo progress cleared.').waitFor()
  await page.getByRole('link', { name: '← Calendar', exact: true }).click()
  await page.getByText('0 of 24 doors opened').waitFor()
  if (browserType === chromium) {
    await context.setOffline(true)
    await page.getByRole('link',{name:'December 2, available'}).click()
    await page.getByRole('alert').waitFor()
    assert.match(await page.getByRole('alert').innerText(), /You’re offline\. Reconnect to open doors or save answers\./)
    await context.setOffline(false)
    await page.getByRole('button',{name:'Try again'}).click()
    await page.getByText('Make a cup of cocoa and share a favorite winter memory.').waitFor()
    log('Offline browser: clear offline feedback, then successful manual retry after reconnecting.')
  }
  assert.ok(openBodies.length >= 12)
  assert.ok(openBodies.every(body => !body), 'Door-opening commands should not send an unnecessary JSON body')
  await page.goto(url(demo,'/years/2026/days/13'))
  await page.getByRole('alert').waitFor()
  assert.match(await page.getByRole('alert').innerText(),/This door is locked right now/)
  assert.equal(await page.getByRole('button',{name:'Try again'}).count(),0)
  await page.getByRole('alert').getByRole('link',{name:'Back to calendar'}).click()
  await page.locator('.doors').waitFor()
  for(const path of ['/admin','/admin/login','/login','/auth/confirm']){
    await page.goto(url(demo,path))
    await page.waitForURL('**/demo')
    await page.locator('.doors').waitFor()
  }
  await context.close()
  log('Public demo: all twelve available doors, twelve locked, slideshows, gated photos, polls, riddles, tracking/gift email simulations, gift codes, reset and service worker passed.')
}


async function testDemoRetries() {
  if(!demo || browserType !== chromium) return
  const context=await browser.newContext({serviceWorkers:'block'})
  const page=await context.newPage()
  let opens=0
  const openUrls=[]
  await page.route('**/api/years/2026/days/2/open*',route=>{
    opens++
    openUrls.push(route.request().url())
    if(opens===1) return route.abort('connectionreset')
    if(opens===2) return route.fulfill({status:503,body:'Temporary error'})
    return route.continue()
  })
  await page.goto(url(demo,'/years/2026/days/2'))
  await page.getByText('Make a cup of cocoa and share a favorite winter memory.').waitFor()
  assert.equal(opens,3)
  assert.notEqual(openUrls[1],openUrls[2], 'Retry must use a fresh URL')
  let lostOpens=0
  await page.route('**/api/years/2026/days/4/open*',async route=>{
    lostOpens++
    const result=await route.fetch()
    assert.equal(result.status(),200)
    await route.abort('connectionreset')
  })
  await page.goto(url(demo,'/years/2026/days/4'))
  await page.locator('#block-after-email').waitFor()
  assert.equal(lostOpens,1,'A successful open with a lost response should recover via the saved door')
  await page.goto(url(demo,'/years/2026/days/5'))
  const attempts=[]
  await page.route('**/api/years/2026/days/5/challenges/trivia/attempts*',async route=>{
    attempts.push(route.request().postDataJSON())
    if(attempts.length===1) {
      // Submit a real answer from our isolated test session, but lose its response in the browser.
      const result=await route.fetch()
      assert.equal(result.status(),200)
      await route.abort('connectionreset')
    } else await route.continue()
  })
  await page.locator('#block-trivia').getByRole('radio',{name:'Four'}).check()
  await page.locator('#block-trivia').getByRole('button',{name:'Submit answer'}).click()
  await page.getByText('4 attempts left',{exact:true}).waitFor()
  assert.equal(attempts.length,2)
  assert.equal(attempts[0].requestId,attempts[1].requestId)
  await page.locator('#block-trivia').getByRole('radio',{name:'Six'}).check()
  await page.locator('#block-trivia').getByRole('button',{name:'Submit answer'}).click()
  await page.locator('#block-gift').waitFor()
  assert.notEqual(attempts[2].requestId,attempts[0].requestId)
  await context.close()
  log('Connection recovery: fresh retry URLs after reset/503; a lost successful open is restored from saved state; a lost answer response deducts only one attempt.')
}

function fixture(recipient, mediaIds, gifts, label) {
  const days = {}
  const choices = [{ id: 'yes', label: 'Correct choice' }, { id: 'no', label: 'Wrong choice' }]
  for (let day = 1; day <= 24; day++) {
    const mark = `${label} December ${day}`
    const b = (type, id, requires, fields) => ({ type, id, requires, ...fields })
    const message = (id = 'note', requires = null) => b('message', id, requires, { text: `${mark} — ${id}` })
    const rich = (id = 'rich', requires = null) => b('message', id, requires, { text: '**Fictional bold** and *italic*', format: 'markdown' })
    const reveal = (id, requires) => b('reveal', id, requires, { text: `${mark} — revealed ${id}` })
    const poll = (id, requires = null) => b('poll', id, requires, { prompt: `Choose one: ${id}`, choices })
    const trivia = (id, requires = null, maxAttempts = 3) => b('trivia', id, requires, { prompt: `Trivia: ${id}`, choices, correctChoiceId: 'yes', maxAttempts, hints: [{ afterAttempts: 1, text: 'Choose the correct choice.' }] })
    const riddle = (id, requires = null, maxAttempts = 3) => b('riddle', id, requires, { prompt: `Riddle: ${id}`, acceptedAnswers: ['snowflake'], maxAttempts, hints: [{ afterAttempts: 1, text: 'Think of snow.' }] })
    const email = (id, requires = null) => b('email', id, requires, { subject: `${mark} ${id}`, text: `Fictional email ${id}` })
    const link = (id, requires = null) => b('link', id, requires, { label: `Fictional link ${id}`, url: 'https://example.test/' })
    const photo = (i, id) => ({ mediaId: mediaIds[i], alt: `${mark} ${id}`, caption: `Caption ${id}` })
    const image = (id, requires = null) => b('image', id, requires, { photo: photo(0, id) })
    const gallery = (id, requires = null) => b('gallery', id, requires, { photos: [photo(0, id+'-a'), photo(1, id+'-b')] })
    const gift = (id, requires = null) => {
      const ref = `qa-${recipient.id.slice(0,12)}-${day}-${id}`
      gifts[ref] = { recipientId: recipient.id, date: date(day), blockId: id, code: `FICTIONAL-${label}-${day}-${id}` }
      return b('gift', id, requires, { brand: 'Fictional shop', amount: 'One imaginary gift', message: `Sample ${id}`, giftRef: ref })
    }
    const patterns = [
      () => [message()],
      () => [rich(), link('link'), image('photo'), gallery('gallery')],
      () => [poll('poll'), riddle('riddle','poll'), gift('gift','riddle'), reveal('reveal','riddle')],
      () => [trivia('trivia'), email('mail','trivia'), reveal('reveal','mail'), link('link','mail')],
      () => [email('mail'), trivia('trivia','mail'), gallery('gallery','trivia'), gift('gift','trivia')],
      () => [trivia('trivia'), poll('poll'), message('reward-a','trivia'), image('reward-b','poll'), email('mail','poll')],
      () => [email('mail-a'), email('mail-b','mail-a'), poll('poll','mail-b'), reveal('reveal','poll')],
      () => [riddle('riddle'), email('mail','riddle'), gift('gift','mail'), link('link','riddle')],
      () => [gift('gift'), trivia('trivia'), image('photo','trivia'), message('after','trivia')],
      () => [trivia('exhaust-trivia',null,2), gift('gift','exhaust-trivia'), message('independent')],
      () => [riddle('exhaust-riddle',null,1), reveal('locked','exhaust-riddle'), poll('poll'), image('photo','poll')],
      () => [image('first'), poll('poll'), email('mail','poll'), riddle('riddle','mail'), trivia('trivia','riddle'), gift('gift','trivia'), reveal('reveal','trivia')],
      () => [email('mail-a'), email('mail-b'), message('a','mail-a'), image('b','mail-b'), poll('poll','mail-b')],
      () => [poll('poll'), gallery('gallery','poll'), trivia('trivia','poll'), email('mail','trivia'), gift('gift','mail')],
      () => [riddle('riddle'), gift('gift-a','riddle'), email('mail','riddle'), gift('gift-b','mail')],
      () => [trivia('trivia'), riddle('riddle'), reveal('a','trivia'), reveal('b','riddle'), email('mail','trivia')],
      () => [message(), email('mail'), rich('rich','mail'), image('photo','mail')],
      () => [poll('poll'), trivia('trivia','poll'), riddle('riddle','trivia'), email('mail','riddle'), gallery('gallery','mail')],
      () => [gift('gift-a'), image('photo'), gift('gift-b'), email('mail'), reveal('reveal','mail')],
      () => [email('mail-a'), riddle('riddle','mail-a'), email('mail-b','riddle'), trivia('trivia','mail-b'), gift('gift','trivia')],
      () => [poll('poll-a'), poll('poll-b'), message('a','poll-a'), email('mail','poll-b'), gallery('gallery','mail')],
      () => [riddle('riddle'), image('photo','riddle'), gallery('gallery','riddle'), link('link','riddle'), rich('rich','riddle')],
      () => [email('mail'), trivia('exhaust-trivia','mail',2), gift('gift','exhaust-trivia'), riddle('riddle','mail'), reveal('reveal','riddle')],
      () => [rich(), poll('poll'), email('mail','poll'), riddle('riddle','mail'), gift('gift','riddle'), gallery('gallery','riddle'), reveal('reveal','riddle')]
    ]
    days[date(day)] = { blocks: patterns[day - 1]() }
  }
  return { recipientId: recipient.id, days }
}

async function adminContext() {
  const context = await browser.newContext(stateFile ? { storageState: await readFile(stateFile, 'utf8').then(JSON.parse).catch(() => undefined) } : {})
  const page = await context.newPage()
  track(page)
  const status = await context.request.get(url(preview,'/api/admin/me'))
  if (status.status() !== 200) {
    assert.ok(linkFile, 'An admin link or valid admin state file is required.')
    await confirm(page, (await readFile(linkFile, 'utf8')).trim(), '**/admin')
  }
  const me = await api(context, preview, '/api/admin/me')
  assert.equal(me.preview, true, 'Only a fictional Preview instance is supported.')
  assert.equal(me.year, year, 'This fixture targets the 2026 preview.')
  if (stateFile) await writeFile(stateFile, JSON.stringify(await context.storageState()), { mode: 0o600 })
  return { context, page }
}
async function loginRecipient(admin, recipient) {
  const recipientState = stateFile ? stateFile + '.' + recipient.label.toLowerCase() : undefined
  const device = recipient.auto ? {viewport:{width:1280,height:800}}
    : browserType === chromium ? devices['Pixel 7']
    : browserType === webkit ? devices['iPhone 15']
    : {viewport:{width:390,height:844}}
  const context = await browser.newContext({
    ...device,
    ...(recipientState ? {storageState:await readFile(recipientState,'utf8').then(JSON.parse).catch(()=>undefined)} : {})
  })
  const page = await context.newPage()
  track(page)
  const existing = await context.request.get(url(preview,'/api/me'))
  if (existing.status() === 200) {
    assert.equal((await existing.json()).displayName,recipient.displayName)
    await page.goto(url(preview,'/years/2026'))
    await page.getByRole('heading', {name: `Welcome, ${recipient.displayName}!`}).waitFor()
    return {context,page}
  }
  await page.goto(url(preview,'/login'))
  await page.getByRole('textbox', { name: 'Email address' }).fill(recipient.email)
  await page.getByRole('button', { name: 'Email me a sign-in link' }).click()
  await page.getByRole('heading', {name:'Check your inbox'}).waitFor()
  const mail = await api(admin, preview, '/api/admin/preview-mail')
  const message = mail.find(m => m.email === recipient.email && m.subject.includes('sign-in link'))
  assert.ok(message, `No captured magic link for ${recipient.label}`)
  const link = message.text.split(/\s+/).find(t => t.startsWith(preview+'/auth/confirm#'))
  assert.ok(link)
  await confirm(page, link, '**/years/2026')
  if(recipientState) await writeFile(recipientState,JSON.stringify(await context.storageState()),{mode:0o600})
  await page.getByRole('heading', {name: `Welcome, ${recipient.displayName}!`}).waitFor()
  return {context,page}
}

async function setup(admin) {
  // Compare the actual published content before adding test accounts. Existing user drafts must not be published by this runner.
  const before = await api(admin, preview, '/api/admin/season/draft')
  assert.ok(publishedFile, 'A current publication snapshot is required before modifying the shared preview.')
  assert.deepEqual(normalize(before.content), normalize(JSON.parse(await readFile(publishedFile,'utf8'))), 'Draft differs from the approved publication; stop before modifying it.')
  const accounts = await api(admin, preview, '/api/admin/recipients')
  const recipients = []
  for (const auto of [true,false]) {
    const label = auto ? 'AUTO' : 'MANUAL'
    const email = `e2e-${label.toLowerCase()}@example.test`
    const displayName = `QA ${label}`
    const timeZone = auto ? 'America/Chicago' : 'Pacific/Kiritimati'
    const testNow = auto ? '2026-12-24T18:00:00Z' : '2026-12-24T00:00:00Z'
    let account = accounts.find(a => a.email === email)
    if (account) {
      assert.equal(account.isTest,true)
      await post(admin, preview, `/api/admin/recipients/${account.id}/reset`, {})
      await post(admin, preview, `/api/admin/recipients/${account.id}/test-clock`, {testNow})
      account = await api(admin, preview, `/api/admin/recipients/${account.id}`, {method:'PUT', data:{displayName,timeZone,active:true,automaticEmail:auto,profileRevision:account.profileRevision??0}})
    } else {
      account = await post(admin,preview,'/api/admin/recipients',{email,displayName,timeZone,isTest:true,testNow})
      account = await api(admin,preview,`/api/admin/recipients/${account.id}`,{method:'PUT',data:{displayName,timeZone,active:true,automaticEmail:auto,profileRevision:account.profileRevision??0}})
    }
    recipients.push({...account,auto,label})
  }
  const snapshot = await api(admin, preview, '/api/admin/season/draft')
  assert.equal(snapshot.revision,before.revision,'Draft changed during test setup.')
  if (process.env.COUNTDOWN_REUSE_QA === '1') {
    for (const recipient of recipients) {
      recipient.calendar = snapshot.content.season.calendars.find(c=>c.recipientId===recipient.id)
      assert.ok(recipient.calendar, 'QA calendar must already be published.')
    }
    log('Reset the two published QA calendars for another independent run.')
    return recipients
  }
  const content = structuredClone(snapshot.content)
  for (const recipient of recipients) {
    content.season.calendars = content.season.calendars.filter(c=>c.recipientId!==recipient.id)
    for (const [key,gift] of Object.entries(content.gifts)) if (gift.recipientId===recipient.id) delete content.gifts[key]
  }
  // Canvas generates two valid images with different colors, so gallery loading is observable.
  const imagePage = await admin.newPage()
  await imagePage.goto(url(preview,'/admin'))
  const mediaIds = []
  for (const color of ['#c03030','#309050']) {
    const data = await imagePage.evaluate(color=>{
      const canvas=document.createElement('canvas'); canvas.width=80;canvas.height=60
      const ctx=canvas.getContext('2d');ctx.fillStyle=color;ctx.fillRect(0,0,80,60)
      return canvas.toDataURL('image/png').split(',')[1]
    },color)
    const media = await api(admin,preview,'/api/admin/media',{method:'POST',data:Buffer.from(data,'base64'),contentType:'image/png'})
    mediaIds.push(media.mediaId)
  }
  await imagePage.close()
  for (const recipient of recipients) {
    const calendar = fixture(recipient,mediaIds,content.gifts,recipient.label)
    recipient.calendar = calendar
    content.season.calendars.push(calendar)
  }
  const draft = await api(admin,preview,'/api/admin/season/draft',{method:'PUT',data:{content,revision:snapshot.revision}})
  const saved = await post(admin,preview,'/api/admin/season/publish',{revision:draft.revision,publishedRevision:draft.publishedRevision})
  assert.ok(saved.publishedRevision)
  log('Published 48 fictional test doors with 24 distinct block orders, preserving all existing calendars.')
  return recipients
}

const gate = b => ['poll','trivia','riddle','email'].includes(b.type)
const imageTypes = ['image','gallery']
function projected(blocks, completed, auto) {
  const visible = []
  for (const block of blocks) {
    if (block.requires && !completed.has(block.requires)) continue
    visible.push(block)
    if (auto && block.type === 'email') completed.add(block.id)
  }
  return visible
}
async function checkVisual(page, visible, completed, label) {
  await blockIds(page,visible.map(b=>b.id),label)
  for (const block of visible) {
    const article=page.locator('#block-'+block.id)
    if (imageTypes.includes(block.type)) {
      const expected = block.type==='gallery' ? block.photos.length : 1
      await checkPhotos(page,block.id,expected)
    }
    if (block.type==='link') assert.equal(await article.getByRole('link').getAttribute('href'),block.url)
    if (block.type==='gift') assert.ok((await article.locator('code').textContent()).startsWith('FICTIONAL-'))
    if (block.type==='email' && completed.has(block.id)) await article.getByRole('heading',{name:'Email sent'}).waitFor()
  }
}
async function verifyDoor(recipient, session, day) {
  const {context,page}=session
  const blocks=recipient.calendar.days[date(day)].blocks
  const label=`${recipient.label} day ${day}`
  const completed=new Set(), exhausted=new Set()
  // Start from the actual calendar navigation on every door.
  await page.getByRole('link',{name:`December ${day}, available`}).click()
  let visible=projected(blocks,completed,recipient.auto)
  await checkVisual(page,visible,completed,label)
  // Complete independent branches in reverse order, to exercise gates independently of display order.
  for (;;) {
    const actionable=visible.filter(b=>gate(b) && !completed.has(b.id) && !exhausted.has(b.id))
    if (!actionable.length) break
    const block=actionable.at(-1)
    const article=page.locator('#block-'+block.id)
    if (block.type==='email') {
      await article.getByRole('button',{name:'Send this email'}).click()
      await article.getByRole('heading',{name:'Email sent'}).waitFor()
      completed.add(block.id)
    } else {
      const wrong=block.id.startsWith('exhaust') ? block.maxAttempts : block.type==='poll' ? 0 : 1
      for (let attempt=1;attempt<=wrong;attempt++) {
        if(block.type==='riddle') await article.getByRole('textbox').fill('incorrect')
        else await article.getByRole('radio',{name:'Wrong choice'}).check()
        await article.getByRole('button',{name:'Submit answer'}).click()
        const remaining=block.maxAttempts-attempt
        if(remaining>0) await article.getByText(`${remaining} ${remaining===1?'attempt':'attempts'} left`,{exact:true}).waitFor()
        else await article.getByText('No attempts left. Ask the calendar owner for help.').waitFor()
        await blockIds(page,visible.map(b=>b.id),label+' wrong answer')
        if (remaining>0) await article.getByText('Hint:',{exact:false}).waitFor()
      }
      if(block.id.startsWith('exhaust')) exhausted.add(block.id)
      else {
        if(block.type==='riddle') await article.getByRole('textbox').fill(' Snowflkae! ')
        else await article.getByRole('radio',{name:block.type==='poll'?'Wrong choice':'Correct choice'}).check()
        await article.getByRole('button',{name:'Submit answer'}).click()
        await article.getByText(block.type==='poll'?'Your choice is saved!':'You got it!',{exact:false}).waitFor()
        completed.add(block.id)
      }
    }
    visible=projected(blocks,completed,recipient.auto)
    await checkVisual(page,visible,completed,label)
  }
  for (const gift of visible.filter(b=>b.type==='gift')) {
    const article=page.locator('#block-'+gift.id)
    assert.equal(await article.getByText('Gift emailed.',{exact:true}).count(),0,label+' gift feedback belongs to its own card')
    const button=article.getByRole('button',{name:'Email my gift'})
    const endpoint=`${base}/days/${day}/gifts/${gift.id}/send`
    for(let repeat=0;repeat<2;repeat++) {
      const [response]=await Promise.all([
        page.waitForResponse(r=>new URL(r.url()).pathname===endpoint&&r.request().method()==='POST'),
        button.click()
      ])
      assert.equal(response.status(),200)
      assert.equal((await response.json()).state,'sent')
      await article.getByText('Gift emailed.',{exact:true}).waitFor()
      await page.waitForFunction(id=>!document.querySelector('#block-'+id+' button.secondary')?.disabled,gift.id)
    }
    const code=await article.locator('code').textContent()
    recipient.expectedMessages.push({subject:'Your DayDropCal gift',includes:code})
  }
  for(const email of visible.filter(b=>b.type==='email')) recipient.expectedMessages.push({subject:email.subject,includes:email.text})
  // Confirm the actual persisted projection, rather than just rendered UI, has the expected order.
  const persisted=await api(context,preview,`${base}/days/${day}`)
  assert.deepEqual(persisted.blocks.map(b=>b.id),visible.map(b=>b.id),label)
  for (const block of persisted.blocks) {
    if (block.type==='email') assert.equal(block.emailSent,true,label)
    if (['poll','trivia','riddle'].includes(block.type)) assert.equal(block.completed,completed.has(block.id),label)
  }
  // Revisit using a real navigation and, periodically, a full reload.
  if(day%4===0) {
    await page.reload()
    await checkVisual(page,visible,completed,label+' reload')
  }
  await page.getByRole('link',{name:'All doors'}).click()
  await page.getByRole('link',{name:`December ${day}, opened`}).waitFor()
  log(`PASS ${label}: ${visible.length} visible blocks, ${completed.size} completed gates, ${exhausted.size} exhausted.`)
}

async function testConcurrentAdministrators(owner,ownerPage) {
  const recipient=(await api(owner,preview,'/api/admin/recipients')).find(a=>a.email==='e2e-studio@example.test')
  assert.ok(recipient?.isTest,'Concurrent admin testing requires the fictional QA Studio recipient.')
  const initialDraft=await api(owner,preview,'/api/admin/season/draft')
  const initialWelcome=await api(owner,preview,'/api/admin/welcome')
  const original=initialDraft.content.season.calendars.find(c=>c.recipientId===recipient.id)
  assert.ok(original)
  const touched=[20,21,22]
  assert.ok(touched.every(n=>!(initialDraft.frozenDays[recipient.id]??[]).includes(n)))
  let coAdmin, coPage, coId
  try {
    await ownerPage.goto(url(preview,'/admin'))
    await ownerPage.getByRole('button',{name:'Administrators',exact:true}).click()
    const existing=(await api(owner,preview,'/api/admin/administrators')).find(a=>a.email===recipient.email)
    if(existing){
      coId=existing.id
      if(!existing.active)await api(owner,preview,'/api/admin/administrators/'+coId+'/access',{method:'PUT',data:{active:true}})
      await ownerPage.getByRole('button',{name:'Refresh administrators'}).click()
    }else{
      await ownerPage.getByLabel('Display name',{exact:true}).fill('QA Co-administrator')
      await ownerPage.getByLabel('Email address',{exact:true}).fill(recipient.email)
      await ownerPage.getByRole('button',{name:'Add administrator',exact:true}).click()
      await ownerPage.getByText('Administrator added. Share the sign-in link below.',{exact:true}).waitFor()
      coId=(await api(owner,preview,'/api/admin/administrators')).find(a=>a.email===recipient.email).id
    }
    assert.notEqual(coId,recipient.id)
    coAdmin=await browser.newContext({viewport:{width:390,height:844}})
    coPage=await coAdmin.newPage();track(coPage)
    await coPage.goto(url(preview,'/admin/login'))
    await coPage.getByLabel('Email address',{exact:true}).fill(recipient.email)
    await coPage.getByRole('button',{name:'Email me a sign-in link'}).click()
    await coPage.getByRole('heading',{name:'Check your inbox',exact:true}).waitFor()
    const messages=await api(owner,preview,'/api/admin/preview-mail')
    const mail=messages.find(m=>m.email===recipient.email&&m.subject.includes('sign-in link')&&m.text.includes('purpose=admin'))
    assert.ok(mail)
    const link=mail.text.split(/\s+/).find(t=>t.startsWith(preview+'/auth/confirm#'))
    await confirm(coPage,link,'**/admin')
    assert.equal((await api(coAdmin,preview,'/api/admin/me')).isOwner,false)
    assert.equal(await coPage.getByRole('button',{name:'Administrators',exact:true}).count(),0)
    await api(coAdmin,preview,'/api/admin/administrators',{expected:403})
    await api(coAdmin,preview,'/api/admin/preview-mail',{expected:403})
    assert.equal(await coPage.getByRole('button',{name:'Preview mailbox',exact:true}).count(),0)
    const studio=async page=>{
      await page.getByRole('button',{name:'Calendar studio',exact:true}).click()
      await page.locator('.editor-panel select').first().selectOption(recipient.id)
      await page.locator('.editor-days button').first().waitFor()
    }
    await Promise.all([studio(ownerPage),studio(coPage)])
    log('Both independent administrator sessions opened the shared studio.')
    const edit=async(page,n,value)=>{
      await page.locator('.editor-days button').nth(n-1).click()
      const field=page.locator('.editor-card').first().getByLabel('Message',{exact:true})
      if(!await field.count()){
        await page.getByLabel('Content type',{exact:true}).selectOption('message')
        await page.getByRole('button',{name:'Add item',exact:true}).click()
      }
      await field.fill(value)
      return field
    }
    const save=page=>page.getByRole('button',{name:'Save draft',exact:true}).click()
    const reload=async page=>{
      await page.getByRole('button',{name:'Reload draft',exact:true}).click()
      await page.getByRole('button',{name:'Save draft',exact:true}).waitFor()
    }
    await edit(ownerPage,20,'Fictional owner edit')
    await edit(coPage,21,'Fictional co-admin edit')
    await save(ownerPage)
    await ownerPage.getByText('Draft saved.',{exact:true}).waitFor()
    await save(coPage)
    await coPage.getByText(/Other administrators’ non-overlapping changes were merged/).waitFor()
    log('Concurrent disjoint-door edits merged.')
    let shared=(await api(owner,preview,'/api/admin/season/draft')).content.season.calendars.find(c=>c.recipientId===recipient.id)
    assert.equal(shared.days[date(20)].blocks[0].text,'Fictional owner edit')
    assert.equal(shared.days[date(21)].blocks[0].text,'Fictional co-admin edit')
    const ownerField=ownerPage.locator('.editor-card').first().getByLabel('Message',{exact:true})
    await ownerField.focus()
    await ownerPage.getByText('Updated to the latest shared draft.',{exact:true}).waitFor({timeout:45000})
    assert.equal(await ownerField.evaluate(el=>document.activeElement===el),true,'Background refresh must not steal editor focus')
    await ownerPage.locator('.editor-days button').nth(20).click()
    assert.equal(await ownerPage.locator('.editor-card').first().getByLabel('Message',{exact:true}).inputValue(),'Fictional co-admin edit')
    await reload(ownerPage);await reload(coPage)
    await edit(ownerPage,22,'Fictional same day owner')
    const unsaved=await edit(coPage,22,'Fictional same day co-admin')
    await save(ownerPage)
    await ownerPage.getByText('Draft saved.',{exact:true}).waitFor()
    await save(coPage)
    await coPage.getByText(/Another administrator changed.*December 22/).waitFor()
    assert.equal(await unsaved.inputValue(),'Fictional same day co-admin')
    shared=(await api(owner,preview,'/api/admin/season/draft')).content.season.calendars.find(c=>c.recipientId===recipient.id)
    assert.equal(shared.days[date(22)].blocks[0].text,'Fictional same day owner')
    await coPage.evaluate(()=>window.dispatchEvent(new PageTransitionEvent('pagehide')))
    const accept=dialog=>dialog.accept();coPage.on('dialog',accept)
    try{await coPage.reload()}finally{coPage.off('dialog',accept)}
    await coPage.getByText(/Recovered your edits/).waitFor()
    assert.equal(await coPage.locator('.editor-card').first().getByLabel('Message',{exact:true}).inputValue(),'Fictional same day co-admin')
    coPage.once('dialog',dialog=>dialog.accept());await reload(coPage)
    await ownerPage.getByRole('button',{name:'Welcome page',exact:true}).click()
    await coPage.getByRole('button',{name:'Welcome page',exact:true}).click()
    await ownerPage.getByLabel('Welcome heading',{exact:true}).fill('Fictional owner welcome')
    await coPage.getByLabel('Welcome heading',{exact:true}).fill('Fictional co-admin welcome')
    await ownerPage.getByRole('button',{name:'Save welcome page',exact:true}).click()
    await ownerPage.getByText('Welcome page saved.',{exact:true}).waitFor()
    await coPage.getByRole('button',{name:'Save welcome page',exact:true}).click()
    await coPage.getByText(/Another administrator saved the welcome page/).waitFor()
    assert.equal(await coPage.getByLabel('Welcome heading',{exact:true}).inputValue(),'Fictional co-admin welcome')
    log('Concurrent administrators: distinct desktop/mobile sessions, separate recipient identity, automatic disjoint-door merge, protected overlapping door and welcome edits, and tab-local recovery verified.')
  }finally{
    const current=await api(owner,preview,'/api/admin/season/draft')
    const calendar=current.content.season.calendars.find(c=>c.recipientId===recipient.id)
    const restore=touched.filter(n=>JSON.stringify(calendar.days[date(n)])!==JSON.stringify(original.days[date(n)])).map(n=>({recipientId:recipient.id,day:n,definition:original.days[date(n)]}))
    if(restore.length)await api(owner,preview,'/api/admin/season/draft',{method:'PATCH',data:{revision:current.revision,addedRecipients:[],days:restore,gifts:{}}})
    const latestWelcome=await api(owner,preview,'/api/admin/welcome')
    await api(owner,preview,'/api/admin/welcome',{method:'PUT',data:{...initialWelcome,revision:latestWelcome.revision??null}})
    if(coId){
      await ownerPage.getByRole('button',{name:'Administrators',exact:true}).click()
      const row=ownerPage.locator('.administrator-row').filter({hasText:recipient.email})
      await row.waitFor()
      if(await row.getByRole('button',{name:'Remove access',exact:true}).count()){
        ownerPage.once('dialog',dialog=>dialog.accept())
        await row.getByRole('button',{name:'Remove access',exact:true}).click()
        await row.getByRole('button',{name:'Restore access',exact:true}).waitFor()
      }
      if(coAdmin){
        await api(coAdmin,preview,'/api/admin/me',{expected:401})
        await coPage.goto(url(preview,'/admin'))
        await coPage.getByRole('heading',{name:'Administrator sign in',exact:true}).waitFor()
        await coAdmin.close()
      }
      assert.equal((await api(owner,preview,'/api/admin/me')).isOwner,true)
      log('Owner removal revokes the co-administrator session while the owner remains signed in.')
    }
  }
}

async function testWelcome(admin,page) {
  const original=await api(admin,preview,'/api/admin/welcome')
  assert.ok(typeof original.heading==='string' && original.hero,'Welcome settings must be returned as JSON')
  const recipient=(await api(admin,preview,'/api/admin/recipients')).find(a=>a.email==='e2e-studio@example.test')
  assert.ok(recipient?.isTest,'Welcome testing requires the fictional QA Studio calendar.')
  const anon=await browser.newContext()
  try {
    await page.goto(url(preview,'/admin'))
    await page.getByRole('button',{name:'Welcome page',exact:true}).click()
    await page.getByLabel('Welcome heading',{exact:true}).fill('Welcome to our fictional countdown!')
    await page.getByLabel('Welcome message',{exact:true}).fill('A fictional greeting. Sign in with your email.')
    await page.getByLabel('Small heading',{exact:true}).fill('Signed-in fictional tagline')
    await page.getByLabel('Calendar title',{exact:true}).fill('Our fictional')
    await page.getByLabel('Second title line (optional)',{exact:true}).fill('Countdown')
    await page.getByLabel('Calendar description',{exact:true}).fill('Signed-in fictional description')
    await page.getByRole('button',{name:'Save welcome page',exact:true}).click()
    await page.getByText('Welcome page saved.',{exact:true}).waitFor()
    const publicSettings=await api(anon,preview,'/api/welcome')
    assert.deepEqual(publicSettings,{heading:'Welcome to our fictional countdown!',message:'A fictional greeting. Sign in with your email.'})
    const login=await anon.newPage()
    await login.goto(preview)
    await login.getByRole('heading',{name:'Welcome to our fictional countdown!',exact:true}).waitFor()
    await login.getByText('A fictional greeting. Sign in with your email.',{exact:true}).waitFor()
    assert.equal(await login.getByText('Signed-in fictional description',{exact:true}).count(),0)
    const adminLink=login.getByRole('link',{name:'Administrator sign in',exact:true})
    assert.equal(await adminLink.count(),1)
    assert.equal(await adminLink.evaluate(el=>!!el.closest('article')),false)
    assert.ok(await adminLink.evaluate(el=>parseFloat(getComputedStyle(el).fontSize))<16)
    assert.equal(await login.getByRole('link',{name:'Harder Labs'}).getAttribute('href'),'https://harder.dev/')
    await login.getByLabel('Email address',{exact:true}).fill('not-a-recipient@example.test')
    await login.getByRole('button',{name:'Email me a sign-in link'}).click()
    await login.getByRole('heading',{name:'Check your inbox',exact:true}).waitFor()
    assert.equal(await adminLink.count(),0)
    assert.equal(await login.getByRole('link',{name:'Harder Labs'}).count(),1)
    const session=await loginRecipient(admin,{...recipient,label:'STUDIO',auto:true})
    try {
      await session.page.setViewportSize({width:997,height:930})
      await session.page.getByText('Signed-in fictional tagline',{exact:true}).waitFor()
      await session.page.getByRole('heading',{name:/Our fictional.*Countdown/}).waitFor()
      await session.page.getByText('Signed-in fictional description',{exact:true}).waitFor()
      await session.page.locator('.progress-panel').getByText('December 2026',{exact:true}).waitFor()
      // The practice banner normally separates these elements. Remove it only
      // in this browser's DOM to check the ordinary recipient layout as well.
      await session.page.locator('.demo-banner').evaluate(el=>el.remove())
      const gap=await session.page.evaluate(()=>document.querySelector('.doors').getBoundingClientRect().top-document.querySelector('.progress-panel').getBoundingClientRect().bottom)
      assert.ok(gap>=11&&gap<=14,'Normal desktop calendar needs a small gap: '+gap)
      assert.equal(await session.page.getByRole('link',{name:'Harder Labs'}).getAttribute('href'),'https://harder.dev/')
    } finally {await session.context.close()}
    log('Welcome settings: personalized sign-in and recipient hero, public-only projection, discreet admin link, no link after requesting email, footer credit, and desktop door spacing verified.')
  } finally {
    const latest=await api(admin,preview,'/api/admin/welcome')
    await api(admin,preview,'/api/admin/welcome',{method:'PUT',data:{...original,revision:latest.revision??null}})
    await anon.close()
  }
}

async function testInvitation(admin,page) {
  const recipient=(await api(admin,preview,'/api/admin/recipients')).find(a=>a.email==='e2e-studio@example.test')
  assert.ok(recipient?.isTest,'Invitation testing requires the published fictional QA Studio calendar.')
  const initial=(await api(admin,preview,'/api/admin/preview-mail')).filter(m=>m.email===recipient.email)
  const before=new Set(initial.map(mailKey))
  await page.goto(url(preview,'/admin'))
  await page.getByRole('button',{name:'Recipients & test calendars'}).click()
  const card=page.locator('article').filter({has:page.getByText(recipient.email,{exact:true})})
  const open=()=>card.getByRole('button',{name:'Send invitation',exact:true}).click()
  await page.setViewportSize({width:390,height:844})
  await open()
  const dialog=page.getByRole('dialog',{name:'Send invitation'})
  await dialog.waitFor()
  const body=dialog.getByLabel('Invitation message',{exact:true})
  const initialText=await body.inputValue()
  assert.ok(initialText.includes(recipient.displayName))
  assert.ok(initialText.includes(preview+'/'))
  assert.ok(!initialText.includes('/auth/confirm#'))
  await dialog.getByRole('button',{name:'Preview',exact:true}).click()
  const link=dialog.locator('.rich-editor-preview a')
  await link.waitFor()
  assert.equal(await link.getAttribute('href'),preview+'/')
  await dialog.getByRole('button',{name:'Write',exact:true}).click()
  const edited='Hi QA Studio! **A fictional invitation.**\n\n'+preview+'/'
  await body.fill(edited)
  if(browserType===chromium) {
    await admin.grantPermissions(['clipboard-read','clipboard-write'])
    await dialog.getByRole('button',{name:'Copy Invitation'}).click()
    await dialog.getByText('Invitation copied.',{exact:true}).waitFor()
    assert.equal(await page.evaluate(()=>navigator.clipboard.readText()),edited)
  }
  await dialog.getByRole('button',{name:'Cancel',exact:true}).click()
  await dialog.waitFor({state:'detached'})
  const afterCancel=(await api(admin,preview,'/api/admin/preview-mail')).filter(m=>m.email===recipient.email&&!before.has(mailKey(m)))
  assert.equal(afterCancel.length,0,'Copy and Cancel must not send mail')
  await open()
  assert.equal(await body.inputValue(),initialText)
  await dialog.getByLabel('Email subject').fill('DayDropCal fictional invitation')
  await body.fill(edited)
  await dialog.getByRole('button',{name:'Send Email',exact:true}).click()
  await dialog.waitFor({state:'detached'})
  await page.getByText('Invitation sent to '+recipient.displayName+'.',{exact:true}).waitFor()
  const newMessages=(await api(admin,preview,'/api/admin/preview-mail')).filter(m=>m.email===recipient.email&&!before.has(mailKey(m))&&m.subject==='DayDropCal fictional invitation')
  assert.equal(newMessages.length,1)
  assert.equal(newMessages[0].text,edited)
  assert.ok(newMessages[0].html.includes('<strong>A fictional invitation.</strong>'))
  assert.ok(newMessages[0].html.includes('href="'+preview+'/"'))
  log('Invitation: personalized prefill, clickable preview, edited copy, cancel without send, and one captured email verified on mobile.')
}

async function testPollResults(admin,page) {
  await page.setViewportSize({width:390,height:844})
  await page.goto(url(preview,'/admin'))
  await page.getByRole('button',{name:'Poll results',exact:true}).click()
  await page.getByRole('heading',{name:'Poll results',exact:true}).waitFor()
  const refresh=page.getByRole('button',{name:'Refresh results',exact:true})
  await refresh.waitFor()
  const defaultResults=await api(admin,preview,'/api/admin/poll-results')
  assert.ok(defaultResults.every(p=>!p.isPractice))
  assert.equal(await page.locator('.poll-result').count(),defaultResults.length)
  const practice=page.getByLabel('Include practice calendars')
  await practice.check()
  await refresh.waitFor()
  let all=await api(admin,preview,'/api/admin/poll-results?includePractice=true')
  assert.ok(all.some(p=>p.isPractice),'Expected fictional practice polls from the browser matrix')
  if(!all.some(p=>p.responses.some(r=>r.choiceIndex!=null))) {
    // The practice matrix may have been reset. Cast a real vote on the
    // runner's existing fictional QA calendar rather than mocking results.
    const account=(await api(admin,preview,'/api/admin/recipients')).find(a=>a.email==='e2e-auto@example.test'&&a.isTest&&a.active)
    assert.ok(account,'Expected the published QA AUTO practice calendar')
    const snapshot=await api(admin,preview,'/api/admin/season/draft')
    const calendar=snapshot.content.season.calendars.find(c=>c.recipientId===account.id)
    const entry=Object.entries(calendar.days).find(([,d])=>d.blocks.some(b=>b.type==='poll'&&!b.requires))
    assert.ok(entry,'Expected an ungated fictional poll')
    const [day,definition]=entry
    const block=definition.blocks.find(b=>b.type==='poll'&&!b.requires)
    await post(admin,preview,`/api/admin/recipients/${account.id}/test-clock`,{testNow:day+'T18:00:00Z'})
    const session=await loginRecipient(admin,{...account,label:'AUTO',auto:true})
    try {
      await session.page.goto(url(preview,`/years/2026/days/${Number(day.slice(-2))}`))
      const poll=session.page.locator('#block-'+block.id)
      await poll.getByRole('radio',{name:block.choices[0].label,exact:true}).check()
      await poll.getByRole('button',{name:'Submit answer'}).click()
      await poll.getByText('Your choice is saved!',{exact:false}).waitFor()
    }finally{await session.context.close()}
    await refresh.click()
    await refresh.waitFor()
    all=await api(admin,preview,'/api/admin/poll-results?includePractice=true')
  }
  assert.ok(all.some(p=>p.responses.some(r=>r.choiceIndex!=null)),'Expected at least one saved fictional vote')
  const cards=page.locator('.poll-result')
  assert.equal(await cards.count(),all.length)
  for(let i=0;i<all.length;i++) {
    const poll=all[i], card=cards.nth(i)
    assert.equal(await card.locator('h3').textContent(),poll.prompt)
    const counts=await card.locator('.poll-choice strong').allTextContents()
    assert.deepEqual(counts,poll.choices.map((_,index)=>{
      const n=poll.responses.filter(r=>r.choiceIndex===index).length
      return n+(n===1?' vote':' votes')
    }))
    const rows=await card.locator('.poll-responses li').allTextContents()
    assert.deepEqual(rows,poll.responses.map(r=>r.displayName+(r.choiceIndex==null?'Not answered yet':poll.choices[r.choiceIndex])))
  }
  const dayFilter=page.getByLabel('Calendar day')
  if(await dayFilter.count()) {
    const day=all[0].day
    await dayFilter.selectOption(String(day))
    assert.equal(await cards.count(),all.filter(p=>p.day===day).length)
  }
  assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth),'Poll results should fit a phone screen')
  await refresh.click()
  await refresh.waitFor()
  log('Poll results: default practice exclusion, saved choices, vote totals, day filter, refresh and mobile layout verified.')
}

// Regression: editing only an existing reveal's dependency on an already
// published door must survive save, publish, and a fresh draft fetch.
async function testScopedPublish(admin,page) {
  const before=await api(admin,preview,'/api/admin/season/draft')
  assert.deepEqual(normalize(before.content),normalize(JSON.parse(await readFile(publishedFile,'utf8'))),'Draft differs from the published snapshot.')
  const accounts=await api(admin,preview,'/api/admin/recipients')
  const recipients=[]
  for(const label of ['blocker','recipient']){
    const email='e2e-scope-'+label+'@example.test'
    let account=accounts.find(a=>a.email===email)
    if(!account)account=await post(admin,preview,'/api/admin/recipients',{email,displayName:'QA Scope '+label,timeZone:'UTC',isTest:true,testNow:'2026-12-01T18:00:00Z'})
    assert.ok(account.isTest)
    if(before.content.season.calendars.some(c=>c.recipientId===account.id))await post(admin,preview,`/api/admin/recipients/${account.id}/reset`,{})
    recipients.push(account)
  }
  const [blocker,recipient]=recipients
  const mail={type:'email',id:'mail',requires:null,subject:'Fictional protected email',text:'Fictional original message'}
  const note={type:'message',id:'note',requires:null,text:'Original independent calendar'}
  const draft=await api(admin,preview,'/api/admin/season/draft',{method:'PATCH',data:{revision:before.revision,addedRecipients:recipients.filter(a=>!before.content.season.calendars.some(c=>c.recipientId===a.id)).map(a=>a.id),days:[{recipientId:blocker.id,day:1,definition:{blocks:[mail]}},{recipientId:recipient.id,day:1,definition:{blocks:[note]}}],gifts:{}}})
  const publication=await post(admin,preview,'/api/admin/season/publish',{revision:draft.revision,publishedRevision:draft.publishedRevision})
  const blockerSession=await loginRecipient(admin,{...blocker,label:'SCOPE-BLOCKER',auto:true})
  try{
    await blockerSession.page.goto(url(preview,'/years/2026/days/1'))
    await blockerSession.page.getByRole('heading',{name:'Email sent'}).waitFor()
  }finally{await blockerSession.context.close()}
  const edited=await api(admin,preview,'/api/admin/season/draft',{method:'PATCH',data:{revision:publication.revision,addedRecipients:[],days:[{recipientId:blocker.id,day:1,definition:{blocks:[{...mail,subject:'Conflicting protected edit'}]}},{recipientId:recipient.id,day:1,definition:{blocks:[{...note,text:'Independent recipient update'}]}}],gifts:{}}})
  await post(admin,preview,'/api/admin/season/publish',{revision:edited.revision,publishedRevision:edited.publishedRevision},400)
  await page.goto(url(preview,'/admin'))
  await page.getByRole('button',{name:'Calendar studio',exact:true}).click()
  await page.locator('.editor-panel select').first().selectOption(recipient.id)
  page.once('dialog',dialog=>dialog.accept())
  await page.getByRole('button',{name:'Publish selected calendar',exact:true}).click()
  await page.getByText('Calendar published for '+recipient.displayName+'. Other recipients’ drafts were not published.',{exact:true}).waitFor()
  const visit=await loginRecipient(admin,{...recipient,label:'SCOPE-RECIPIENT',auto:true})
  try{
    await visit.page.goto(url(preview,'/years/2026/days/1'))
    await visit.page.getByText('Independent recipient update',{exact:true}).waitFor()
  }finally{await visit.context.close()}
  const stillDraft=await api(admin,preview,'/api/admin/season/draft')
  assert.equal(stillDraft.content.season.calendars.find(c=>c.recipientId===blocker.id).days[date(1)].blocks[0].subject,'Conflicting protected edit')
  await page.locator('.editor-panel select').first().selectOption(blocker.id)
  page.once('dialog',dialog=>dialog.accept())
  await page.getByRole('button',{name:'Discard selected draft changes',exact:true}).click()
  await page.getByText('Unpublished changes discarded for '+blocker.displayName+'. Other calendars were not changed.',{exact:true}).waitFor()
  const restored=await api(admin,preview,'/api/admin/season/draft')
  assert.equal(restored.content.season.calendars.find(c=>c.recipientId===blocker.id).days[date(1)].blocks[0].subject,mail.subject)
  assert.equal(restored.content.season.calendars.find(c=>c.recipientId===recipient.id).days[date(1)].blocks[0].text,'Independent recipient update')
  await post(admin,preview,'/api/admin/season/publish',{revision:restored.revision,publishedRevision:restored.publishedRevision})
  log('Scoped publish: unrelated protected email did not block selected calendar; discard restored only the conflicting recipient.')
}

async function testRetryBudget(admin,page) {
  const before=await api(admin,preview,'/api/admin/season/draft')
  assert.deepEqual(normalize(before.content),normalize(JSON.parse(await readFile(publishedFile,'utf8'))),'Draft differs from the published snapshot.')
  const email='e2e-retry-budget@example.test'
  let recipient=(await api(admin,preview,'/api/admin/recipients')).find(a=>a.email===email)
  if(!recipient)recipient=await post(admin,preview,'/api/admin/recipients',{email,displayName:'QA Retry budget',timeZone:'UTC',isTest:true,testNow:'2026-12-02T18:00:00Z'})
  assert.ok(recipient.isTest)
  const existing=before.content.season.calendars.some(c=>c.recipientId===recipient.id)
  if(existing)await post(admin,preview,`/api/admin/recipients/${recipient.id}/reset`,{})
  const giftRef='retry-budget-gift-'+recipient.id
  const blocks=[
    {type:'riddle',id:'riddle',requires:null,prompt:'What falls in winter?',acceptedAnswers:['snowflake'],maxAttempts:5},
    {type:'gift',id:'gift',requires:'riddle',brand:'Fictional shop',amount:'One gift',message:'Your reward',giftRef}
  ]
  const patch=await api(admin,preview,'/api/admin/season/draft',{method:'PATCH',data:{revision:before.revision,addedRecipients:existing?[]:[recipient.id],days:[{recipientId:recipient.id,day:2,definition:{blocks}}],gifts:{[giftRef]:{recipientId:recipient.id,date:date(2),blockId:'gift',code:'FICTIONAL-RETRY-BUDGET'}}}})
  await post(admin,preview,'/api/admin/season/publish',{revision:patch.revision,publishedRevision:patch.publishedRevision})
  const session=await loginRecipient(admin,{...recipient,label:'RETRY-BUDGET',auto:true})
  try {
    const door=url(preview,'/years/2026/days/2')
    await session.page.goto(door)
    for(let i=5;i>0;i--) {
      await session.page.getByRole('textbox',{name:'Your answer'}).fill('wrong answer')
      await session.page.getByRole('button',{name:'Submit answer'}).click()
      if(i>1)await session.page.getByText(`${i-1} ${i===2?'attempt':'attempts'} left`,{exact:true}).waitFor()
    }
    await session.page.getByText('No attempts left. Ask the calendar owner for help.').waitFor()
    assert.equal(await session.page.locator('#block-gift').count(),0)
    await page.goto(url(preview,'/admin'))
    await page.getByRole('button',{name:'Calendar studio',exact:true}).click()
    await page.locator('.editor-panel select').first().selectOption(recipient.id)
    await page.locator('.editor-days button').nth(1).click()
    await page.getByLabel('Maximum tries',{exact:true}).fill('8')
    page.once('dialog',dialog=>dialog.accept())
    await page.getByRole('button',{name:'Publish calendars'}).click()
    await page.getByText('Calendars published.',{exact:true}).waitFor()
    await session.page.reload()
    await session.page.getByText('3 attempts left',{exact:true}).waitFor()
    assert.equal(await session.page.locator('#block-gift').count(),0)
    await session.page.getByRole('textbox',{name:'Your answer'}).fill('snowflake')
    await session.page.getByRole('button',{name:'Submit answer'}).click()
    await session.page.getByText('FICTIONAL-RETRY-BUDGET',{exact:true}).waitFor()
  }finally{await session.context.close()}
  log('Retry budget: exhausted five tries, increased to eight in admin, three more attempts and original gift verified.')
}

async function testGateEdit(admin,page) {
  const before=await api(admin,preview,'/api/admin/season/draft')
  assert.deepEqual(normalize(before.content),normalize(JSON.parse(await readFile(publishedFile,'utf8'))),'Draft differs from the published snapshot.')
  const email='e2e-gate-edit@example.test'
  let recipient=(await api(admin,preview,'/api/admin/recipients')).find(a=>a.email===email)
  if(!recipient)recipient=await post(admin,preview,'/api/admin/recipients',{email,displayName:'QA Gate edit',timeZone:'UTC',isTest:true,testNow:'2026-12-01T18:00:00Z'})
  assert.ok(recipient.isTest)
  const existing=before.content.season.calendars.some(c=>c.recipientId===recipient.id)
  if(existing)await post(admin,preview,`/api/admin/recipients/${recipient.id}/reset`,{})
  const blocks=[
    {type:'message',id:'intro',requires:null,text:'Fictional introduction'},
    {type:'message',id:'second',requires:null,text:'Fictional second note'},
    {type:'message',id:'third',requires:null,text:'Fictional third note'},
    {type:'trivia',id:'trivia-four',requires:null,prompt:'Pick the correct choice',choices:[{id:'yes',label:'Yes'},{id:'no',label:'No'}],correctChoiceId:'yes',maxAttempts:3},
    {type:'message',id:'fifth',requires:null,text:'Fictional fifth note'},
    {type:'reveal',id:'reveal-six',requires:null,text:'Regression reveal'}
  ]
  const patch=await api(admin,preview,'/api/admin/season/draft',{method:'PATCH',data:{revision:before.revision,addedRecipients:existing?[]:[recipient.id],days:[{recipientId:recipient.id,day:1,definition:{blocks}}],gifts:{}}})
  await post(admin,preview,'/api/admin/season/publish',{revision:patch.revision,publishedRevision:patch.publishedRevision})
  const session=await loginRecipient(admin,{...recipient,label:'GATE-EDIT',auto:true})
  try {
    await session.page.goto(url(preview,'/years/2026/days/1'))
    await session.page.getByText('Regression reveal',{exact:true}).waitFor()
  }finally{await session.context.close()}
  await page.goto(url(preview,'/admin'))
  await page.getByRole('button',{name:'Calendar studio',exact:true}).click()
  await page.locator('.editor-panel select').first().selectOption(recipient.id)
  await page.locator('.editor-days button').first().click()
  const select=page.locator('.editor-card').nth(5).getByLabel('Show after')
  // Native dropdown selections may deliver input and change in separate
  // browser event turns, unlike Playwright's selectOption helper.
  await select.evaluate(el=>{el.value='trivia-four';el.dispatchEvent(new Event('input',{bubbles:true}))})
  await select.evaluate(el=>el.dispatchEvent(new Event('change',{bubbles:true})))
  assert.equal(await select.inputValue(),'trivia-four','Native select must retain the chosen prerequisite between input and change')
  const savedRequest=page.waitForRequest(req=>new URL(req.url()).pathname==='/api/admin/season/draft'&&req.method()==='PATCH')
  await page.getByRole('button',{name:'Save draft',exact:true}).click()
  const payload=(await savedRequest).postDataJSON()
  assert.equal(payload.days[0].definition.blocks[5].requires,'trivia-four','Selected prerequisite should be in the draft payload')
  await page.getByText('Draft saved.',{exact:true}).waitFor()
  assert.equal(await select.inputValue(),'trivia-four','Selection should survive save')
  const saved=await api(admin,preview,'/api/admin/season/draft')
  assert.equal(saved.content.season.calendars.find(c=>c.recipientId===recipient.id).days[date(1)].blocks[5].requires,'trivia-four','Saved prerequisite should be in durable draft')
  page.once('dialog',dialog=>dialog.accept())
  await page.getByRole('button',{name:'Publish calendars'}).click()
  await page.getByText('Calendars published.',{exact:true}).waitFor()
  assert.equal(await select.inputValue(),'trivia-four','Selection should survive publish')
  await page.getByRole('button',{name:'Reload draft',exact:true}).click()
  await page.waitForFunction(()=>!document.querySelector('.editor-fieldset')?.disabled)
  assert.equal(await select.inputValue(),'trivia-four','Selection should survive reload')
  // Also use the direct Publish action without clicking Save first; this
  // repeats the user's original workflow with separate browser events.
  await select.evaluate(el=>{el.selectedIndex=0;el.dispatchEvent(new Event('input',{bubbles:true}))})
  await select.evaluate(el=>el.dispatchEvent(new Event('change',{bubbles:true})))
  assert.equal(await select.locator('option:checked').textContent(),'When the door opens')
  await page.getByText('Unsaved draft changes',{exact:true}).waitFor()
  const clearRequest=page.waitForRequest(req=>new URL(req.url()).pathname==='/api/admin/season/draft'&&req.method()==='PATCH')
  page.once('dialog',dialog=>dialog.accept())
  await page.getByRole('button',{name:'Publish calendars'}).click()
  await page.getByText('Calendars published.',{exact:true}).waitFor()
  assert.equal((await clearRequest).postDataJSON().days[0].definition.blocks[5].requires,null)
  assert.equal((await api(admin,preview,'/api/admin/season/draft')).content.season.calendars.find(c=>c.recipientId===recipient.id).days[date(1)].blocks[5].requires??null,null)
  await select.selectOption({label:'Trivia question · 4'})
  page.once('dialog',dialog=>dialog.accept())
  await page.getByRole('button',{name:'Publish calendars'}).click()
  await page.getByText('Calendars published.',{exact:true}).waitFor()
  assert.equal(await select.inputValue(),'trivia-four')
  const revisit=await loginRecipient(admin,{...recipient,label:'GATE-EDIT',auto:true})
  try {
    await revisit.page.goto(url(preview,'/years/2026/days/1'))
    await revisit.page.getByText('Pick the correct choice',{exact:true}).waitFor()
    assert.equal(await revisit.page.getByText('Regression reveal',{exact:true}).count(),0)
    await revisit.page.getByRole('radio',{name:'Yes',exact:true}).check()
    await revisit.page.getByRole('button',{name:'Submit answer'}).click()
    await revisit.page.getByText('Regression reveal',{exact:true}).waitFor()
  }finally{await revisit.context.close()}
  log('Gate edit: existing opened door, dependency-only save, publish, reload and recipient unlock verified.')
}

async function testOpenedDoor(admin,page,recipient) {
  const before=await loginRecipient(admin,{...recipient,label:'STUDIO',auto:true})
  assert.equal((await api(before.context,preview,'/api/years/2026/days/1')).state,'opened')
  await before.context.close()
  await page.getByRole('button',{name:'Reload draft',exact:true}).click()
  await page.getByText('You can edit a door even after it has been opened.',{exact:false}).waitFor()
  const openedNote=page.locator('.editor-card').getByLabel('Message',{exact:true})
  const text=(await openedNote.inputValue()).includes('Updated after opening')?'Corrected after opening':'Updated after opening'
  await openedNote.fill('**'+text+'**')
  page.once('dialog',dialog=>dialog.accept())
  await page.getByRole('button',{name:'Publish calendars'}).click()
  await page.getByText('Calendars published.',{exact:true}).waitFor()
  const revisit=await loginRecipient(admin,{...recipient,label:'STUDIO',auto:true})
  await revisit.page.goto(url(preview,'/years/2026/days/1'))
  await revisit.page.getByText(text,{exact:true}).waitFor()
  await revisit.page.getByText('You got it!',{exact:false}).waitFor()
  await revisit.context.close()
  log('Opened door: edited and republished without resetting completed challenge.')
}

async function testStudio(admin, page, approvedRevision) {
  if(process.env.COUNTDOWN_STUDIO !== '1') return
  const start=await api(admin,preview,'/api/admin/season/draft')
  assert.equal(start.revision,approvedRevision,'Another administrator edited the draft during testing.')
  const email='e2e-studio@example.test', displayName='QA Studio'
  const studioMessages=async()=> (await api(admin,preview,'/api/admin/preview-mail')).filter(m=>m.email===email && m.subject==='Studio gated email')
  const previousMail=new Set((await studioMessages()).map(mailKey))
  const accounts=await api(admin,preview,'/api/admin/recipients')
  let recipient=accounts.find(a=>a.email===email)
  const hasCalendar=recipient && start.content.season.calendars.some(c=>c.recipientId===recipient.id)
  if(hasCalendar) {
    assert.equal(recipient.isTest,true)
    await post(admin,preview,`/api/admin/recipients/${recipient.id}/reset`,{})
    await post(admin,preview,`/api/admin/recipients/${recipient.id}/test-clock`,{testNow:'2026-12-01T18:00:00Z'})
  }
  await page.goto(url(preview,'/admin'))
  await page.getByRole('button',{name:'Recipients & test calendars'}).click()
  if(!recipient) {
    const form=page.locator('article').filter({has:page.getByRole('heading',{name:'Create a recipient',exact:true})})
    await form.getByLabel('Display name',{exact:true}).fill(displayName)
    const emailField = form.getByLabel('Email address',{exact:true})
    assert.equal(await emailField.getAttribute('autocomplete'),'email')
    assert.equal(await emailField.getAttribute('name'),'email')
    await emailField.fill(email)
    assert.equal(await form.locator('datalist').count(),0)
    const zone = form.getByLabel('Time Zone',{exact:true})
    assert.ok(await zone.locator('option').count() < 30)
    await form.getByLabel('Time zone region',{exact:true}).selectOption('Europe')
    await zone.selectOption('Europe/Berlin')
    await form.getByLabel('Time zone region',{exact:true}).selectOption('popular')
    assert.equal(await zone.inputValue(),'Europe/Berlin')
    await zone.selectOption('America/Chicago')
    await form.getByLabel('Create a practice calendar').check()
    await form.getByLabel('Practice date and time (UTC)').fill('2026-12-01T18:00')
    await form.getByRole('button',{name:'Create recipient'}).click()
    await page.getByText('Recipient created.',{exact:true}).waitFor()
    recipient=(await api(admin,preview,'/api/admin/recipients')).find(a=>a.email===email)
    assert.ok(recipient?.isTest)
  }
  await page.getByRole('button',{name:'Calendar studio',exact:true}).click()
  assert.equal(await page.getByText('Recipient created.',{exact:true}).count(),0)
  await page.locator('.editor-panel select').first().selectOption(recipient.id)
  if (hasCalendar) await page.locator('.editor-days button').first().click()
  const cards=page.locator('.editor-card')
  if(!hasCalendar) await page.getByRole('button',{name:'Create 24-day calendar'}).click()
  else {
    // Only the runner's own studio calendar is reset and re-authored.
    while(await cards.count()) await cards.last().locator('.editor-card-head').getByRole('button',{name:'Remove',exact:true}).click()
  }
  const add=async type=>{
    await page.getByLabel('Content type').selectOption(type)
    await page.getByRole('button',{name:'Add item',exact:true}).click()
    return cards.last()
  }
  const desktop=page.viewportSize()
  await page.setViewportSize({width:740,height:850})
  for (const [button,input] of [
    [page.getByRole('button',{name:'Download draft backup'}),page.getByLabel('Restore draft backup (.json)')],
    [page.getByRole('button',{name:'Add item'}),page.getByLabel('Content type')]
  ]) {
    const a=await button.boundingBox(), b=await input.boundingBox()
    assert.ok(Math.abs((a.y+a.height)-(b.y+b.height))<2,'Toolbar controls should align along their bottom edge')
  }
  await page.setViewportSize(desktop)
  const note=await add('message')
  assert.equal(await note.getByLabel('Show after').count(),0)
  await note.getByLabel('Message',{exact:true}).fill('Studio-authored fictional message')
  await note.getByLabel('Text style').selectOption('markdown')
  const text=note.getByLabel('Message',{exact:true})
  await text.fill('Studio-authored fictional message')
  await text.evaluate(el=>el.setSelectionRange(0,el.value.length))
  await note.getByRole('button',{name:'Bold',exact:true}).click()
  assert.equal(await text.inputValue(),'**Studio-authored fictional message**')
  const previewRequest=page.waitForRequest(req=>new URL(req.url()).pathname==='/api/admin/format-preview')
  await note.getByRole('button',{name:'Preview',exact:true}).click()
  assert.deepEqual((await previewRequest).postDataJSON(),{text:'**Studio-authored fictional message**'})
  await note.locator('.rich-editor-preview strong').waitFor()
  assert.equal(await note.locator('.rich-editor-preview strong').textContent(),'Studio-authored fictional message')
  await note.getByRole('button',{name:'Write',exact:true}).click()
  assert.equal(await text.inputValue(),'**Studio-authored fictional message**')
  // Copy the first complete block to empty doors; subsequently edit the first door only.
  await page.getByText('Copy or repeat calendar content',{exact:true}).click()
  page.once('dialog',dialog=>dialog.accept())
  await page.getByRole('button',{name:'Fill empty days from this day'}).click()
  const riddle=await add('riddle')
  await riddle.getByLabel('Question').fill('Studio riddle')
  await riddle.getByLabel('Correct answer 1').fill('snowflake')
  await page.getByRole('button',{name:'Move block 2 up'}).click()
  assert.ok((await cards.first().innerText()).includes('Riddle'))
  const mail=await add('email')
  await mail.getByLabel('Show after').selectOption({label:'Riddle · 1'})
  await mail.getByLabel('Email subject').fill('Studio gated email')
  await mail.getByLabel('Email message',{exact:true}).fill('Fictional test email authored in the studio')
  const reveal=await add('reveal')
  await reveal.getByLabel('Heading').fill('Studio gated reveal')
  await reveal.getByLabel('Show after').selectOption({label:'Email surprise · 3'})
  const video=await add('video')
  await video.getByLabel('Video title').fill('Studio video')
  await video.getByLabel('Video sharing or file link (HTTPS)').fill('https://interactive-examples.mdn.mozilla.net/media/cc0-videos/flower.mp4')
  await video.getByLabel('Automatically load and try to play').check()
  const afterVideo=await add('reveal')
  await afterVideo.getByLabel('Heading').fill('Studio video-triggered reveal')
  await afterVideo.getByLabel('Show after').selectOption({label:'Video · 5 starts playing'})
  const song=await add('spotify')
  await song.getByLabel('Song title').fill('Studio song')
  await song.getByLabel('Spotify song sharing link').fill('https://open.spotify.com/track/0Lr4kGOYn9l83EjuK6cZFQ')
  await song.getByLabel('Show after').selectOption({label:'Video · 5 starts playing'})
  await song.getByLabel('Automatically load and try to play').check()
  const photo=await add('image')
  await photo.getByLabel('Show after').selectOption({label:'Email surprise · 3'})
  const data=await page.evaluate(()=>{
    const canvas=document.createElement('canvas');canvas.width=80;canvas.height=60
    const ctx=canvas.getContext('2d');ctx.fillStyle='#ddaa22';ctx.fillRect(0,0,80,60)
    return canvas.toDataURL('image/png').split(',')[1]
  })
  await photo.locator('input[type="file"]').setInputFiles({name:'fictional.png',mimeType:'image/png',buffer:Buffer.from(data,'base64')})
  await photo.locator('img').waitFor({state:'attached'})
  await photo.scrollIntoViewIfNeeded()
  await photo.locator('img').evaluate(img=>img.decode())
  await photo.getByLabel('Photo description').fill('Studio fictional photo')
  await photo.getByLabel('Caption (optional)').fill('A test caption')
  // Simulate the mobile browser evicting the tab while editing.
  await page.evaluate(()=>window.dispatchEvent(new PageTransitionEvent('pagehide')))
  const acceptReload=dialog=>dialog.accept()
  page.on('dialog',acceptReload)
  try { await page.reload() } finally { page.off('dialog',acceptReload) }
  await page.getByText('Recovered unsaved edits from this tab.',{exact:true}).waitFor()
  assert.equal(await page.locator('.editor-panel select').first().inputValue(), recipient.id)
  assert.equal(await cards.last().getByLabel('Caption (optional)').inputValue(),'A test caption')
  const revisionBeforePreview=(await api(admin,preview,'/api/admin/season/draft')).revision
  const saveRequests=[]
  const trackDraftSave=req=>{
    if(new URL(req.url()).pathname==='/api/admin/season/draft' && req.method()!=='GET')
      saveRequests.push({method:req.method(),data:req.postDataJSON()})
  }
  page.on('request',trackDraftSave)
  await page.getByRole('button',{name:'Preview this door'}).click()
  const previewPaper=page.locator('.preview-paper')
  await previewPaper.getByText('Studio riddle').waitFor()
  assert.equal(await previewPaper.getByText('Studio video-triggered reveal').count(),0)
  assert.equal(await previewPaper.locator('video').count(),0,'Admin preview must not autoplay external media')
  assert.equal(await previewPaper.getByText('Studio gated reveal').count(),0)
  await page.getByLabel('Pretend riddle 1 is completed').check()
  await page.getByLabel('Pretend email 1 was sent').check()
  await page.getByLabel('Pretend video 5 has started playing').check()
  await page.getByRole('button',{name:'Preview this door'}).click()
  await previewPaper.getByText('Studio video-triggered reveal').waitFor()
  await previewPaper.getByText('Studio gated reveal').waitFor()
  await previewPaper.getByRole('img',{name:'Studio fictional photo'}).evaluate(img=>img.decode())
  assert.equal((await api(admin,preview,'/api/admin/season/draft')).revision, revisionBeforePreview)
  page.once('dialog',dialog=>dialog.accept())
  await page.getByRole('button',{name:'Publish calendars'}).click()
  await page.getByText('Calendars published.',{exact:true}).waitFor()
  page.off('request',trackDraftSave)
  assert.equal(saveRequests.length,1)
  assert.equal(saveRequests[0].method,'PATCH')
  assert.ok(saveRequests[0].data.days.every(d=>d.recipientId===recipient.id))
  assert.equal(Object.hasOwn(saveRequests[0].data,'content'),false)
  const session=await loginRecipient(admin,{...recipient,label:'STUDIO',auto:true})
  assert.equal(await session.page.locator('.door.locked').count(),23)
  await session.context.route('https://open.spotify.com/embed/track/**',route=>route.fulfill({contentType:'text/html',body:`<!doctype html><title>Fictional Spotify player</title><script>addEventListener('message',e=>{if(e.data.command==='play')document.body.dataset.playRequested='true'});addEventListener('load',()=>parent.postMessage({type:'ready'},${JSON.stringify(preview)}));</script><body>Fictional song</body>`}))
  await session.page.getByRole('link',{name:'December 1, available'}).click()
  await session.page.getByText('Studio-authored fictional message',{exact:true}).waitFor()
  const native=session.page.locator('video[autoplay]')
  await native.waitFor()
  if(!await session.page.getByText('Studio video-triggered reveal',{exact:true}).isVisible()) {
    // Browser policy may require an explicit play action.
    await native.evaluate(el=>el.play())
    await session.page.getByText('Studio video-triggered reveal',{exact:true}).waitFor()
  }
  const songFrame=session.page.locator('iframe.spotify-frame')
  await songFrame.waitFor()
  assert.equal(new URL(await songFrame.getAttribute('src')).searchParams.get('autoplay'),'1')
  await session.page.frameLocator('iframe.spotify-frame').locator('body[data-play-requested="true"]').waitFor()
  assert.equal(await session.page.getByText('Studio gated reveal',{exact:true}).count(),0)
  await session.page.getByRole('textbox',{name:'Your answer'}).fill('Snowflkae!')
  await session.page.getByRole('button',{name:'Submit answer'}).click()
  await session.page.getByText('Studio gated reveal',{exact:true}).waitFor()
  const revealedPhoto=session.page.getByRole('img',{name:'Studio fictional photo'})
  await revealedPhoto.scrollIntoViewIfNeeded()
  await revealedPhoto.evaluate(img=>Promise.race([img.decode(),new Promise((_,reject)=>setTimeout(()=>reject(new Error('Photo did not finish loading')),15000))]))
  log('Studio media: native playback, Spotify autoplay request, gated reveal and photo verified.')
  await session.context.close()
  await testOpenedDoor(admin,page,recipient)
  await page.getByRole('button',{name:'Preview mailbox'}).click()
  await page.getByRole('heading',{name:'Fictional preview mailbox'}).waitFor()
  await page.getByRole('heading',{name:'Studio gated email',exact:true}).first().waitFor()
  assert.equal((await studioMessages()).filter(message=>!previousMail.has(mailKey(message))).length,1,'Exactly one new captured studio email')
  log('Admin browser: create recipient, author, copy days, reorder, gate, resize/upload photo, preview, publish, recipient reveal and editing after opening passed.')
  await testInvitation(admin,page)
  await testWelcome(admin,page)
}

async function testPrivate() {
  if(!preview) return
  const {context:admin,page:adminPage}=await adminContext()
  const recipients=await setup(admin)
  const approvedRevision=(await api(admin,preview,'/api/admin/season/draft')).revision
  // Test the admin studio is usable over the deployed browser entry point.
  await adminPage.goto(url(preview,'/admin'))
  await adminPage.getByRole('button',{name:'Calendar studio',exact:true}).waitFor()
  const sessions=[]
  for(const recipient of recipients) sessions.push(await loginRecipient(admin,recipient))
  for(let i=0;i<recipients.length;i++) {
    const recipient=recipients[i], session=sessions[i]
    const profile=await api(session.context,preview,'/api/me')
    assert.equal(profile.automaticEmail,recipient.auto)
    assert.equal(profile.localDate,date(24))
    await api(session.context,preview,'/api/admin/me',{expected:401})
    assert.equal(await session.page.locator('.door.available').count(),24)
    // Date boundary through the admin's isolated test clock, then restore all doors.
    await post(admin,preview,`/api/admin/recipients/${recipient.id}/test-clock`,{testNow:recipient.auto?'2026-12-01T05:59:00Z':'2026-11-30T09:59:00Z'})
    await api(session.context,preview,`${base}/days/1`,{expected:423})
    await post(admin,preview,`/api/admin/recipients/${recipient.id}/test-clock`,{testNow:recipient.testNow})
    await session.page.reload()
    await session.page.getByRole('link',{name:'December 1, available'}).waitFor()
  }
  const mailBefore=await api(admin,preview,'/api/admin/preview-mail')
  for(const recipient of recipients) recipient.expectedMessages=[]
  const requestedDays=process.env.COUNTDOWN_TEST_DAYS?.split(',').map(Number) || Array.from({length:24},(_,i)=>i+1)
  // Interleave full desktop and mobile viewport tests, and retain independent browser sessions.
  const failures=[]
  for(const day of requestedDays) {
    for(let i=0;i<recipients.length;i++) {
      try { await verifyDoor(recipients[i],sessions[i],day) }
      catch(error) {
        failures.push(`${recipients[i].label} day ${day}: ${error.message.split('\n')[0]}`)
        log('FAIL '+failures.at(-1))
        await sessions[i].page.goto(preview)
        await sessions[i].page.locator('.doors').waitFor()
      }
    }
  }
  const mail=await api(admin,preview,'/api/admin/preview-mail')
  for(const recipient of recipients) {
    const old=new Set(mailBefore.filter(m=>m.email===recipient.email).map(mailKey))
    const messages=mail.filter(m=>m.email===recipient.email&&!old.has(mailKey(m)))
    for(const expected of recipient.expectedMessages) {
      const matches=m=>m.subject===expected.subject && m.text.includes(expected.includes)
      assert.equal(messages.filter(matches).length,1,`${recipient.label} delivery deduplication: ${expected.subject}`)
    }
    assert.equal(messages.length,recipient.expectedMessages.length,`${recipient.label} exact email count`)
    log(`${recipient.label}: ${recipient.expectedMessages.length} new captured messages, delivered exactly once.`)
    const progress=await api(admin,preview,`/api/admin/recipients/${recipient.id}/progress`)
    assert.equal(progress.days.filter(d=>d.opened).length,requestedDays.length)
  }
  for(const session of sessions) await session.context.close()
  assert.deepEqual(failures,[],'Private browser matrix failures')
  await testStudio(admin,adminPage,approvedRevision)
  await admin.close()
}

try {
  if(process.env.COUNTDOWN_SCOPED_PUBLISH_ONLY === '1') {
    assert.ok(preview,'Scoped publish testing requires a fictional Preview URL.')
    const {context,page}=await adminContext()
    await testScopedPublish(context,page)
    await context.close()
  } else if(process.env.COUNTDOWN_RETRY_BUDGET_ONLY === '1') {
    assert.ok(preview,'Retry budget testing requires a fictional Preview URL.')
    const {context,page}=await adminContext()
    await testRetryBudget(context,page)
    await context.close()
  } else if(process.env.COUNTDOWN_GIFT_LINK_ONLY === '1') {
    assert.ok(demo,'Gift claim link testing requires the public demo URL.')
    const context=await browser.newContext()
    const page=await context.newPage()
    track(page)
    await page.goto(url(demo,'/years/2026/days/10'))
    await checkGiftClaimLink(context,page)
    await context.close()
  } else if(process.env.COUNTDOWN_GATE_ONLY === '1') {
    assert.ok(preview,'Gate editing requires a fictional Preview URL.')
    const {context,page}=await adminContext()
    await testGateEdit(context,page)
    await context.close()
  } else if(process.env.COUNTDOWN_OPENED_ONLY === '1') {
    assert.ok(preview,'Opened-door testing requires a fictional Preview URL.')
    const {context,page}=await adminContext()
    const recipient=(await api(context,preview,'/api/admin/recipients')).find(a=>a.email==='e2e-studio@example.test'&&a.isTest&&a.active)
    assert.ok(recipient,'Expected the already opened studio practice fixture')
    const before=await api(context,preview,'/api/admin/season/draft')
    assert.deepEqual(normalize(before.content),normalize(JSON.parse(await readFile(publishedFile,'utf8'))),'Draft differs from the published snapshot.')
    await page.goto(url(preview,'/admin'))
    await page.getByRole('button',{name:'Calendar studio',exact:true}).click()
    await page.locator('.editor-panel select').first().selectOption(recipient.id)
    await page.locator('.editor-days button').first().click()
    const messages=async()=> (await api(context,preview,'/api/admin/preview-mail')).filter(m=>m.email===recipient.email&&m.subject==='Studio gated email')
    const count=(await messages()).length
    await testOpenedDoor(context,page,recipient)
    assert.equal((await messages()).length,count,'Revisiting the edited door must not resend an email')
    await context.close()
  } else if(process.env.COUNTDOWN_POLLS_ONLY === '1') {
    assert.ok(preview,'Poll results testing requires a fictional Preview URL.')
    const {context,page}=await adminContext()
    await testPollResults(context,page)
    await context.close()
  } else if(process.env.COUNTDOWN_MULTI_ADMIN_ONLY === '1') {
    assert.ok(preview,'Concurrent administrator testing requires a fictional Preview URL.')
    const {context,page}=await adminContext()
    await testConcurrentAdministrators(context,page)
    await context.close()
  } else if(process.env.COUNTDOWN_WELCOME_ONLY === '1') {
    assert.ok(preview,'Welcome-only testing requires a fictional Preview URL.')
    const {context,page}=await adminContext()
    await testWelcome(context,page)
    await context.close()
  } else if(process.env.COUNTDOWN_INVITATION_ONLY === '1') {
    assert.ok(preview,'Invitation-only testing requires a fictional Preview URL.')
    const {context,page}=await adminContext()
    await testInvitation(context,page)
    await context.close()
  } else if(process.env.COUNTDOWN_STUDIO_ONLY === '1') {
    assert.ok(preview && process.env.COUNTDOWN_STUDIO === '1', 'Studio-only testing requires COUNTDOWN_PREVIEW_URL and COUNTDOWN_STUDIO=1.')
    const {context,page}=await adminContext()
    const snapshot=await api(context,preview,'/api/admin/season/draft')
    assert.deepEqual(normalize(snapshot.content),normalize(JSON.parse(await readFile(publishedFile,'utf8'))),'Draft differs from the published snapshot.')
    await testStudio(context,page,snapshot.revision)
    await context.close()
  } else {
    await testDemo()
    await testDemoRetries()
    await testPrivate()
  }
  log('All requested browser integration scenarios passed.')
} finally {
  await browser.close()
}
