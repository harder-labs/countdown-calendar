export type DoorState = 'locked' | 'available' | 'opened'
export interface Calendar { year: number; localDate: string; items: { day: number; state: DoorState }[] }
export interface CalendarHero { tagline:string; title:string; accent:string; description:string }
export const defaultCalendarHero:CalendarHero={tagline:'A little joy behind every door',title:'The December',accent:'Countdown',description:'Twenty-four days of small surprises, warm wishes, and a little winter magic.'}
export const defaultWelcome={heading:'A little magic to get started',message:'Enter your email address to receive a one-time sign-in link. No password needed.'}
export interface Profile { calendarHero?:CalendarHero; displayName: string; year: number; mode: 'demo' | 'private'; localDate: string; isTest?: boolean; timeZone?: string; automaticEmail?: boolean; reminderEmail?: boolean; reminderPush?: boolean; pushPublicKey?: string; preview?: boolean }
export interface Choice { id: string; label: string }
export interface VisiblePhoto { url: string; alt: string; caption?: string }
export type Block = { id: string } & (
  | { type: 'message'; text?: string; html?: string }
  | { type: 'reveal'; text: string }
  | { type: 'image'; photos: VisiblePhoto[] }
  | { type: 'gallery'; photos: VisiblePhoto[] }
  | { type: 'link'; label: string; url: string }
  | { type: 'video'; label: string; url: string; provider: string; embedUrl?: string; autoPlay?: boolean; completed?: boolean; hasReward?: boolean }
  | { type: 'spotify'; label: string; url: string; provider: string; embedUrl?: string; autoPlay?: boolean }
  | { type: 'gift'; text: string; brand: string; amount: string; code?: string }
  | { type: 'email'; emailSent: boolean; hasReward?: boolean; demoEmailSubject?: string; demoEmailText?: string }
  | { type: 'trivia' | 'poll' | 'riddle'; prompt: string; choices?: Choice[]; completed: boolean; attemptsRemaining?: number; hint?: string; hasReward?: boolean; selectedChoice?: string }
)
export interface Day { year: number; day: number; state: DoorState; blocks: Block[]; mode?: 'demo' | 'private' }
export interface Attempt { requestId: string; choiceId?: string; textAnswer?: string }
export interface AttemptResponse { outcome: 'correct' | 'incorrect' | 'completed'; attemptsRemaining: number; day: Day }
export class ApiError extends Error { constructor(message: string, public status: number) { super(message) } }
export class ConnectionError extends Error {
  constructor() { super('Could not connect to the calendar. Please try again.') }
}
export async function request<T>(path: string, body?: object, method = 'POST', options: { retryTransient?: boolean; signal?: AbortSignal } = {}): Promise<T> {
  const init: RequestInit = { signal: options.signal, credentials: 'same-origin', cache: 'no-store', ...(body === undefined ? {} : {
    method, headers: { 'Content-Type': 'application/json', 'X-Countdown-Request': '1' },
    // A command with no parameters needs no request body.
    body: Object.keys(body).length === 0 ? undefined : JSON.stringify(body)
  }) }
  // Reads and explicitly idempotent operations can recover from brief network outages and cold starts.
  const delays = (options.retryTransient ?? body === undefined) ? [1000, 2000, 4000] : []
  let response: Response
  for (let attempt = 0; ; attempt++) {
    try {
      const url = attempt === 0 ? `/api${path}` : `/api${path}${path.includes('?') ? '&' : '?'}retry=${crypto.randomUUID()}`
      response = await fetch(url, init)
      if (![502, 503, 504].includes(response.status) || attempt >= delays.length || !navigator.onLine) break
      await response.body?.cancel()
    } catch (error) {
      if (options.signal?.aborted || !(error instanceof TypeError)) throw error
      if (attempt >= delays.length || !navigator.onLine) {
        throw new ConnectionError()
      }
    }
    await new Promise(resolve => setTimeout(resolve, delays[attempt]))
  }
  if (!response.ok) {
    const problem = await response.json().catch(() => ({}))
    throw new ApiError(problem.detail || (response.status === 401 ? 'Please sign in to continue.' : response.status === 404 ? 'This calendar or door could not be found.' : 'Something went wrong. Please try again.'), response.status)
  }
  return response.status === 204 || response.status === 202 ? undefined as T : response.json()
}

// Opening a door is idempotent. A dropped response may mean the server already saved the open.
export async function openDay(path: string): Promise<Day> {
  try {
    return await request<Day>(path + '/open', {})
  } catch (error) {
    if (!(error instanceof ConnectionError || error instanceof ApiError && [502, 503, 504].includes(error.status)) || !navigator.onLine) throw error
    try {
      const saved = await request<Day>(path, undefined, 'GET', { retryTransient: false })
      if (saved.state === 'opened') return saved
    } catch {
      // If the server state cannot be read, the idempotent open can still be retried.
    }
    return request<Day>(path + '/open', {}, 'POST', { retryTransient: true })
  }
}
export function errorMessage(error: unknown) { return navigator.onLine ? (error instanceof Error ? error.message : 'Please try again.') : 'You’re offline. Reconnect to open doors or save answers.' }
