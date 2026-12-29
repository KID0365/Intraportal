// The server supplies a root-relative base URL at runtime. The Vite dev server runs at /.
export const basePath = document.querySelector('base')?.getAttribute('href')?.replace(/\/+$/, '') ?? ''
export const homePath = basePath + '/'
export const loginPath = basePath + '/login'

// Uploaded URLs stay relative to the portal in storage, even when the mount point changes.
export const imageSource = (value: string) => value.startsWith('/uploads/') ? basePath + value : value

export function safeReturn(path: string | null) {
  if (!path?.startsWith(homePath) || path.startsWith('//') || /[\\\u0000-\u001f]/.test(path)) return false
  try {
    const target = new URL(path, location.origin)
    return target.origin === location.origin && target.pathname.startsWith(homePath)
  } catch { return false }
}
