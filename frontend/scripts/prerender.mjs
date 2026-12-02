// Build-time static site generation using the same Vue components and router
// as the browser. This script never calls any application APIs.
import { readFile, mkdir, writeFile, rm } from 'node:fs/promises'
import { renderPage, publicPages, publicSiteOrigin } from '../.ssg/entry-ssg.js'

const dist = new URL('../dist/', import.meta.url)
const directory = new URL('public-pages/', dist)
const shell = await readFile(new URL('index.html', dist), 'utf8')
if (!shell.includes('<div id="app"></div>')) throw new Error('Missing app root in build template.')
await mkdir(directory, { recursive: true })
const escape = value => value.replaceAll('&', '&amp;').replaceAll('"', '&quot;').replaceAll('<', '&lt;').replaceAll('>', '&gt;')
const tag = (property, content) => `<meta property="${property}" content="${escape(content)}" data-public-meta>`
for (const [path, page] of Object.entries(publicPages)) {
  const html = await renderPage(path)
  if (!html.includes('<h1')) throw new Error(`No rendered heading for ${path}`)
  const url = publicSiteOrigin + path
  const metadata = [
    `<link rel="canonical" href="${escape(url)}" data-public-meta>`,
    tag('og:title', page.title),
    tag('og:description', page.description),
    tag('og:type', 'website'),
    tag('og:site_name', 'DayDropCal'),
    tag('og:url', url),
    tag('og:image', publicSiteOrigin + '/icon-512.png'),
  ].join('\n    ')
  const rendered = shell
    .replace('content="noindex, follow"', 'content="index, follow"')
    .replace('<title>DayDropCal</title>', `<title>${escape(page.title)}</title>`)
    .replace(/<meta name="description"[^>]*>/, `<meta name="description" content="${escape(page.description)}"/>`)
    .replace('</head>', `  ${metadata}\n  </head>`)
    .replace('<div id="app"></div>', `<div id="app" data-public-site data-prerendered>${html}</div>`)
  const filename = path === '/' ? 'home.html' : path.slice(1) + '.html'
  await writeFile(new URL(filename, directory), rendered)
  console.log(`Prerendered ${path} (${Buffer.byteLength(rendered)} bytes)`)
}
await writeFile(new URL('app.html', directory), shell.replace('<div id="app"></div>', '<div id="app" data-public-site></div>'))
await writeFile(new URL('sitemap.xml', directory),
  '<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n' +
  Object.keys(publicPages).map(path => `  <url><loc>${escape(publicSiteOrigin + path)}</loc></url>`).join('\n') + '\n</urlset>\n')
await writeFile(new URL('robots.txt', directory), 'User-agent: *\nAllow: /\nDisallow: /api/\nDisallow: /admin\nDisallow: /auth/\nSitemap: ' + publicSiteOrigin + '/sitemap.xml\n')
// The SSR bundle was needed only during the build.
await rm(new URL('../.ssg/', import.meta.url), { recursive: true, force: true })
