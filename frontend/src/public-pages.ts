// Only these pages are public marketing content. The calendar, demo, sign-in
// and admin routes are interactive application pages, not build-time data.
export const publicSiteOrigin = 'https://daydropcal.com'
export const publicPages = {
  '/': {
    title: 'DayDropCal — Personal Advent & Countdown Calendars',
    description: 'Create a private, personalized Advent calendar for family and friends with daily messages, photos, videos, songs, quizzes, polls, riddles and gifts. Free and open source.'
  },
  '/setup': {
    title: 'Set Up a DayDropCal Instance — Self-Hosting Guide',
    description: 'Step-by-step instructions to self-host DayDropCal with Docker, Azure Container Apps, private storage, a custom domain and passwordless email sign-in.'
  },
  '/create-calendar': {
    title: 'Create a Calendar — DayDropCal Organizer Guide',
    description: 'Learn how to add recipients, choose time zones, create daily surprises, test and preview doors, and publish a personalized DayDropCal calendar.'
  },
  '/content-types': {
    title: 'Content Types and Ideas — DayDropCal',
    description: 'Explore twelve ways to personalize Advent calendar doors: messages, photos, slideshows, videos, Spotify tracks, links, quizzes, polls, riddles, gift codes, emails and reveals.'
  }
} as const
export type PublicPath = keyof typeof publicPages
export function publicPage(path: string) {
  const normalized = path.replace(/\/$/, '') || '/'
  return Object.hasOwn(publicPages, normalized) ? publicPages[normalized as PublicPath] : undefined
}
