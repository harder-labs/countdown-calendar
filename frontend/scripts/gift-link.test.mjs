import { test } from 'node:test'
import assert from 'node:assert/strict'
import { giftClaimUrl } from '../src/gift-link.ts'

test('HTTP and HTTPS claim URLs are returned without changing the claim token', () => {
  const link = 'https://example.com/claim?token=A%2Fb%3D#gift'
  assert.equal(giftClaimUrl(link), link)
  assert.equal(giftClaimUrl('  ' + link + '  '), link)
  assert.equal(giftClaimUrl('http://example.com/claim'), 'http://example.com/claim')
})
test('ordinary codes and non-web or malformed links stay text only', () => {
  for (const value of [undefined, '', 'GIFT-CODE-123', 'https://', 'https:///example.com', 'https://example.com/a b', '//example.com', 'ftp://example.com', 'data:text/plain,code', 'mailto:gift@example.test', 'https://user:pass@example.com', 'https://example.com\\claim']) {
    assert.equal(giftClaimUrl(value), undefined)
  }
})
