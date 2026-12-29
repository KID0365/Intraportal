import { basePath } from './paths'

export const backgroundModes = {
  cover:'填充', contain:'适应', stretch:'拉伸', tile:'平铺', center:'居中'
} as const
export type BackgroundMode = keyof typeof backgroundModes

// Existing personal pictures used cover, even if the site selects a new mode later.
export function resolveBackground(src = '', mode?:BackgroundMode|'', siteSrc = '', siteMode:BackgroundMode = 'cover') {
  return {src:src || siteSrc, mode:mode || (src ? 'cover' : siteMode)}
}

export interface Preferences {
  theme: string
  layout: string
  background: string
  backgroundMode?: BackgroundMode | ''
  icons: Record<string,string>
  order: string[]
  categoryOrders?: Record<string,string[]>
}
export interface PortalApp {
  id: string
  name: string
  categoryId: string
  categoryIds: string[]
  icon: string
  url: string
  mode: 'link' | 'oidc' | 'proxy'
  canAccess: boolean
  order: number
}
export function orderByIds<T extends {id:string;order:number}>(apps: T[], order: string[] = []) {
  const byId = new Map(apps.map(app => [app.id,app]))
  const result:T[] = []
  for (const id of order) {
    const app = byId.get(id)
    if (app) {
      result.push(app)
      byId.delete(id)
    }
  }
  return result.concat([...byId.values()].sort((a,b) => a.order - b.order))
}
export interface AppCategory {
  id: string
  name: string
  icon: string
  order: number
  appOrder?: string[]
}
export function appsInCategory(apps: PortalApp[], category: AppCategory, preferences: Preferences) {
  const members = apps.filter(app => (app.categoryIds ?? [app.categoryId]).includes(category.id))
  const personal = preferences.categoryOrders?.[category.id]
  // The first occurrence wins. Newly available apps follow the group's default order.
  return orderByIds(members, Array.isArray(personal) ? personal.concat(category.appOrder ?? []) : category.appOrder)
}
export interface User {
  id: string
  username: string
  isAdmin: boolean
  expiresOn?: string
  email?: string
  effective: { captcha: boolean; minLength: number; strength: number }
}
export interface Site {
  name: string
  publicUrl: string
  proxyUrl?: string
  logo: string
  timeZone: string
  loginBackground: string
  homeBackground: string
  loginBackgroundMode: BackgroundMode
  homeBackgroundMode: BackgroundMode
  theme: string
  layout: string
}
export interface PortalState {
  initialized: boolean
  user: User | null
  site: Site
  preferences: Preferences
  apps: PortalApp[]
  categories: AppCategory[]
}
export const themes = [
  { id: 'dusk', name: '暮光', swatch: 'linear-gradient(150deg,#304e90 10%,#e4a1a5 58%,#101f3c 60%)' },
  { id: 'day', name: '晨雾', swatch: 'linear-gradient(150deg,#80cae7,#ffe5ad 58%,#77a7ae 60%)' },
  { id: 'pine', name: '松林', swatch: 'linear-gradient(150deg,#1d6869,#d8df8d 58%,#154739 60%)' }
]
const loginImageKey = 'portal.loginBackground' + basePath
const loginModeKey = 'portal.loginBackgroundMode' + basePath
export function readLoginBackground() {
  let src = ''
  let mode:BackgroundMode|'' = ''
  try {
    src = localStorage.getItem(loginImageKey) || ''
    const stored = localStorage.getItem(loginModeKey)
    if (stored && Object.hasOwn(backgroundModes,stored)) mode = stored as BackgroundMode
  } catch { /* Browser storage is optional. */ }
  return {src,mode}
}
export function rememberLoginBackground(path:string,mode:BackgroundMode|'' = '') {
  if (path) localStorage.setItem(loginImageKey, path)
  else localStorage.removeItem(loginImageKey)
  if (mode) localStorage.setItem(loginModeKey, mode)
  else localStorage.removeItem(loginModeKey)
}
export const usableImage=(url: string)=> /^(https?:\/\/|\/uploads\/)/i.test(url)
