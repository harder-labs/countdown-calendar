export type DoorState = 'locked' | 'available' | 'opened'
export interface Calendar { year: number; localDate: string; items: { day: number; state: DoorState }[] }
export interface Profile { displayName: string; year: number; mode: 'demo' | 'private'; localDate: string; isTest?: boolean; timeZone?: string; automaticEmail?: boolean; reminderEmail?: boolean; reminderPush?: boolean; pushPublicKey?: string; preview?: boolean }
export interface Choice { id: string; label: string }
export interface VisiblePhoto { url: string; alt: string; caption?: string }
export type Block = { id: string } & (
  | { type: 'message'; text?: string; html?: string }
  | { type: 'reveal'; text: string }
  | { type: 'image'; photos: VisiblePhoto[] }
  | { type: 'gallery'; photos: VisiblePhoto[] }
  | { type: 'link'; label: string; url: string }
  | { type: 'gift'; text: string; brand: string; amount: string; code?: string }
  | { type: 'email'; emailSent: boolean; hasReward?: boolean }
  | { type: 'trivia' | 'poll' | 'riddle'; prompt: string; choices?: Choice[]; completed: boolean; attemptsRemaining?: number; hint?: string; hasReward?: boolean; selectedChoice?: string }
)
export interface Day { year: number; day: number; state: DoorState; blocks: Block[]; mode?: 'demo' | 'private' }
export interface Attempt { requestId: string; choiceId?: string; textAnswer?: string }
export interface AttemptResponse { outcome: 'correct' | 'incorrect' | 'completed'; attemptsRemaining: number; day: Day }
export class ApiError extends Error { constructor(message: string, public status: number) { super(message) } }
export async function request<T>(path: string, body?: object, method = 'POST'): Promise<T> {
  const response = await fetch(`/api${path}`, { credentials: 'same-origin', cache: 'no-store', ...(body === undefined ? {} : {
    method, headers: { 'Content-Type': 'application/json', 'X-Countdown-Request': '1' }, body: JSON.stringify(body)
  }) })
  if (!response.ok) {
    const problem = await response.json().catch(() => ({}))
    throw new ApiError(problem.detail || (response.status === 401 ? 'Please sign in to continue.' : response.status === 404 ? 'This calendar or door could not be found.' : 'Something went wrong. Please try again.'), response.status)
  }
  return response.status === 204 || response.status === 202 ? undefined as T : response.json()
}
export function errorMessage(error: unknown) { return navigator.onLine ? (error instanceof Error ? error.message : 'Please try again.') : 'You’re offline. Reconnect to open doors or save answers.' }
