import { ref } from 'vue'
import { basePath } from './paths'

export const toast = ref<{ text: string; type: 'info' | 'error' | 'success' }>()
let timer = 0
export function notify(text: string, type: 'info' | 'error' | 'success' = 'info') {
  window.clearTimeout(timer)
  toast.value = { text, type }
  timer = window.setTimeout(() => {toast.value = undefined}, 3800)
}

export class ApiError extends Error {
  constructor(message: string, public status: number, public captchaRequired = false) { super(message) }
}

export async function api<T = {ok: boolean}>(endpoint: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers)
  headers.set('X-Portal','1')
  if (typeof init.body === 'string') headers.set('Content-Type','application/json')
  const response = await fetch(basePath + endpoint, { ...init, headers, cache: 'no-store', credentials: 'same-origin' })
    .catch(() => { throw new ApiError('无法连接门户服务，请检查网络后重试。', 0) })
  const data = await response.json().catch(() => null)
  if (!response.ok) {
    if (response.status === 401 && (endpoint.startsWith('/api/admin/') || ['/api/preferences','/api/uploads','/api/password'].includes(endpoint))) {
      window.dispatchEvent(new Event('session-expired'))
    }
    throw new ApiError(data?.error || '请求失败 (' + response.status + ')', response.status, !!data?.captchaRequired)
  }
  return data as T
}

export async function uploadImage(file: File, kind = 'icon') {
  if (file.size > 5242880) throw new Error('图片大小不能超过 5 MB')
  const form = new FormData()
  form.append('file', file)
  form.append('kind', kind)
  const result = await api<{url:string}>('/api/uploads', { method: 'POST', body: form })
  return result.url
}
