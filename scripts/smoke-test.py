"""Exercise the public fictional demo via its documented HTTP API."""
import json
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

assert b'DayDropCal' in call('/')
assert b'DayDropCal' in call('/demo')
assert b'DayDropCal' in call('/years/2026/days/5')
assert b'DayDropCal' in call('/settings')
assert call('/manifest.webmanifest')
assert call('/sw.js')
assert call('/icon-192.png').startswith(b'\x89PNG')
assert call('/icon-512.png').startswith(b'\x89PNG')
assert call('/apple-touch-icon.png').startswith(b'\x89PNG')
call('/api/unknown', expected=404)
call('/unlisted', expected=404)
call('/api/me')
base = '/api/years/2026'
items = call(base + '/calendar')['items']
assert len(items) == 24 and items[4]['state'] == 'available' and items[5]['state'] == 'locked'
assert len(cookies) == 0, 'Read-only browsing should not allocate a demo session'
call(base + '/days/6', expected=423)
call(base + '/days/6/open', {}, expected=423)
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
third = base + '/days/3'
assert all(b['type'] != 'riddle' for b in call(third + '/open', {})['blocks'])
poll = call(third + '/challenges/winter-choice/attempts', {'requestId': str(uuid.uuid4()), 'choiceId': 'cocoa'})
assert any(b['type'] == 'riddle' for b in poll['day']['blocks'])
riddle = call(third + '/challenges/riddle/attempts', {'requestId': str(uuid.uuid4()), 'textAnswer': ' Snowflkae! '})
assert any(b['id'] == 'surprise' for b in riddle['day']['blocks'])
fourth = base + '/days/4'
assert all(b['id'] != 'after-email' for b in call(fourth)['blocks'])
sent = call(fourth + '/open', {})
assert any(b['type'] == 'email' and b['emailSent'] for b in sent['blocks'])
assert any(b['id'] == 'after-email' for b in sent['blocks'])
assert 'A fictional winter note' not in json.dumps(sent)
other = build_opener(HTTPCookieProcessor(CookieJar()))
assert call(base + '/calendar', opener=other)['items'][4]['state'] == 'available'
assert all(b['type'] != 'gift' for b in call(base + '/days/5', opener=other)['blocks'])
call('/api/demo/reset', {}, expected=204)
assert call(base + '/calendar')['items'][4]['state'] == 'available'
print('Demo smoke test passed: shell, direct routes, manifest/icons, dates, interactions, isolation and reset.')
