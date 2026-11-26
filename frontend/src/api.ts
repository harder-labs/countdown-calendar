export type DoorState = 'locked' | 'available' | 'opened'
export interface Calendar { year: number; localDate: string; items: { day: number; state: DoorState }[] }
export interface Profile { displayName: string; year: number; mode: 'demo'; localDate: string }
export interface Choice { id: string; label: string }
export type Block = { id: string } & (
  | { type: 'message'; text: string }
  | { type: 'link'; label: string; url: string }
  | { type: 'gift'; text: string; brand: string; amount: string; code?: string }
  | { type: 'email'; emailSent: boolean; hasReward?: boolean }
  | { type: 'trivia' | 'poll' | 'riddle'; prompt: string; choices?: Choice[]; completed: boolean; attemptsRemaining?: number; hint?: string; hasReward?: boolean; selectedChoice?: string }
)
export interface Day { year: number; day: number; state: DoorState; blocks: Block[] }
export interface Attempt { requestId: string; choiceId?: string; textAnswer?: string }
export interface AttemptResponse { outcome: 'correct' | 'incorrect' | 'completed'; attemptsRemaining: number; day: Day }
export async function request<T>(path: string, body?: object): Promise<T> {
  const response = await fetch(`/api${path}`, { credentials: 'same-origin', cache: 'no-store', ...(body === undefined ? {} : {
    method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Countdown-Request': '1' }, body: JSON.stringify(body)
  }) })
  if (!response.ok) {
    const problem = await response.json().catch(() => ({}))
    throw new Error(problem.detail || (response.status === 404 ? 'This calendar or door could not be found.' : 'Something went wrong. Please try again.'))
  }
  return response.status === 204 ? undefined as T : response.json()
}
export function errorMessage(error: unknown) { return navigator.onLine ? (error instanceof Error ? error.message : 'Please try again.') : 'You’re offline. Reconnect to open doors or save answers.' }
