"""Exercise the public fictional demo via its documented HTTP API."""
import json
from html.parser import HTMLParser
import sys
import time
import uuid
from http.cookiejar import CookieJar
from urllib.error import HTTPError, URLError
from urllib.request import Request, HTTPCookieProcessor, build_opener

origin = sys.argv[1].rstrip('/') if len(sys.argv) > 1 else 'http://127.0.0.1:8080'
cookies = CookieJar()
client = build_opener(HTTPCookieProcessor(cookies))


def call(path, body=None, expected=200, opener=client):
    headers = {'Origin': origin, 'X-Countdown-Request': '1', 'Content-Type': 'application/json'} if body is not None else {}
    request = Request(origin + path, data=json.dumps(body).encode() if body is not None else None, headers=headers)
    try:
        response = opener.open(request, timeout=5)
    except HTTPError as err:
        response = err
    with response:
        assert response.status == expected, (path, response.status, expected)
        if path.startswith('/api/'):
            assert response.headers.get('Cache-Control') == 'no-store', path
        if origin.startswith('https://'):
            assert 'max-age=31536000' in response.headers.get('Strict-Transport-Security', ''), path
            for cookie in response.headers.get_all('Set-Cookie', []):
                if cookie.startswith('countdown-demo='):
                    assert all(flag in cookie.lower() for flag in ('secure', 'httponly', 'samesite=strict')), path
        data = response.read()
        if response.headers.get('Content-Type', '').startswith('application/json') and data:
            return json.loads(data)
        return data


for _ in range(30):
    try:
        assert call('/healthz') == {'status': 'ok'}
        break
    except (URLError, ConnectionError, TimeoutError):
        time.sleep(1)
else:
    raise RuntimeError('Demo server did not become ready')

# No JavaScript, API calls, or browser are needed to read these pages.
class PublicMetadata(HTMLParser):
    def __init__(self):
        super().__init__()
        self.meta = {}
        self.canonical = None
        self.title = ''
        self.in_title = False
    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if tag == 'meta':
            self.meta[attrs.get('property') or attrs.get('name')] = attrs.get('content')
        if tag == 'link' and attrs.get('rel') == 'canonical':
            self.canonical = attrs.get('href')
        if tag == 'title':
            self.in_title = True
    def handle_endtag(self, tag):
        if tag == 'title':
            self.in_title = False
    def handle_data(self, data):
        if self.in_title:
            self.title += data

titles = set()
for path, headings in {
    '/': ('A little joy.', 'Make it personal', 'Make every door your own.'),
    '/setup': ('Set up your own DayDropCal instance', 'Configure sending email', 'Run the guided Azure installer'),
    '/ai-setup': ('AI-assisted DayDropCal setup', 'Instructions for the assistant', 'Verify and hand over'),
    '/create-calendar': ('Create your first calendar', 'Add a recipient', 'Preview, save, and publish'),
    '/content-types': ('Content types and ideas', 'Photo slideshow', '<h2>Video</h2>', 'Spotify track', 'Trivia question', 'Gift card or code', 'Email surprise'),
}.items():
    html = call(path).decode('utf-8')
    assert 'data-prerendered' in html and '<h1' in html and all(heading in html for heading in headings), path
    assert 'Made with love by' in html and 'https://harder.dev/' in html, path
    page = PublicMetadata()
    page.feed(html)
    assert page.title not in titles and page.title != 'DayDropCal', path
    titles.add(page.title)
    assert page.meta['robots'] == 'index, follow', path
    assert page.meta['description'] and page.meta['og:description'] == page.meta['description'], path
    assert page.meta['og:title'] == page.title and page.meta['og:type'] == 'website', path
    assert page.canonical == page.meta['og:url'] == 'https://daydropcal.com' + path, path
    assert page.meta['og:image'].startswith('https://daydropcal.com/'), path
assert b'data-prerendered' not in call('/demo')
assert b'Sitemap: https://daydropcal.com/sitemap.xml' in call('/robots.txt')
assert b'https://daydropcal.com/content-types' in call('/sitemap.xml')
call('/public-pages/home.html', expected=404)
assert call('/guide-assets/type-message.webp').startswith(b'RIFF')
assert call('/guide-assets/type-video.webp').startswith(b'RIFF')
assert call('/guide-assets/type-spotify.webp').startswith(b'RIFF')
assert call('/guide-assets/calendar-tour.gif').startswith(b'GIF')
assert call('/guide-assets/admin-tour.gif').startswith(b'GIF')
assert b'DayDropCal' in call('/years/2026/days/5')
assert b'DayDropCal' in call('/settings')
assert call('/manifest.webmanifest')
assert call('/sw.js')
assert call('/icon-192.png').startswith(b'\x89PNG')
assert call('/icon-512.png').startswith(b'\x89PNG')
assert call('/apple-touch-icon.png').startswith(b'\x89PNG')
call('/api/unknown', expected=404)
call('/unlisted', expected=404)
assert call('/api/me')['localDate'] == '2026-12-12'
base = '/api/years/2026'
items = call(base + '/calendar')['items']
assert len(items) == 24 and all(item['state'] == 'available' for item in items[:12]) and all(item['state'] == 'locked' for item in items[12:])
assert len(cookies) == 0, 'Read-only browsing should not allocate a demo session'
call(base + '/days/13', expected=423)
call(base + '/days/13/open', {}, expected=423)
opened = call(base + '/days/5/open', {})
assert len(cookies) == 1, 'Opening a door should allocate a progress session'
assert opened['state'] == 'opened'
assert 'gift' not in [b['type'] for b in opened['blocks']]
assert 'correctChoiceId' not in json.dumps(opened)
challenge = base + '/days/5/challenges/trivia/attempts'
wrong = {'requestId': str(uuid.uuid4()), 'choiceId': 'four'}
assert call(challenge, wrong)['attemptsRemaining'] == 4
assert call(challenge, wrong)['attemptsRemaining'] == 4
correct = call(challenge, {'requestId': str(uuid.uuid4()), 'choiceId': 'six'})
assert correct['outcome'] == 'correct'
assert any(b.get('code') == 'DEMO-NOT-REDEEMABLE' for b in correct['day']['blocks'])
assert any(b.get('code') == 'DEMO-NOT-REDEEMABLE' for b in call(base + '/days/5')['blocks'])
video = next(b for b in call(base + '/days/2')['blocks'] if b['type']=='video')
assert video['provider']=='Video file' and video['url'].endswith('flower.mp4') and 'embedUrl' not in video
assert video['hasReward'] and not video['completed'] and not video.get('autoPlay')
video_path = base + '/days/2/videos/flower-video/started'
call(video_path, {}, expected=409)
assert all(b['id']!='flower-reveal' for b in call(base + '/days/2/open', {})['blocks'])
call(base + '/days/2/videos/not-a-video/started', {}, expected=409)
for _ in range(2):
    assert any(b['id']=='flower-reveal' for b in call(video_path,{})['blocks'])
assert any(b['id']=='flower-reveal' for b in call(base + '/days/2')['blocks'])
third = base + '/days/3'
assert all(b['type'] != 'riddle' for b in call(third + '/open', {})['blocks'])
poll = call(third + '/challenges/winter-choice/attempts', {'requestId': str(uuid.uuid4()), 'choiceId': 'cocoa'})
assert any(b['type'] == 'riddle' for b in poll['day']['blocks'])
riddle = call(third + '/challenges/riddle/attempts', {'requestId': str(uuid.uuid4()), 'textAnswer': ' Snowflkae! '})
assert any(b['id'] == 'surprise' for b in riddle['day']['blocks'])
fourth = base + '/days/4'
before_email = call(fourth)
assert all(b['id'] != 'after-email' for b in before_email['blocks'])
assert 'DEMO-TRACKING-0004' not in json.dumps(before_email)
sent = call(fourth + '/open', {})
assert any(b['type'] == 'email' and b['emailSent'] for b in sent['blocks'])
assert any(b['id'] == 'after-email' for b in sent['blocks'])
assert any('DEMO-TRACKING-0004' in b.get('demoEmailText', '') for b in sent['blocks'])
gallery = call(base + '/days/6/open', {})['blocks']
photos = next(b['photos'] for b in gallery if b['id'] == 'winter-gallery')
assert len(photos) == 3
for photo in photos:
    assert call(photo['url']).startswith(b'\xff\xd8')
seventh = base + '/days/7'
call(seventh + '/open', {})
call(seventh + '/blocks/snowman-memory/media/0', expected=404)
snowman = call(seventh + '/challenges/snowman-trivia/attempts', {'requestId': str(uuid.uuid4()), 'choiceId': 'carrot'})['day']
assert call(next(b['photos'][0]['url'] for b in snowman['blocks'] if b['id'] == 'snowman-memory')).startswith(b'\xff\xd8')
eighth = base + '/days/8'
assert 'DEMO-BOOK-ONLY' not in json.dumps(call(eighth + '/open', {}))
book = call(eighth + '/challenges/book-riddle/attempts', {'requestId': str(uuid.uuid4()), 'textAnswer': 'a book'})
assert 'DEMO-BOOK-ONLY' in json.dumps(book)
tenth = base + '/days/10'
movie = call(tenth + '/open', {})['blocks']
assert any(b.get('code') == 'DEMO-MOVIE-NIGHT' for b in movie)
assert any(b.get('code') == 'https://example.com/' and b['id'] == 'movie-link' for b in movie)
assert call(tenth + '/gifts/movie-card/send', {})['state'] == 'sent'
twelfth = base + '/days/12'
opened12 = call(twelfth + '/open', {})
assert 'DEMO-COZY-NIGHT' not in json.dumps(opened12)
assert all(b['type']!='spotify' for b in opened12['blocks'])
vote = call(twelfth + '/challenges/cozy-poll/attempts', {'requestId': str(uuid.uuid4()), 'choiceId': 'game'})
assert any(b['id'] == 'cozy-trivia' for b in vote['day']['blocks'])
assert 'DEMO-COZY-NIGHT' not in json.dumps(vote)
answer = call(twelfth + '/challenges/cozy-trivia/attempts', {'requestId': str(uuid.uuid4()), 'choiceId': 'sugar'})
assert 'DEMO-COZY-NIGHT' in json.dumps(answer)
song = next(b for b in answer['day']['blocks'] if b['type']=='spotify')
assert song['embedUrl']=='https://open.spotify.com/embed/track/0Lr4kGOYn9l83EjuK6cZFQ'
other = build_opener(HTTPCookieProcessor(CookieJar()))
assert call(base + '/calendar', opener=other)['items'][4]['state'] == 'available'
assert all(b['type'] != 'gift' for b in call(base + '/days/5', opener=other)['blocks'])
call(seventh + '/blocks/snowman-memory/media/0', expected=404, opener=other)
call('/api/demo/reset', {}, expected=204)
assert call(base + '/calendar')['items'][4]['state'] == 'available'
print('Demo smoke test passed: shell, direct routes, manifest/icons, dates, interactions, isolation and reset.')
