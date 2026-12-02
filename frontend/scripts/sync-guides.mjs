import { readFileSync, writeFileSync } from 'node:fs'

const readme = new URL('../../README.md', import.meta.url)
const start = '<!-- BEGIN PUBLIC GUIDES -->'
const end = '<!-- END PUBLIC GUIDES -->'
const docs = ['setup', 'ai-setup', 'create-calendar', 'content-types'].map(name =>
  readFileSync(new URL('../src/docs/' + name + '.md', import.meta.url), 'utf8').trim()
    .replace(/^(#{1,5}) /gm, '$1# ')
    .replaceAll('](/guide-assets/', '](frontend/public/guide-assets/')
    .replace(/\]\(\/(setup|ai-setup|create-calendar|content-types|demo)\)/g, '](https://daydropcal.com/$1)')
).join('\n\n')
const old = readFileSync(readme, 'utf8')
const generated = start + '\n\n' + docs + '\n\n' + end
const updated = old.replace(new RegExp(start + '[\\s\\S]*?' + end), () => generated)
if (!old.includes(start) || !old.includes(end)) throw new Error('README guide markers are missing.')
if (process.argv.includes('--check')) {
  if (updated !== old) throw new Error('README guides are out of date. Run node frontend/scripts/sync-guides.mjs.')
} else writeFileSync(readme, updated)
